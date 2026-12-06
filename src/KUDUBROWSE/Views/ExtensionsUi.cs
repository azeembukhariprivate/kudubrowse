// Chrome extensions in the browser (Core/Extensions.cs): added from a folder or from the Chrome Web Store (the package is
// checked against the extension's id and signature first), each room's engine profile kept in step with the list, and
// the Extensions window. The engine shows no extension buttons, so an extension's pop-up and options open in a tab.
// Extensions never run in private windows. Nothing is sent anywhere except the download the person asks for.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Kudubrowse.Controls;
using Kudubrowse.Core;
using Microsoft.Web.WebView2.Core;

namespace Kudubrowse.Views
{
    public static class ExtensionsUi
    {
        private static ExtensionList _list;
        /// <summary>The rooms whose engine profile was put in step this session (the work, so it's done once).</summary>
        private static readonly Dictionary<string, Task> Ready = new Dictionary<string, Task>();
        /// <summary>What went wrong with an extension in the engine (by key), shown in the window.</summary>
        private static readonly Dictionary<string, string> Problems = new Dictionary<string, string>();

        /// <summary>The extensions added.</summary>
        public static ExtensionList All => _list ?? (_list = ExtensionList.Load(Path.Combine(BrowserLibrary.Folder, "extensions.txt")));
        /// <summary>Where their files are kept.</summary>
        public static string Folder => Path.Combine(BrowserLibrary.Folder, "Extensions");

        /// <summary>For the self-test: read the list again from <see cref="BrowserLibrary.Folder"/>.</summary>
        public static void Reload()
        {
            _list = null;
            Ready.Clear();
        }

        /// <summary>What went wrong with an extension in the engine, or null.</summary>
        public static string ProblemWith(AddedExtension e) => Problems.TryGetValue(e.Key, out var p) ? p : null;

        /// <summary>
        /// Called as a page of a room starts (before it loads anything): that room's extensions are put in step once a
        /// session, so they work on the first page too. Private windows get none.
        /// </summary>
        public static Task Prepare(CoreWebView2 core, string room, bool isPrivate)
        {
            if (isPrivate || !All.EverUsed) return Task.CompletedTask;
            if (!Ready.TryGetValue(room ?? Rooms.DefaultId, out var work))
                Ready[room ?? Rooms.DefaultId] = work = InStep(core.Profile);
            return work;
        }

        /// <summary>Puts a room's engine profile in step with the list: added, turned on or off, removed.</summary>
        private static async Task InStep(CoreWebView2Profile profile)
        {
            try
            {
                var present = (await profile.GetBrowserExtensionsAsync()).ToList();
                var wanted = new HashSet<string>(All.All.Where(e => e.EngineId != null).Select(e => e.EngineId));
                // Only extensions KUDUBROWSE added and then removed are taken out: the engine has some of its own.
                var gone = Gone();
                foreach (var p in present.Where(p => gone.Contains(p.Id) && !wanted.Contains(p.Id)).ToList())
                {
                    try
                    {
                        await p.RemoveAsync();
                        present.Remove(p);
                    }
                    catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException) { }
                }
                foreach (var e in All.All.ToList())
                {
                    try
                    {
                        var there = present.FirstOrDefault(p => p.Id == e.EngineId);
                        if (there == null)
                        {
                            if (!Directory.Exists(e.Folder) || !IsOurs(e.Folder)) throw new DirectoryNotFoundException(e.Folder);
                            there = await profile.AddBrowserExtensionAsync(e.Folder);
                            if (e.EngineId != there.Id)
                            {
                                e.EngineId = there.Id;
                                All.Save();
                            }
                        }
                        if (there.IsEnabled != e.On) await there.EnableAsync(e.On);
                        Problems.Remove(e.Key);
                    }
                    catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException)
                    {
                        Problems[e.Key] = Lang.T("It couldn't be started: {0}", ex.Message);
                    }
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException || ex is NotImplementedException)
            {
                // The engine can't do extensions here (too old, or it refused): every extension says why.
                foreach (var e in All.All) Problems[e.Key] = Lang.T("It couldn't be started: {0}", ex.Message);
            }
        }

        /// <summary>The engine's ids of extensions removed (or replaced by a newer version), to take out of every room.</summary>
        private static string GonePath => Path.Combine(BrowserLibrary.Folder, "extensions-removed.txt");

        private static HashSet<string> Gone()
        {
            try { return new HashSet<string>(File.Exists(GonePath) ? File.ReadAllLines(GonePath).Where(ExtensionList.ValidKey) : Enumerable.Empty<string>()); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return new HashSet<string>(); }
        }

        private static void NoteGone(string engineId)
        {
            if (engineId == null) return;
            var gone = Gone();
            if (!gone.Add(engineId)) return;
            try { File.WriteAllLines(GonePath, gone); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>Puts every room in step now (after a change in the window).</summary>
        public static async Task InStepEverywhere()
        {
            Ready.Clear();
            foreach (var room in BrowserRooms.All.All)
            {
                var core = await BrowserRooms.Hidden(room.Id);
                if (core == null)
                {
                    foreach (var e in All.All) Problems[e.Key] = Lang.T("It couldn't be started: {0}", room.Name);
                    continue;
                }
                var work = InStep(core.Profile);
                Ready[room.Id] = work;
                await work;
            }
        }

        /// <summary>True for a folder inside KUDUBROWSE's Extensions folder.</summary>
        private static bool IsOurs(string folder)
        {
            try { return Path.GetFullPath(folder).StartsWith(Path.GetFullPath(Folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { return false; }
        }

        /// <summary>A new folder for an extension's files (a fresh one each time, so files the engine has open are never written over).</summary>
        private static string NewFolder(string key) => Path.Combine(Folder, key + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        /// <summary>
        /// Adds an unpacked extension from a folder (its files are copied). Asks first, showing what it may do, unless
        /// <paramref name="ask"/> is false. Null when added, else what's wrong (or "" when the person said no).
        /// </summary>
        public static async Task<string> AddFolder(Window owner, string source, bool ask = true)
        {
            var manifest = ExtensionManifest.Read(source, out var problem);
            if (manifest == null) return problem;
            if (IsOurs(source)) return Lang.T("That folder is KUDUBROWSE's own copy of an extension.");
            if (ask && !ExtensionAskWindow.Ask(owner, manifest, false)) return string.Empty;
            var key = All.NewFolderKey();
            var folder = NewFolder(key);
            if (!await Task.Run(() => ExtensionFiles.CopyFolder(source, folder))) return Lang.T("The extension's files couldn't be copied.");
            await Put(new AddedExtension { Key = key, Name = manifest.Name, Version = manifest.Version, Folder = folder });
            return null;
        }

        /// <summary>
        /// Adds (or updates) an extension from the Chrome Web Store: its package is downloaded from Google, checked, then
        /// unpacked. Null when added, else what's wrong (or "" when the person said no).
        /// </summary>
        public static async Task<string> AddFromStore(Window owner, string address, bool ask = true, Func<string, Task<byte[]>> download = null)
        {
            var id = ExtensionStore.IdFrom(address);
            if (id == null) return Lang.T("That isn't the address of an extension in the Chrome Web Store.");
            byte[] crx;
            try { crx = await (download ?? Download)(ExtensionStore.DownloadUrl(id, Web.RuntimeVersion)); }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is IOException || ex is InvalidDataException)
            {
                return Lang.T("The extension couldn't be downloaded: {0}", ex.Message);
            }
            var zip = Crx.Unpack(crx, id, out var key, out var problem);
            if (zip == null) return problem;
            var folder = NewFolder(id);
            if (!await Task.Run(() => ExtensionFiles.Unzip(zip, folder))) return Lang.T("The extension's files couldn't be unpacked.");
            var manifest = ExtensionManifest.Read(folder, out problem);
            if (manifest != null) ExtensionFiles.AddKey(folder, key);
            if (manifest == null || ask && !ExtensionAskWindow.Ask(owner, manifest, true))
            {
                DeleteFolder(folder);
                return problem ?? string.Empty;
            }
            await Put(new AddedExtension { Key = id, Name = manifest.Name, Version = manifest.Version, Folder = folder });
            return null;
        }

        /// <summary>Downloads a store package (150 MB at most).</summary>
        private static async Task<byte[]> Download(string url)
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = ExtensionStore.MostBytes })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.Name);
                using (var response = await http.GetAsync(url))
                {
                    if (!response.IsSuccessStatusCode) throw new HttpRequestException(((int)response.StatusCode).ToString());
                    return await response.Content.ReadAsByteArrayAsync();
                }
            }
        }

        /// <summary>Puts an extension on the list (in place of an older version) and into every room.</summary>
        private static async Task Put(AddedExtension e)
        {
            var old = All.Find(e.Key);
            if (old != null) e.On = old.On;
            if (old != null) NoteGone(old.EngineId);
            All.Put(e);
            await InStepEverywhere();
            if (old != null && old.Folder != e.Folder) DeleteFolder(old.Folder);
        }

        /// <summary>Turns an extension on or off in every room.</summary>
        public static async Task SetOn(AddedExtension e, bool on)
        {
            e.On = on;
            All.Save();
            await InStepEverywhere();
        }

        /// <summary>Removes an extension from every room, and its files.</summary>
        public static async Task Remove(AddedExtension e)
        {
            All.Remove(e);
            NoteGone(e.EngineId);
            Problems.Remove(e.Key);
            await InStepEverywhere();
            DeleteFolder(e.Folder);
        }

        /// <summary>An extension page's address (its pop-up or options), or null when the engine hasn't given it an id yet.</summary>
        public static string PageUrl(AddedExtension e, string page) =>
            e.EngineId == null || string.IsNullOrEmpty(page) ? null : "chrome-extension://" + e.EngineId + "/" + page.TrimStart('/');

        /// <summary>The extension's manifest now, or null.</summary>
        public static ExtensionManifest Manifest(AddedExtension e) => ExtensionManifest.Read(e.Folder, out _);

        private static void DeleteFolder(string folder)
        {
            try { if (IsOurs(folder) && Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }

    /// <summary>Asks before an extension is added, saying what it may do.</summary>
    public sealed class ExtensionAskWindow : Window
    {
        /// <summary>True when the person said yes.</summary>
        public bool Yes { get; private set; }

        /// <summary>Asks; true when the person said yes.</summary>
        public static bool Ask(Window owner, ExtensionManifest m, bool fromStore)
        {
            var w = new ExtensionAskWindow(owner, m, fromStore);
            w.ShowDialog();
            return w.Yes;
        }

        public ExtensionAskWindow(Window owner, ExtensionManifest m, bool fromStore)
        {
            Width = 480;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            Dialogs.Prepare(this, "Add an extension · " + AppInfo.Name, owner);
            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            root.Children.Add(Ui.Heading(Lang.T("Add {0}?", m.Name), 18));
            var about = SiteAppsUi.AsItIs(Ui.Subtle((m.Description.Length > 0 ? m.Description + "  " : string.Empty) + Lang.T("Version {0}", m.Version), 12.5));
            about.TextWrapping = TextWrapping.Wrap;
            root.Children.Add(about.Margin(0, 4, 0, 12));
            root.Children.Add(Ui.Text(Lang.T("It will be able to:"), 13).Margin(0, 0, 0, 4));
            foreach (var power in m.Powers())
                root.Children.Add(Ui.Text("•  " + power, 12.5, wrap: true).Margin(6, 2, 0, 0));
            root.Children.Add(Ui.Subtle(Lang.T("Extensions are made by others. KUDUBROWSE collects nothing, but an extension can see what it's allowed to and send it where it likes, so add only ones you trust."), 12).Margin(0, 12, 0, 0));
            if (!fromStore) root.Children.Add(Ui.Subtle(Lang.T("It comes from a folder on this PC, not from the Chrome Web Store, so nobody has checked it."), 12).Margin(0, 6, 0, 0));
            var buttons = Ui.Row();
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Margin = new Thickness(0, 18, 0, 0);
            var cancel = Ui.Button(Lang.T("Cancel"));
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.Click += (s, e) => Close();
            var add = Ui.Button(Lang.T("Add the extension"), "IconPlus", "PrimaryButton");
            add.Click += (s, e) =>
            {
                Yes = true;
                Close();
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(add);
            root.Children.Add(buttons);
            Content = root;
            Loaded += (s, e) => cancel.Focus();
        }
    }

    /// <summary>The Extensions window: the list, on and off, their pages, removing, and adding.</summary>
    public sealed class ExtensionsWindow : Window
    {
        private static ExtensionsWindow _open;
        private readonly StackPanel _list = new StackPanel();
        private readonly MainWindow _browser;
        private readonly TextBlock _note = Ui.Subtle(string.Empty, 12.5);

        /// <summary>How many extensions are listed (for the self-test).</summary>
        public int Count => ExtensionsUi.All.All.Count;
        /// <summary>The on/off boxes, by key (for the self-test).</summary>
        public Dictionary<string, CheckBox> Switches { get; } = new Dictionary<string, CheckBox>();

        /// <summary>Shows the window (bringing it forward when it's open).</summary>
        public static ExtensionsWindow Show(MainWindow browser)
        {
            if (_open == null || !_open.IsLoaded)
            {
                _open = new ExtensionsWindow(browser);
                _open.Show();
            }
            _open.Activate();
            return _open;
        }

        public ExtensionsWindow(MainWindow browser)
        {
            _browser = browser;
            Width = 600;
            Height = 560;
            Dialogs.Prepare(this, "Extensions · " + AppInfo.Name, browser);
            var root = new Grid { Margin = new Thickness(20, 16, 20, 16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var top = Ui.Column(Ui.Heading("Extensions", 18),
                Ui.Subtle("Extensions from the Chrome Web Store add things to pages, such as dark modes, spell checkers or translation. They're made by others: add only ones you trust.", 12.5).Margin(0, 4, 0, 0),
                Ui.Subtle("Their buttons don't show on the toolbar here: an extension's pop-up and options open in a tab. They don't run in private windows.", 12).Margin(0, 4, 0, 0));
            var buttons = Ui.Row();
            buttons.Margin = new Thickness(0, 12, 0, 8);
            var store = Ui.Small(Ui.Button("Add from the Chrome Web Store...", "IconPlus", "PrimaryButton"));
            store.Click += async (s, e) =>
            {
                var address = Dialogs.Ask(this, Lang.T("Add from the Chrome Web Store"), Lang.T("The extension's address in the Chrome Web Store (open its page there and copy the address)"), string.Empty);
                if (string.IsNullOrWhiteSpace(address)) return;
                await Busy(() => ExtensionsUi.AddFromStore(this, address));
            };
            var folder = Ui.Small(Ui.Button("Add from a folder...", "IconFolder", "SecondaryButton"));
            folder.Margin = new Thickness(8, 0, 0, 0);
            folder.Click += async (s, e) =>
            {
                var picked = Dialogs.PickFolder(this, Lang.T("Choose an unpacked extension's folder (the one with manifest.json in it)"));
                if (picked == null) return;
                await Busy(() => ExtensionsUi.AddFolder(this, picked));
            };
            buttons.Children.Add(store);
            buttons.Children.Add(folder);
            top.Children.Add(buttons);
            _note.Visibility = Visibility.Collapsed;
            top.Children.Add(_note);
            root.Children.Add(top.At(0, 0));
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Margin = new Thickness(0, 8, 0, 0) };
            root.Children.Add(scroll.At(1, 0));
            Content = root;
            ExtensionsUi.All.Changed += Fill;
            Closed += (s, e) => ExtensionsUi.All.Changed -= Fill;
            Loaded += (s, e) => Fill();
        }

        /// <summary>Runs an add, showing what's wrong when it didn't work.</summary>
        private async Task Busy(Func<Task<string>> work)
        {
            IsEnabled = false;
            Cursor = System.Windows.Input.Cursors.Wait;
            try
            {
                var problem = await work();
                _note.Text = problem ?? string.Empty;
                _note.Visibility = string.IsNullOrEmpty(problem) ? Visibility.Collapsed : Visibility.Visible;
                if (!string.IsNullOrEmpty(problem)) _note.Foreground = (System.Windows.Media.Brush)FindResource("WarnText");
            }
            finally
            {
                Cursor = null;
                IsEnabled = true;
                Fill();
            }
        }

        /// <summary>Lists the extensions (built after the window is shown, so its texts call Lang.T).</summary>
        private void Fill()
        {
            _list.Children.Clear();
            Switches.Clear();
            if (ExtensionsUi.All.All.Count == 0)
            {
                _list.Children.Add(Ui.Subtle(Lang.T("No extensions yet."), 12.5).Margin(0, 8, 0, 0));
                return;
            }
            foreach (var ext in ExtensionsUi.All.All.ToList())
            {
                var x = ext;
                var manifest = ExtensionsUi.Manifest(x);
                var info = new StackPanel();
                var name = SiteAppsUi.AsItIs(Ui.Text(x.Name, 13.5));
                name.FontWeight = FontWeights.SemiBold;
                info.Children.Add(name);
                var line = Lang.T("Version {0}", x.Version) + (x.FromStore ? "  ·  " + Lang.T("From the Chrome Web Store") : "  ·  " + Lang.T("From a folder"));
                info.Children.Add(Ui.Subtle(line, 12, false));
                if (manifest != null) info.Children.Add(Ui.Subtle(manifest.Powers()[0], 12).Margin(0, 2, 0, 0));
                var problem = ExtensionsUi.ProblemWith(x);
                if (problem != null)
                {
                    var p = Ui.Subtle(problem, 12);
                    p.Foreground = (System.Windows.Media.Brush)FindResource("WarnText");
                    info.Children.Add(p);
                }
                var actions = Ui.Row();
                actions.Margin = new Thickness(0, 8, 0, 0);
                var on = new CheckBox { Content = Lang.T("On"), IsChecked = x.On, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                on.Click += async (s, e) => await ExtensionsUi.SetOn(x, on.IsChecked == true);
                Switches[x.Key] = on;
                actions.Children.Add(on);
                void Page(string label, string page)
                {
                    var url = ExtensionsUi.PageUrl(x, page);
                    if (url == null) return;
                    var b = Ui.Small(Ui.Button(label, "IconExternal", "SecondaryButton"));
                    b.Margin = new Thickness(0, 0, 8, 0);
                    b.IsEnabled = x.On;
                    b.Click += (s, e) =>
                    {
                        var w = MainWindow.ForBrowsing();
                        w.NewTab(url, true);
                        w.Activate();
                    };
                    actions.Children.Add(b);
                }
                Page(Lang.T("Open"), manifest?.Popup);
                Page(Lang.T("Options"), manifest?.Options);
                var remove = Ui.Small(Ui.Button(Lang.T("Remove"), "IconTrash", "SecondaryButton"));
                remove.Click += async (s, e) =>
                {
                    if (!Dialogs.Confirm(this, Lang.T("Remove {0}? What it kept is removed too.", x.Name))) return;
                    await ExtensionsUi.Remove(x);
                };
                actions.Children.Add(remove);
                info.Children.Add(actions);
                _list.Children.Add(Ui.Card(info, 14).Margin(0, 0, 0, 8));
            }
        }
    }
}
