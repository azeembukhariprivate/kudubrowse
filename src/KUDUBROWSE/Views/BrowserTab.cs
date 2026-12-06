// One tab: its header (picture, title, sound and close), its WebView2 page made the first time it's shown, blocking,
// dark pages, sleeping, muting, and the messages from the password script.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kudubrowse.Controls;
using Kudubrowse.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Kudubrowse.Views
{
    /// <summary>
    /// One tab: its page (an Edge WebView2, made the first time the tab is shown, so tabs brought back from last
    /// time don't all load at once) and its header in the tab strip.
    /// </summary>
    public sealed partial class BrowserTab
    {
        /// <summary>The site's picture.</summary>
        private readonly Image _icon = new Image { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        /// <summary>The picture when the site has none.</summary>
        private readonly Glyph _blankIcon;
        /// <summary>The title.</summary>
        private readonly TextBlock _title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
        /// <summary>Finished once the page is made.</summary>
        private Task _ready;
        /// <summary>The address to open once the page is made.</summary>
        private string _pending;
        /// <summary>True once closed.</summary>
        private bool _closed;
        /// <summary>The engine the page is made in (its room).</summary>
        private CoreWebView2Environment _env;
        /// <summary>The top page's address (for blocking and passwords).</summary>
        private string _mainUrl;
        /// <summary>The ids of the scripts added for hiding, pop-ups and dark pages.</summary>
        private string _hidingScriptId, _popupScriptId, _darkScriptId;

        /// <summary>A new tab (with an address, title and room, when given).</summary>
        public BrowserTab(string url = null, string title = null, string room = null, bool isPrivate = false)
        {
            Url = url ?? string.Empty;
            Room = Rooms.ValidId(room) ? room : Rooms.DefaultId;
            IsPrivate = isPrivate;
            Title = string.IsNullOrEmpty(title) ? (string.IsNullOrEmpty(url) ? "New tab" : AddressBar.Display(url)) : title;

            _blankIcon = Ui.Icon("IconGlobe", 15);
            var close = Ui.Button(null, "IconClose", "GhostButton");
            close.Padding = new Thickness(0);
            close.Width = close.Height = close.MinHeight = 22;
            close.MinWidth = 22;
            close.ToolTip = "Close tab (Ctrl+W)";
            close.Click += (s, e) => CloseClicked?.Invoke(this);

            // The speaker: shown while the page plays sound (or is muted); a click mutes or unmutes the tab.
            _sound = Ui.Button(null, "IconSound", "GhostButton");
            _sound.Padding = new Thickness(0);
            _sound.Width = _sound.Height = _sound.MinHeight = 22;
            _sound.MinWidth = 22;
            _sound.Visibility = Visibility.Collapsed;
            _sound.Click += (s, e) => SetMuted(!Muted);

            var grid = Ui.Columns(Ui.Px(22), Ui.Star(), Ui.Auto, Ui.Auto);
            grid.Children.Add(_icon.At(0, 0));
            grid.Children.Add(_blankIcon.At(0, 0));
            grid.Children.Add(_title.Margin(6, 0, 4, 0).At(0, 1));
            grid.Children.Add(_sound.At(0, 2));
            grid.Children.Add(close.At(0, 3));
            Grid.SetColumnSpan(_groupLine, 4);
            grid.Children.Add(_groupLine);
            Header = new Border
            {
                Child = grid,
                Height = 34,
                Padding = new Thickness(10, 0, 4, 0),
                Margin = new Thickness(0, 6, 2, 0),
                CornerRadius = new CornerRadius(8, 8, 0, 0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Arrow
            };
            Header.MouseLeftButtonDown += (s, e) => Selected?.Invoke(this);
            Header.MouseUp += (s, e) =>
            {
                if (e.ChangedButton == MouseButton.Middle) CloseClicked?.Invoke(this);
            };
            ShowRoom();
            Header.MouseEnter += (s, e) => UpdateLook();
            Header.MouseLeave += (s, e) => UpdateLook();
            Refresh();
        }

        /// <summary>The tab's header.</summary>
        public Border Header { get; }

        /// <summary>The room this tab is in (its logins and site data are kept apart from other rooms').</summary>
        public string Room { get; }
        /// <summary>A private tab keeps nothing: no history, and its site data goes when the private window closes.</summary>
        public bool IsPrivate { get; }

        /// <summary>The tab group it's in, if any.</summary>
        public TabGroup Group { get; set; }

        /// <summary>
        /// A coloured line on top of the tab shows its room (none for the first room; private tabs are dark purple),
        /// and one underneath shows its tab group.
        /// </summary>
        public void ShowRoom()
        {
            var room = BrowserRooms.All.Find(Room);
            var color = IsPrivate ? "#5B21B6" : room.IsDefault ? null : room.Color;
            // Along the top: a line above the tab; down the side: a line on its left.
            Header.BorderThickness = color == null ? new Thickness(0) : OnSide ? new Thickness(3, 0, 0, 0) : new Thickness(0, 3, 0, 0);
            Header.BorderBrush = color == null ? null : new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            _groupLine.Background = Group == null ? null : new SolidColorBrush((Color)ColorConverter.ConvertFromString(Group.Color));
            _roomName = IsPrivate ? "Private" : room.IsDefault ? null : room.Name;
            Refresh();
        }

        /// <summary>The room's name, shown on the tab.</summary>
        private string _roomName;

        /// <summary>Shown in the list down the side of the window (full width, rounded all round) or along the top.</summary>
        public bool OnSide { get; private set; }

        /// <summary>Lays the header out for tabs down the side (or along the top).</summary>
        public void SetOnSide(bool side)
        {
            OnSide = side;
            Header.CornerRadius = side ? new CornerRadius(6) : new CornerRadius(8, 8, 0, 0);
            Header.Margin = side ? new Thickness(6, 1, 6, 1) : new Thickness(0, 6, 2, 0);
            if (side) Header.Width = double.NaN;
            Header.HorizontalAlignment = side ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            ShowRoom();
        }
        /// <summary>The line in the group's colour.</summary>
        private readonly Border _groupLine = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-6, 0, 0, 0), CornerRadius = new CornerRadius(1.5), IsHitTestVisible = false };
        /// <summary>The page, once the tab has been shown.</summary>
        public WebView2 View { get; private set; }

        /// <summary>The page's address.</summary>
        public string Url { get; private set; }
        /// <summary>Its title.</summary>
        public string Title { get; private set; }
        /// <summary>True while loading.</summary>
        public bool IsLoading { get; private set; }
        /// <summary>True for the tab shown.</summary>
        public bool IsActive { get; private set; }
        /// <summary>The site's little picture shown on the tab, or null.</summary>
        public System.Windows.Media.ImageSource Icon => _icon.Source;

        /// <summary>True for a new, empty tab.</summary>
        public bool IsBlank => string.IsNullOrEmpty(Url) || Url == "about:blank";
        /// <summary>The host of the page shown (or being opened).</summary>
        public string PageHost { get; private set; } = string.Empty;
        /// <summary>Blocking is switched off for this site (from the shield button).</summary>
        public bool SiteAllowed { get; private set; }
        /// <summary>Ads, trackers and cookie banners blocked on this page.</summary>
        public int Blocked { get; private set; }
        /// <summary>Pop-ups this page tried to open by itself.</summary>
        public int PopupsBlocked { get; private set; }
        /// <summary>True when there's a page to go back to.</summary>
        public bool CanGoBack => View?.CoreWebView2?.CanGoBack == true;
        /// <summary>True when there's a page to go forward to.</summary>
        public bool CanGoForward => View?.CoreWebView2?.CanGoForward == true;

        /// <summary>Something the toolbar shows changed (address, title, loading, back/forward).</summary>
        public event Action<BrowserTab> Changed;
        /// <summary>The header was clicked.</summary>
        public event Action<BrowserTab> Selected;
        /// <summary>The page was made; the window puts it in place.</summary>
        public event Action<BrowserTab> ViewCreated;
        /// <summary>The close button was clicked.</summary>
        public event Action<BrowserTab> CloseClicked;
        /// <summary>The page asked for a new window (a link with target=_blank, window.open).</summary>
        public event Action<BrowserTab, CoreWebView2NewWindowRequestedEventArgs> NewWindowRequested;
        /// <summary>The page asked to close itself (window.close).</summary>
        public event Action<BrowserTab> PageClosed;
        /// <summary>The page went into or out of full screen.</summary>
        public event Action<BrowserTab, bool> FullScreenChanged;
        /// <summary>Something more was blocked on the page.</summary>
        public event Action<BrowserTab> BlockedChanged;

        // ================================================================ passwords

        /// <summary>A login box got focus: where it is on the page (in page pixels), and whether it's for a new password.</summary>
        public event Action<BrowserTab, Point, bool> LoginFieldFocused;
        /// <summary>The page's login box lost the focus.</summary>
        public event Action<BrowserTab> LoginFieldLeft;
        /// <summary>A box for a two-step sign-in code got focus: where it is on the page (in page pixels).</summary>
        public event Action<BrowserTab, Point> CodeFieldFocused;
        /// <summary>A login was sent on the page: its address, the name and the password typed.</summary>
        public event Action<BrowserTab, string, string, string> LoginSent;

        /// <summary>A login the page sent that hasn't been saved or dismissed yet.</summary>
        public (string Url, string Username, string Password, Core.Passwords.Vault.SaveKind Kind)? PendingLogin { get; set; }

        /// <summary>Reads the scripts' messages.</summary>
        private static readonly System.Web.Script.Serialization.JavaScriptSerializer Json = new System.Web.Script.Serialization.JavaScriptSerializer();

        /// <summary>
        /// A message from the page's script (a login box, a login sent, a code box...), taken only from the top page.
        /// </summary>
        private void OnPageMessage(string source, string json)
        {
            System.Collections.Generic.Dictionary<string, object> m;
            try { m = Json.Deserialize<System.Collections.Generic.Dictionary<string, object>>(json); }
            catch (ArgumentException) { return; }
            if (m == null || !m.TryGetValue("kudu", out var kind) || Core.Passwords.Vault.OriginOf(source) == null) return;
            double Num(string k) => m.TryGetValue(k, out var v) && v != null ? Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) : 0;
            string Text(string k) => m.TryGetValue(k, out var v) ? v as string ?? string.Empty : string.Empty;
            switch (kind as string)
            {
                case "field":
                    LoginFieldFocused?.Invoke(this, new Point(Num("x"), Num("y")), m.TryGetValue("isNew", out var n) && n is bool b && b);
                    break;
                case "codefield":
                    CodeFieldFocused?.Invoke(this, new Point(Num("x"), Num("y")));
                    break;
                case "blur":
                    LoginFieldLeft?.Invoke(this);
                    break;
                case "login":
                    LoginSent?.Invoke(this, source, Text("username"), Text("password"));
                    break;
                case "reading":
                    // Reading mode's text size and colours, kept for next time (both are checked when stored).
                    Settings.ReadingSize = (int)Num("size");
                    Settings.ReadingTheme = Text("theme");
                    break;
            }
        }

        /// <summary>Fills the focused login box with a saved login (only called after the person picks it).</summary>
        /// <summary>
        /// Only when the page is still on <paramref name="origin"/>, the site the list was shown for: a page that moved on
        /// to another site in the meantime never gets the login. Returns false when nothing was sent.
        /// </summary>
        public bool Fill(string origin, string username, string password, string code = null) =>
            Send(origin, Json.Serialize(new { kudu = "fill", username, password, code }));

        /// <summary>Fills the focused sign-in code box with a code (only on the same site, after the person picks it).</summary>
        public bool FillCode(string origin, string code) =>
            Send(origin, Json.Serialize(new { kudu = "fillcode", code }));

        /// <summary>Fills the new-password boxes with a strong password (also only on the same site).</summary>
        public bool FillGenerated(string origin, string password) =>
            Send(origin, Json.Serialize(new { kudu = "fill", generated = true, password }));

        /// <summary>Sends a message to the page's script, only when the page is still at this site.</summary>
        private bool Send(string origin, string json)
        {
            var core = View?.CoreWebView2;
            if (core == null || origin == null || Core.Passwords.Vault.OriginOf(core.Source) != origin) return false;
            core.PostWebMessageAsJson(json);
            return true;
        }

        /// <summary>The page is going somewhere (another page or site).</summary>
        public event Action<BrowserTab> Navigating;

        /// <summary>Counts a pop-up that was blocked.</summary>
        public void CountBlockedPopup()
        {
            PopupsBlocked++;
            BlockedChanged?.Invoke(this);
        }

        // ================================================================ sleeping

        /// <summary>Tabs not looked at for this long go to sleep (they use almost no processor and less memory).</summary>
        public static TimeSpan SleepAfter { get; set; } = TimeSpan.FromMinutes(10);
        /// <summary>When the tab was last shown.</summary>
        public DateTime LastShown { get; private set; } = DateTime.UtcNow;
        /// <summary>True while the tab sleeps.</summary>
        public bool IsSleeping { get; private set; }

        /// <summary>Puts the page to sleep if it's been hidden long enough and isn't playing sound.</summary>
        public async Task<bool> SleepIfIdle()
        {
            var core = View?.CoreWebView2;
            if (core == null || IsActive || IsSleeping || _closed || DateTime.UtcNow - LastShown < SleepAfter) return false;
            if (core.IsDocumentPlayingAudio || IsLoading) return false;
            try
            {
                if (!await core.TrySuspendAsync()) return false;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException)
            {
                return false;
            }
            IsSleeping = true;
            Header.Opacity = 0.6;
            Refresh();
            return true;
        }

        /// <summary>Wakes the tab if it's sleeping (so the engine can work with its page).</summary>
        public void WakeUp() => Wake();

        /// <summary>Wakes the tab.</summary>
        private void Wake()
        {
            if (!IsSleeping) return;
            IsSleeping = false;
            Header.Opacity = 1;
            try { View?.CoreWebView2?.Resume(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) { }
            Refresh();
        }

        // ================================================================ site data

        /// <summary>Deletes this site's cookies and stored data in this tab's room (signing out of it), then reloads.</summary>
        public async Task ClearSiteData()
        {
            var core = View?.CoreWebView2;
            if (core == null || string.IsNullOrEmpty(PageHost)) return;
            var site = Core.Blocking.Domains.Registrable(PageHost);
            foreach (var c in await core.CookieManager.GetCookiesAsync(null))
            {
                var d = c.Domain.TrimStart('.').ToLowerInvariant();
                if (d == site || d.EndsWith("." + site)) core.CookieManager.DeleteCookie(c);
            }
            foreach (var origin in new[] { "https://" + PageHost, "http://" + PageHost, "https://" + site, "https://www." + site }.Distinct())
                await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",
                    Json.Serialize(new { origin, storageTypes = "local_storage,indexeddb,websql,service_workers,cache_storage,file_systems,shader_cache" }));
            core.Reload();
        }

        /// <summary>The tab as kept for next time.</summary>
        public SavedTab ToSaved() => new SavedTab { Url = Url, Title = Title, Room = Room, Group = Group?.Name, GroupColor = Group?.Color, Muted = Muted };

        // ================================================================ sound

        /// <summary>The speaker button.</summary>
        private readonly Button _sound;

        /// <summary>The tab is muted (kept for next time).</summary>
        public bool Muted { get; private set; }

        /// <summary>The page is playing sound (heard or not).</summary>
        public bool PlayingSound
        {
            get
            {
                try { return View?.CoreWebView2?.IsDocumentPlayingAudio == true; }
                catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) { return false; }
            }
        }

        /// <summary>Mutes or unmutes the tab.</summary>
        public void SetMuted(bool muted)
        {
            Muted = muted;
            try { if (View?.CoreWebView2 != null) View.CoreWebView2.IsMuted = muted; }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) { }
            ShowSound();
            Changed?.Invoke(this);
        }

        /// <summary>The site of the page is on the "always mute" list.</summary>
        public bool SiteAlwaysMuted => PageHost.Length > 0 && Settings.MutedSites.Contains(Core.Blocking.Domains.Registrable(PageHost));

        /// <summary>Shows the speaker when the tab plays sound or is muted.</summary>
        private void ShowSound()
        {
            var show = Muted || PlayingSound;
            _sound.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _sound.Content = Ui.Label(Muted ? "IconMuted" : "IconSound", null, 14);
            _sound.ToolTip = Muted ? "Unmute this tab (Ctrl+M)" : "Mute this tab (Ctrl+M)";
            System.Windows.Automation.AutomationProperties.SetName(_sound, Muted ? "Unmute tab" : "Mute tab");
        }

        /// <summary>Shows or hides the tab's page.</summary>
        public void SetActive(bool active)
        {
            if (IsActive != active) LastShown = DateTime.UtcNow;
            IsActive = active;
            if (active) Wake();
            UpdateLook();
        }

        /// <summary>Makes the page (once). Pages opened by another page come with their own engine window already asked for.</summary>
        public Task EnsureView()
        {
            if (_ready != null) return _ready;
            // When pages are always dark, an empty page is dark too (no white flash before a page appears).
            View = new WebView2 { DefaultBackgroundColor = Settings.DarkPages == DarkMode.Always ? System.Drawing.Color.FromArgb(0x20, 0x21, 0x24) : System.Drawing.Color.White };
            // The page needs to be in the window before the engine can start in it.
            ViewCreated?.Invoke(this);
            _ready = Create();
            return _ready;
        }

        /// <summary>Makes the page: its room's engine, settings, blocking, scripts and events.</summary>
        private async Task Create()
        {
            var env = _env = await Web.Environment;
            var view = View;
            try
            {
                var options = env.CreateCoreWebView2ControllerOptions();
                options.ProfileName = Room;
                options.IsInPrivateModeEnabled = IsPrivate;
                await view.EnsureCoreWebView2Async(env, options);
            }
            catch (Exception) when (_closed)
            {
                return; // The tab (or its window) was closed while the page was still starting.
            }
            if (_closed) return;
            var core = view.CoreWebView2;
            // The room's extensions are put in step before its first page loads (never in private windows).
            await ExtensionsUi.Prepare(core, Room, IsPrivate);
            if (_closed) return;
            core.Settings.IsStatusBarEnabled = true;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.DocumentTitleChanged += (s, e) =>
            {
                if (!IsPrivate) BrowserLibrary.History.SetTitle(core.Source, core.DocumentTitle);
                Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? AddressBar.Display(core.Source) : core.DocumentTitle;
                Refresh();
            };
            core.SourceChanged += (s, e) =>
            {
                Url = core.Source;
                // A site on the "always mute" list starts muted.
                if (!Muted && SiteAlwaysMuted) SetMuted(true);
                Refresh();
            };
            core.IsMuted = Muted;
            core.IsDocumentPlayingAudioChanged += (s, e) => ShowSound();
            core.IsMutedChanged += (s, e) =>
            {
                Muted = core.IsMuted;
                ShowSound();
            };
            core.HistoryChanged += (s, e) => Refresh();
            core.NavigationStarting += (s, e) =>
            {
                if (CheckSecure(core, e)) return;
                if (InsecureUrl != null && !e.IsRedirected)
                {
                    // Going on from the warning to another page.
                    InsecureUrl = null;
                    InsecureChanged?.Invoke(this);
                }
                IsLoading = true;
                Navigating?.Invoke(this);
                _mainUrl = e.Uri;
                PageHost = HostOf(e.Uri);
                SiteAllowed = Blocker.IsAllowed(PageHost);
                if (!e.IsRedirected)
                {
                    Blocked = 0;
                    PopupsBlocked = 0;
                }
                Refresh();
                BlockedChanged?.Invoke(this);
            };
            // Blocking: every request is checked before it's sent; the page's hiding rules go in once it's read.
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += OnRequest;
            core.DOMContentLoaded += async (s, e) =>
            {
                var script = Blocker.SiteScript(PageHost);
                if (script == null || _closed) return;
                try { await core.ExecuteScriptAsync(script); }
                catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) { }
            };
            core.WebMessageReceived += (s, e) =>
            {
                string message = null;
                try { message = e.TryGetWebMessageAsString(); }
                catch (ArgumentException) { }
                if (message == Blocker.PopupMessage)
                {
                    CountBlockedPopup();
                    return;
                }
                if (message == null) OnPageMessage(e.Source, e.WebMessageAsJson);
            };
            // Passwords: notices login boxes and sent logins (see PasswordScript).
            try { await core.AddScriptToExecuteOnDocumentCreatedAsync(PasswordScript.Source); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) { }
            await UpdateHidingScript();
            Blocker.Changed += OnBlockerChanged;
            await UpdateDarkPages(false);
            DarkPages.Changed += OnDarkPagesChanged;
            core.ContentLoading += (s, e) => SecureAnswered(e);
            core.NavigationCompleted += (s, e) =>
            {
                SecureFinished(e);
                // Pages opened are kept in the history (only ordinary web pages).
                if (e.IsSuccess && !IsPrivate) BrowserLibrary.History.Add(core.Source, core.DocumentTitle);
                IsLoading = false;
                Refresh();
            };
            core.FaviconChanged += async (s, e) => await LoadFavicon();
            core.DownloadStarting += (s, e) => Downloads.Start(this, core, e);
            core.NewWindowRequested += (s, e) => NewWindowRequested?.Invoke(this, e);
            core.WindowCloseRequested += (s, e) => PageClosed?.Invoke(this);
            core.ContainsFullScreenElementChanged += (s, e) => FullScreenChanged?.Invoke(this, core.ContainsFullScreenElement);
            if (_pending != null)
            {
                var url = _pending;
                _pending = null;
                core.Navigate(url);
            }
        }

        /// <summary>Checks a request against the blocker.</summary>
        private void OnRequest(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            if (!Blocker.Ready || SiteAllowed) return;
            var uri = e.Request.Uri;
            // The page itself is never blocked, only what it asks for.
            if (e.ResourceContext == CoreWebView2WebResourceContext.Document && uri == _mainUrl) return;
            if (!Blocker.ShouldBlock(uri, PageHost, e.ResourceContext)) return;
            e.Response = _env.CreateWebResourceResponse(null, 403, "Blocked", string.Empty);
            Blocked++;
            BlockedChanged?.Invoke(this);
        }

        /// <summary>The lists changed: uses them in this page.</summary>
        private async void OnBlockerChanged() => await RefreshBlocking();

        /// <summary>Takes in changed blocking settings (before the page is reloaded).</summary>
        public async Task RefreshBlocking()
        {
            if (_closed || View?.CoreWebView2 == null) return;
            SiteAllowed = Blocker.IsAllowed(PageHost);
            await UpdateHidingScript();
        }

        /// <summary>Puts the current general hiding rules into every page this tab opens from now on.</summary>
        private async Task UpdateHidingScript()
        {
            var core = View?.CoreWebView2;
            if (core == null) return;
            try
            {
                if (_hidingScriptId != null) core.RemoveScriptToExecuteOnDocumentCreated(_hidingScriptId);
                if (_popupScriptId != null) core.RemoveScriptToExecuteOnDocumentCreated(_popupScriptId);
                _hidingScriptId = _popupScriptId = null;
                var script = Blocker.DocumentScript();
                if (script != null) _hidingScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
                var popups = Blocker.PopupScript();
                if (popups != null) _popupScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(popups);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException) { }
        }

        /// <summary>Dark pages changed: uses the choice in this page.</summary>
        private void OnDarkPagesChanged() => View?.Dispatcher.BeginInvoke(new Action(async () => await UpdateDarkPages(true)));

        /// <summary>
        /// Follows the "dark pages" choice: asks sites for their dark look, and darkens light pages from now on (and the
        /// page shown now when <paramref name="now"/>).
        /// </summary>
        private async Task UpdateDarkPages(bool now)
        {
            var core = View?.CoreWebView2;
            if (core == null) return;
            var mode = Settings.DarkPages;
            try
            {
                core.Profile.PreferredColorScheme = mode == DarkMode.Off ? CoreWebView2PreferredColorScheme.Auto : CoreWebView2PreferredColorScheme.Dark;
                if (_darkScriptId != null) core.RemoveScriptToExecuteOnDocumentCreated(_darkScriptId);
                _darkScriptId = null;
                var script = mode == DarkMode.Always ? DarkPages.Script(Settings.LightSites) : null;
                if (script != null) _darkScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
                View.DefaultBackgroundColor = mode == DarkMode.Always ? System.Drawing.Color.FromArgb(0x20, 0x21, 0x24) : System.Drawing.Color.White;
                if (now)
                {
                    await core.ExecuteScriptAsync(DarkPages.UndoScript);
                    if (script != null) await core.ExecuteScriptAsync(script);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException || ex is NotImplementedException) { }
        }

        /// <summary>Pages are always dark and this tab's site isn't on the "don't darken" list.</summary>
        public bool SiteDarkened => Settings.DarkPages == DarkMode.Always && PageHost.Length > 0 && !DarkPages.IsLightSite(Settings.LightSites, PageHost);

        /// <summary>An address's site.</summary>
        public static string HostOf(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") ? u.Host.ToLowerInvariant() : string.Empty;

        /// <summary>Loads the site's picture.</summary>
        private async Task LoadFavicon()
        {
            try
            {
                using (var stream = await View.CoreWebView2.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png))
                {
                    if (stream == null || stream.Length == 0)
                    {
                        _icon.Source = null;
                    }
                    else
                    {
                        var copy = new MemoryStream();
                        await stream.CopyToAsync(copy);
                        copy.Position = 0;
                        var image = new BitmapImage();
                        image.BeginInit();
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.StreamSource = copy;
                        image.EndInit();
                        image.Freeze();
                        _icon.Source = image;
                    }
                }
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                _icon.Source = null; // A broken site icon just isn't shown.
            }
            Refresh();
        }

        /// <summary>Opens an address (once the page is made).</summary>
        public async void Navigate(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            Url = url;
            IsLoading = true;
            Refresh();
            if (View?.CoreWebView2 != null)
            {
                View.CoreWebView2.Navigate(url);
                return;
            }
            _pending = url;
            await EnsureView();
        }

        /// <summary>Shows the page saved from last time (when the tab is first shown).</summary>
        public void LoadIfNeeded()
        {
            if (View == null && !IsBlank) Navigate(Url);
        }

        /// <summary>Goes back.</summary>
        public void GoBack() => View?.CoreWebView2?.GoBack();
        /// <summary>Goes forward.</summary>
        public void GoForward() => View?.CoreWebView2?.GoForward();

        /// <summary>Loads the page again.</summary>
        public void Reload()
        {
            if (View?.CoreWebView2 != null) View.CoreWebView2.Reload();
            else LoadIfNeeded();
        }

        /// <summary>Stops loading.</summary>
        public void Stop() => View?.CoreWebView2?.Stop();

        public double Zoom
        {
            get => View?.ZoomFactor ?? 1;
            set
            {
                if (View != null) View.ZoomFactor = Math.Max(0.25, Math.Min(5, value));
                Refresh();
            }
        }

        /// <summary>Closes the tab and its page.</summary>
        public void Close()
        {
            _closed = true;
            Blocker.Changed -= OnBlockerChanged;
            DarkPages.Changed -= OnDarkPagesChanged;
            try { View?.Dispose(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException) { }
            View = null;
        }

        /// <summary>Updates the header.</summary>
        private void Refresh()
        {
            _title.Text = Title;
            Header.ToolTip = (_roomName == null ? string.Empty : "[" + _roomName + "] ") + Title + (IsBlank ? string.Empty : "\n" + AddressBar.Display(Url)) + (IsSleeping ? "\n(sleeping: wakes up when clicked)" : string.Empty);
            _icon.Visibility = _icon.Source != null ? Visibility.Visible : Visibility.Collapsed;
            _blankIcon.Visibility = _icon.Source != null ? Visibility.Collapsed : Visibility.Visible;
            _blankIcon.Opacity = IsLoading ? 0.45 : 1;
            System.Windows.Automation.AutomationProperties.SetName(Header, "Tab: " + Title);
            Changed?.Invoke(this);
        }

        /// <summary>Updates the header's look (chosen, loading, room).</summary>
        private void UpdateLook()
        {
            if (IsActive) Header.SetResourceReference(Border.BackgroundProperty, "SurfaceBg");
            else if (Header.IsMouseOver) Header.SetResourceReference(Border.BackgroundProperty, "HoverBg");
            else Header.Background = Brushes.Transparent;
            _title.SetResourceReference(TextBlock.ForegroundProperty, IsActive ? "Text" : "SubtleText");
        }
    }
}
