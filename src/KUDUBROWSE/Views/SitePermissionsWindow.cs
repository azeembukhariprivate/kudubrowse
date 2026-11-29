// Site permissions: what each site was allowed or blocked from using (the camera, the microphone, where you are,
// notifications...), room by room. A site asks first, and the engine keeps the answer in the room; here an answer can be
// changed, or forgotten so the site asks again. Opened from Settings, and from the shield for the site being looked at.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Kudubrowse.Controls;
using Kudubrowse.Core;
using Microsoft.Web.WebView2.Core;

namespace Kudubrowse.Views
{
    public sealed class SitePermissionsWindow : Window
    {
        /// <summary>The window when it's open (only one at a time).</summary>
        private static SitePermissionsWindow _open;
        /// <summary>The list of sites.</summary>
        private readonly StackPanel _list = new StackPanel();
        /// <summary>How many sites there are.</summary>
        private readonly TextBlock _count = Ui.Subtle(string.Empty, 12, false);
        /// <summary>Says only one site is shown, with a way to show every site.</summary>
        private readonly StackPanel _filter = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        /// <summary>The room shown.</summary>
        private string _room;
        /// <summary>The site shown alone (null: every site).</summary>
        private string _onlySite;
        /// <summary>Counts the fillings, so an older one that ends late is dropped.</summary>
        private int _filling;

        /// <summary>The sites listed now (for the self-test).</summary>
        public IReadOnlyList<SitePermissionGroup> Groups { get; private set; } = new List<SitePermissionGroup>();
        /// <summary>The filling of the list going on now (for the self-test).</summary>
        public Task Filling { get; private set; } = Task.CompletedTask;
        /// <summary>The room shown.</summary>
        public string Room => _room;

        /// <summary>Shows the window for a room, and only one site when given (bringing it forward when it's already open).</summary>
        public static SitePermissionsWindow Show(Window owner, string roomId = null, string site = null)
        {
            if (_open == null || !_open.IsLoaded)
            {
                _open = new SitePermissionsWindow(owner, roomId, site);
                _open.Show();
            }
            else
            {
                _open._onlySite = site;
                if (roomId != null) _open._room = roomId;
                _open.Refill();
            }
            _open.Activate();
            return _open;
        }

        /// <summary>Makes the window.</summary>
        private SitePermissionsWindow(Window owner, string roomId, string site)
        {
            _room = BrowserRooms.All.Find(roomId ?? Rooms.DefaultId).Id;
            _onlySite = site;
            Width = 620;
            Height = 540;
            Dialogs.Prepare(this, "Site permissions · " + AppInfo.Name, owner);
            var root = new Grid { Margin = new Thickness(20, 16, 20, 16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var top = Ui.Column(Ui.Heading("Site permissions", 18),
                Ui.Subtle("What sites may use, such as your camera, microphone or location. A site asks you first; here you can change your answer, or forget it so the site asks again.", 12.5).Margin(0, 4, 0, 0));
            var rooms = BrowserRooms.All.All;
            if (rooms.Count > 1)
            {
                var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                foreach (var r in rooms)
                {
                    var room = r;
                    var chip = new RadioButton { Content = room.Name, GroupName = "permroom", IsChecked = room.Id == _room, ToolTip = "Each room keeps its own answers" }.Styled("ChipRadio");
                    chip.Checked += (s, e) =>
                    {
                        _room = room.Id;
                        Refill();
                    };
                    chips.Children.Add(chip);
                }
                top.Children.Add(chips);
            }
            top.Children.Add(_filter);
            root.Children.Add(top.At(0, 0));
            root.Children.Add(new Border
            {
                Child = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 12, 0, 12),
                Padding = new Thickness(6)
            }.Res(Border.BorderBrushProperty, "BorderBrush").Res(Border.BackgroundProperty, "SurfaceBg").At(1, 0));
            var bottom = Ui.Columns(Ui.Star(), Ui.Auto);
            bottom.Children.Add(_count.At(0, 0));
            _count.VerticalAlignment = VerticalAlignment.Center;
            bottom.Children.Add(Ui.Subtle("Private windows forget their answers when they close.", 11.5).At(0, 1));
            root.Children.Add(bottom.At(2, 0));
            Content = root;
            Closed += (s, e) =>
            {
                if (_open == this) _open = null;
            };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) Close();
            };
            Refill();
        }

        /// <summary>Fills the list again.</summary>
        private void Refill() => Filling = Fill();

        /// <summary>Shows another room (for the self-test).</summary>
        public Task ShowRoom(string roomId)
        {
            _room = BrowserRooms.All.Find(roomId).Id;
            Refill();
            return Filling;
        }

        /// <summary>Shows every site, not only one.</summary>
        public Task ShowEverySite()
        {
            _onlySite = null;
            Refill();
            return Filling;
        }

        /// <summary>The engine's own page in the room shown, whose answers are listed.</summary>
        private async Task<CoreWebView2Profile> Profile()
        {
            var page = await BrowserRooms.Hidden(_room);
            return page?.Profile;
        }

        /// <summary>Reads the room's answers and lists them by site.</summary>
        private async Task Fill()
        {
            var filling = ++_filling;
            _count.Text = Lang.T("Reading…");
            _filter.Children.Clear();
            if (!string.IsNullOrEmpty(_onlySite))
            {
                _filter.Children.Add(Ui.Subtle(Lang.T("Only {0} is shown.", Core.Blocking.Domains.Registrable(_onlySite)), 12.5, false));
                _filter.Children.Add(Ui.Link(Lang.T("Show every site"), async (s, e) => await ShowEverySite()).Margin(8, 0, 0, 0));
            }
            List<SitePermission> all;
            try
            {
                var profile = await Profile();
                if (profile == null)
                {
                    if (filling == _filling) _count.Text = Lang.T("Open a browser window to see the answers.");
                    return;
                }
                var settings = await profile.GetNonDefaultPermissionSettingsAsync();
                all = settings
                    .Where(x => x.PermissionState != CoreWebView2PermissionState.Default)
                    .Select(x => new SitePermission { Origin = x.PermissionOrigin, Kind = x.PermissionKind.ToString(), Allowed = x.PermissionState == CoreWebView2PermissionState.Allow })
                    .ToList();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException || ex is ArgumentException)
            {
                if (filling == _filling) _count.Text = Lang.T("The answers couldn't be read: {0}", ex.Message);
                return;
            }
            if (filling != _filling) return;
            var groups = SitePermissions.Group(all, _onlySite);
            Groups = groups;
            _list.Children.Clear();
            foreach (var g in groups) _list.Children.Add(SiteRows(g));
            if (groups.Count == 0)
                _list.Children.Add(Ui.Subtle(string.IsNullOrEmpty(_onlySite)
                    ? Lang.T("No site has asked for anything in this room yet.")
                    : Lang.T("{0} hasn't asked for anything in this room.", Core.Blocking.Domains.Registrable(_onlySite)), 12.5).Margin(8, 8, 8, 8));
            _count.Text = groups.Count == 1 ? Lang.T("1 site") : Lang.T("{0} sites", groups.Count);
        }

        /// <summary>A site's rows: its name with Lang.T("Forget all"), then each thing it asked for.</summary>
        private UIElement SiteRows(SitePermissionGroup g)
        {
            var box = new StackPanel { Margin = new Thickness(4, 6, 4, 8) };
            var head = Ui.Columns(Ui.Px(28), Ui.Star(), Ui.Auto);
            head.Children.Add(Ui.Icon(g.NotSecure ? "IconWarn" : "IconGlobe", 16).At(0, 0));
            var name = Ui.Column(Ui.Text(g.Site, 13.5, bold: true),
                Ui.Subtle(g.NotSecure ? Lang.T("Not a secure connection (http)") + " · " + SitePermissions.Summary(g) : SitePermissions.Summary(g), 11.5, false));
            head.Children.Add(name.At(0, 1));
            var forgetAll = Ui.Small(Ui.Button(Lang.T("Forget all"), "IconTrash", "SecondaryButton"));
            forgetAll.ToolTip = Lang.T("Forget every answer for this site: it asks again next time");
            forgetAll.VerticalAlignment = VerticalAlignment.Top;
            forgetAll.Click += async (s, e) => await ForgetSite(g);
            head.Children.Add(forgetAll.At(0, 2));
            box.Children.Add(head);
            foreach (var p in g.Permissions)
            {
                var permission = p;
                var row = Ui.Columns(Ui.Px(28), Ui.Star(), Ui.Auto, Ui.Auto);
                row.Margin = new Thickness(0, 6, 0, 0);
                row.Children.Add(Ui.Text(SitePermissions.Name(p.Kind), 13).At(0, 1));
                var allowed = new CheckBox { Content = Lang.T("Allowed"), IsChecked = p.Allowed, VerticalAlignment = VerticalAlignment.Center }.Styled("Switch");
                allowed.ToolTip = Lang.T("On: the site may use it. Off: it's blocked, and the site isn't asked again");
                allowed.Click += async (s, e) => await SetAllowed(permission, allowed.IsChecked == true);
                row.Children.Add(allowed.At(0, 2));
                var forget = Ui.Small(Ui.Button(Lang.T("Forget"), null, "GhostButton"));
                forget.ToolTip = Lang.T("Forget the answer: the site asks again next time");
                forget.Margin = new Thickness(10, 0, 0, 0);
                forget.Click += async (s, e) => await Forget(permission);
                row.Children.Add(forget.At(0, 3));
                box.Children.Add(row);
            }
            return box;
        }

        /// <summary>Changes the answer to one thing a site asked for.</summary>
        public Task SetAllowed(SitePermission p, bool allowed) => Change(p, allowed ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny);

        /// <summary>Forgets the answer to one thing a site asked for: it asks again next time.</summary>
        public Task Forget(SitePermission p) => Change(p, CoreWebView2PermissionState.Default);

        /// <summary>Forgets every answer for a site.</summary>
        public async Task ForgetSite(SitePermissionGroup g)
        {
            var profile = await Profile();
            if (profile == null) return;
            foreach (var p in g.Permissions.ToList()) await Set(profile, p, CoreWebView2PermissionState.Default);
            await (Filling = Fill());
        }

        /// <summary>Changes one answer, then lists them again.</summary>
        private async Task Change(SitePermission p, CoreWebView2PermissionState state)
        {
            var profile = await Profile();
            if (profile == null) return;
            await Set(profile, p, state);
            await (Filling = Fill());
        }

        /// <summary>Gives the engine an answer for a site (a kind the engine doesn't know is left alone).</summary>
        private async Task Set(CoreWebView2Profile profile, SitePermission p, CoreWebView2PermissionState state)
        {
            if (!Enum.TryParse(p.Kind, out CoreWebView2PermissionKind kind)) return;
            try { await profile.SetPermissionStateAsync(kind, p.Origin, state); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException || ex is ArgumentException)
            {
                Dialogs.Error(this, Lang.T("The answer couldn't be changed: {0}", ex.Message));
            }
        }
    }
}
