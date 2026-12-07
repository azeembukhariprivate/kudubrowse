// KUDUBROWSE.exe --self-test: drives the real browser with test pages it makes itself (blocking, bookmarks, history,
// Chrome import, passwords, rooms, downloads, tabs, video, dark pages), with its own profile and session file, keeping
// screenshots.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kudubrowse.Core;
using Kudubrowse.Core.Passwords;

namespace Kudubrowse.Views
{
    /// <summary>
    /// KUDUBROWSE.exe --self-test: opens the real browser window with test pages made on the spot and uses it:
    /// typing addresses, back and forward, new tabs, links that open new windows, pages that close themselves,
    /// reopening closed tabs, zoom, tabs coming back after a restart, and every window in both themes.
    /// Uses its own profile and session file, so nothing of the user's is touched. Writes self-test.log next to
    /// the exe; exits with 0 when everything passed.
    /// </summary>
    public static class SelfTest
    {
        /// <summary>True while the self-test runs (errors are kept instead of shown).</summary>
        public static bool Running { get; private set; }
        /// <summary>Errors that weren't expected.</summary>
        public static List<string> Errors { get; } = new List<string>();

        /// <summary>The self-test's log.</summary>
        private static StringBuilder _log;
        /// <summary>The folder for the test's files.</summary>
        private static string _temp;

        /// <summary>Runs every step (with the made-up Chrome folder given) and returns 0 when all passed.</summary>
        public static async Task<int> Run(string chrome)
        {
            Running = true;
            _log = new StringBuilder();
            _temp = Path.Combine(Path.GetTempPath(), "kudubrowse-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(_temp);
            Web.ProfileFolder = Path.Combine(_temp, "profile");
            // The sound test page plays without a click; "insecure.example" is this PC, for the secure connections step.
            Web.ExtraArguments = "--autoplay-policy=no-user-gesture-required --host-resolver-rules=\"MAP insecure.example 127.0.0.1\"";
            var savedSecure = (Settings.SecureConnections, Settings.InsecureSites);
            var savedForget = (Settings.ForgetWhenClosing, Settings.ForgetCookies, Settings.ForgetHistory, Settings.ForgetSites, Settings.ForgetPending);
            Settings.SecureConnections = true;
            Settings.InsecureSites = new List<string>();
            Settings.ForgetWhenClosing = ForgetMode.Off;
            Settings.ForgetPending = false;
            var savedMuted = Settings.MutedSites;
            var savedSide = Settings.TabsOnSide;
            Settings.TabsOnSide = false;
            Settings.MutedSites = new List<string>();
            Session.DefaultFile = Path.Combine(_temp, "session.txt");
            Core.Blocking.BlockLists.DownloadFolder = Path.Combine(_temp, "lists");
            BrowserLibrary.Folder = Path.Combine(_temp, "library");
            BrowserLibrary.Reload();
            if (chrome != null) Core.Library.ChromeImport.UserDataFolder = Path.GetFullPath(chrome);
            Core.Library.History.KeepFor = TimeSpan.FromDays(36500); // the made-up Chrome history is old
            var wasRegistered = ShellIntegration.IsRegistered;
            PasswordStore.Reload();
            BrowserRooms.Reload();
            Downloads.Folder = Path.Combine(_temp, "downloads");
            Downloads.ListFile = Path.Combine(_temp, "downloads.json");
            Downloads.Reload();
            var savedDownloads = (Settings.AskWhereToSave, Settings.SortDownloads, Settings.FastDownloads);
            (Settings.AskWhereToSave, Settings.SortDownloads, Settings.FastDownloads) = (false, false, true);
            Verify.AutoAnswer = true;
            var savedOffer = Settings.OfferToSavePasswords;
            Settings.OfferToSavePasswords = true;
            var savedAllowed = Settings.AllowedSites;
            var savedBlocking = (Settings.BlockAds, Settings.HideCookieBanners, Settings.BlockPopups);
            Settings.AllowedSites = new List<string>();
            Settings.BlockAds = Settings.HideCookieBanners = true;
            // The early steps open windows with clicks made by a script, which pop-up blocking (rightly) stops;
            // it's switched on for the blocking step.
            Settings.BlockPopups = false;
            Blocker.SettingsChanged();
            var savedTheme = Settings.Theme;
            var savedRestore = Settings.RestoreTabs;
            Settings.RestoreTabs = true;

            await Step("Load themes and styles", () =>
            {
                ThemeManager.Init(ThemeMode.Light);
                foreach (var key in new[] { "WindowBg", "SurfaceBg", "SurfaceAltBg", "Text", "SubtleText", "Accent", "BorderBrush", "InputBorder", "InputBg", "HoverBg",
                                            "GhostButton", "PrimaryButton", "ChipRadio", "IconGlobe", "IconHome", "IconLock", "IconArrowLeft", "IconArrowRight", "IconRefresh",
                                            "IconMore", "IconPlus", "IconClose" })
                    Application.Current.FindResource(key);
                return Task.CompletedTask;
            });
            await Step("Edge engine (WebView2) is there", () =>
            {
                var version = Web.RuntimeVersion;
                Note("WebView2 " + version);
                Expect(version != null, "WebView2 runtime");
                return Task.CompletedTask;
            });

            await Step("The block lists that come with the app load", async () =>
            {
                await Task.Run(Blocker.Load);
                Note($"{Blocker.RuleCount} blocking rules, {Blocker.HidingCount} hiding rules");
                Expect(Blocker.RuleCount > 20000, "the real lists (found " + Blocker.RuleCount + " rules)");
                Expect(Blocker.ShouldBlock("https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js", "news.example.com",
                    Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.Script), "a well-known ad script is blocked");
                Expect(!Blocker.ShouldBlock("https://news.example.com/app.js", "news.example.com",
                    Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.Script), "the site's own script is not");
            });

            var first = Page("first.html", "First page", "<a id='next' href='second.html'>Second page</a> <button id='pop' onclick=\"window.open('popup.html')\">Open a window</button>");
            var second = Page("second.html", "Second page", "<p>The second page.</p>");
            Page("popup.html", "Pop-up page", "<button id='close' onclick='window.close()'>Close me</button>");

            MainWindow main = null;
            await Step("New window with a new tab", () =>
            {
                main = new MainWindow();
                OffScreen(main);
                main.Show();
                main.Start(null);
                Pump();
                Expect(main.Tabs.Count == 1 && main.Current.IsBlank, "one new tab");
                return Task.CompletedTask;
            });
            if (main != null)
            {
                await Step("Type a page's address", async () =>
                {
                    main.Go(first);
                    // The engine's very first start can be slow (after Windows has just updated it): up to a minute.
                    var startedAt = DateTime.UtcNow;
                    await Wait(() => main.Current.Title == "First page", 60, "the first page");
                    Note($"the first page took {(DateTime.UtcNow - startedAt).TotalSeconds:0.0}s (the engine starting)");
                    Expect(main.Title.StartsWith("First page"), "window title");
                    Expect(main.AddressText.StartsWith("file:///"), "address shown: " + main.AddressText);
                    await Capture(main, "first page");
                });
                await Step("Follow a link, back and forward", async () =>
                {
                    await main.Current.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('next').click()");
                    await Wait(() => main.Current.Title == "Second page", 20, "the second page");
                    await Wait(() => main.Current.CanGoBack, 10, "back to be possible");
                    main.Current.GoBack();
                    await Wait(() => main.Current.Title == "First page", 20, "back to the first page");
                    await Wait(() => main.Current.CanGoForward, 10, "forward to be possible");
                    main.Current.GoForward();
                    await Wait(() => main.Current.Title == "Second page", 20, "forward to the second page");
                });
                await Step("A link that opens a new window opens a tab, and the page can close it", async () =>
                {
                    main.Current.GoBack();
                    await Wait(() => main.Current.Title == "First page", 20, "the first page");
                    var opener = main.Current;
                    await opener.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('pop').click()");
                    await Wait(() => main.Tabs.Count == 2 && main.Current.Title == "Pop-up page", 20, "the pop-up tab");
                    Expect(main.Tabs[1] == main.Current, "opens next to the page that opened it");
                    await main.Current.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('close').click()");
                    await Wait(() => main.Tabs.Count == 1, 20, "the pop-up to close itself");
                    Expect(main.Current == opener, "back on the first page");
                });
                await Step("New tab page, typing in it, closing and reopening a tab", async () =>
                {
                    var tab = main.NewTab(select: true);
                    Pump();
                    Expect(main.Tabs.Count == 2 && main.Current == tab && tab.IsBlank, "a new blank tab");
                    main.Go(second);
                    await Wait(() => tab.Title == "Second page", 20, "the second page in the new tab");
                    main.CloseTab(tab);
                    Expect(main.Tabs.Count == 1, "tab closed");
                    main.ReopenClosedTab();
                    await Wait(() => main.Tabs.Count == 2 && main.Current.Title == "Second page", 20, "the closed tab to come back");
                });
                await Step("Zoom", async () =>
                {
                    main.Current.Zoom = 1.5;
                    Pump();
                    Expect(Math.Abs(main.Current.Zoom - 1.5) < 0.01, "zoomed to 150%");
                    main.Current.Zoom = 1;
                    await Task.CompletedTask;
                });
                await Step("Ads, trackers and pop-ups are blocked", async () =>
                {
                    var keep = main.Tabs.ToList();
                    try
                    {
                        Settings.BlockPopups = true;
                        Blocker.SettingsChanged();
                        Blocker.UseRules("||ads.kudutest.invalid^\n||tracker.kudutest.invalid^\n##.ad-box\nkudutest.example##.promo");
                        Page("ads.html", "Page with ads",
                            "<img id='ad' src='https://ads.kudutest.invalid/banner.png'><script src='https://tracker.kudutest.invalid/t.js'></script>" +
                            "<div class='ad-box'>An ad</div><div class='promo'>A promotion</div><div class='content'>The article</div>" +
                            "<script>setTimeout(() => window.open('https://kudutest.example/second.html'), 100)</script>");
                        var tab = main.NewTab(select: true);
                        await tab.EnsureView();
                        tab.View.CoreWebView2.SetVirtualHostNameToFolderMapping("kudutest.example", _temp, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                        var before = main.Tabs.Count;
                        main.Go("https://kudutest.example/ads.html");
                        await Wait(() => tab.Title == "Page with ads" && !tab.IsLoading, 20, "the page with ads");
                        await Task.Delay(800);
                        Expect(tab.Blocked >= 2, "the ad and the tracker blocked (blocked: " + tab.Blocked + ")");
                        var probe = await tab.View.CoreWebView2.ExecuteScriptAsync(
                            "JSON.stringify({ guarded: window.open.toString().indexOf('lastInput') >= 0, active: navigator.userActivation && navigator.userActivation.isActive, webview: !!(window.chrome && window.chrome.webview) })");
                        Note("pop-up check: " + probe + $", blocked {tab.PopupsBlocked}, tabs {main.Tabs.Count} (before {before})");
                        Expect(tab.PopupsBlocked == 1 && main.Tabs.Count == before, $"the pop-up blocked (counted {tab.PopupsBlocked}, tabs {main.Tabs.Count} instead of {before}, page: {probe})");
                        Expect(await Display(tab, ".ad-box") == "none", "the general hiding rule");
                        Expect(await Display(tab, ".promo") == "none", "the site's own hiding rule");
                        Expect(await Display(tab, ".content") != "none", "the article still shown");
                        await Capture(main, "ads blocked");
                        var shield = main.ShowShield();
                        Pump();
                        Screenshots.All("Shield");
                        shield.IsOpen = false;

                        // Allow the site: nothing is blocked after reloading.
                        Blocker.SetAllowed(tab.PageHost, true);
                        Expect(Settings.AllowedSites.Contains("kudutest.example"), "the site is in the allowed list");
                        await tab.RefreshBlocking();
                        tab.Reload();
                        await Wait(() => !tab.IsLoading && main.Tabs.Count == before + 1, 20, "the reload, and the pop-up opening this time");
                        await Task.Delay(500);
                        Expect(tab.Blocked == 0, "nothing blocked on an allowed site");
                        Expect(await Display(tab, ".ad-box") != "none", "nothing hidden on an allowed site");
                    }
                    finally
                    {
                        Blocker.SetAllowed("kudutest.example", false);
                        foreach (var t in main.Tabs.Where(t => !keep.Contains(t)).ToList()) main.CloseTab(t);
                        main.Select(keep.Last());
                    }
                });
                await Step("History, bookmarks, the bookmarks bar and suggestions", async () =>
                {
                    var keep = main.Tabs.ToList();
                    try
                    {
                        var tab = main.NewTab(select: true);
                        await tab.EnsureView();
                        tab.View.CoreWebView2.SetVirtualHostNameToFolderMapping("kudutest.example", _temp, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                        main.Go("https://kudutest.example/second.html");
                        await Wait(() => tab.Title == "Second page" && !tab.IsLoading, 20, "the second page");
                        await Wait(() => BrowserLibrary.History.Search("kudutest.example/second").Count == 1, 10, "the page in the history");
                        Expect(BrowserLibrary.History.Search("second").First().Title == "Second page", "its title in the history");
                        var panel = main.ShowBookmarkPanel();
                        Pump();
                        Screenshots.All("Bookmark added");
                        panel.IsOpen = false;
                        Pump();
                        Expect(BrowserLibrary.Bookmarks.Contains("https://kudutest.example/second.html"), "bookmarked");
                        Expect(main.BarVisible, "the bookmarks bar shows");
                        var s = main.TypeInAddress("kudutest");
                        Pump();
                        Screenshots.All("Suggestions");
                        main.CloseSuggestions();
                        Expect(s.Count >= 2 && s[0].Url == "https://kudutest.example/second.html", "the bookmark suggested first (got " + string.Join(", ", s.Select(x => x.Url)) + ")");
                        var lib = LibraryWindow.Show(main, false);
                        OffScreen(lib);
                        Pump();
                        lib.Search("second");
                        Expect(lib.ItemCount >= 2, "the history window lists the page under its day");
                        Screenshots.One(lib, "History");
                        LibraryWindow.Show(main, true);
                        Pump();
                        Expect(lib.ShowingBookmarks && lib.ItemCount == 1, "the bookmarks list");
                        Screenshots.One(lib, "Bookmarks");
                        lib.Close();
                        BrowserLibrary.SaveAll();
                        BrowserLibrary.Reload();
                        Expect(BrowserLibrary.History.Search("second").Count == 1 && BrowserLibrary.Bookmarks.Contains("https://kudutest.example/second.html"), "both kept after closing");
                    }
                    finally
                    {
                        foreach (var t in main.Tabs.Where(t => !keep.Contains(t)).ToList()) main.CloseTab(t);
                        main.Select(keep.Last());
                    }
                });
                await Step("Bring bookmarks and history from Chrome", async () =>
                {
                    Expect(chrome != null, "a made-up Chrome profile (--chrome folder)");
                    var w = new ImportWindow(main);
                    OffScreen(w);
                    w.Show();
                    Pump();
                    Screenshots.One(w, w.Title);
                    await w.Run();
                    Note(ImportWindow.LastResult);
                    Expect(ImportWindow.LastResult.Contains("4 bookmarks added") && ImportWindow.LastResult.Contains("3001 pages added"), "everything brought over: " + ImportWindow.LastResult);
                    Expect(BrowserLibrary.Bookmarks.Bar.Children.Any(b => b.Title == "Kerala Tourism"), "Chrome's bar on our bar");
                    await w.Run();
                    Expect(ImportWindow.LastResult.Contains("0 bookmarks added") && ImportWindow.LastResult.Contains("0 pages added"), "nothing twice: " + ImportWindow.LastResult);
                    Screenshots.One(w, w.Title + " done");
                    w.Close();
                    ShowAndClose(new WelcomeWindow(main));
                });
                await Step("Passwords: offered to save after signing in, filled when picked, strong ones suggested", async () =>
                {
                    var keep = main.Tabs.ToList();
                    try
                    {
                        Page("login.html", "Sign in", "<form action='second.html'><input id='user' autocomplete='username'><input id='pass' type='password'><button id='go'>Sign in</button></form>");
                        Page("signup.html", "Sign up", "<form><input id='email' type='email'><input id='p1' type='password' autocomplete='new-password'><input id='p2' type='password' autocomplete='new-password'><button>Join</button></form>");
                        var tab = main.NewTab(select: true);
                        await tab.EnsureView();
                        tab.View.CoreWebView2.SetVirtualHostNameToFolderMapping("kudutest.example", _temp, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                        main.Go("https://kudutest.example/login.html");
                        await Wait(() => tab.Title == "Sign in" && !tab.IsLoading, 20, "the sign-in page");
                        await tab.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('user').value = 'azeem'; document.getElementById('pass').value = 'Kochi-2025!'; document.getElementById('go').click();");
                        await Wait(() => tab.PendingLogin != null, 10, "the offer to save the password");
                        await Wait(() => tab.Title == "Second page", 10, "the page after signing in");
                        Expect(main.SaveBarShown, "the save bar shows");
                        Screenshots.All("Save password");
                        main.SavePendingLogin();
                        Expect(!main.SaveBarShown, "the bar goes away");
                        PasswordStore.Reload();
                        var saved = PasswordStore.Vault.For("https://kudutest.example/login.html");
                        Expect(saved.Count == 1 && saved[0].Username == "azeem" && saved[0].Password == "Kochi-2025!", "saved, encrypted, and read back");
                        var raw = File.ReadAllText(PasswordStore.Vault.File);
                        Expect(!raw.Contains("Kochi-2025") && !raw.Contains("azeem"), "the file isn't readable as it is");

                        // Back on the sign-in page: the list next to the box, and filling once a login is picked.
                        main.Go("https://kudutest.example/login.html");
                        await Wait(() => tab.Title == "Sign in" && !tab.IsLoading, 20, "the sign-in page again");
                        Expect(await Value(tab, "pass") == "", "nothing filled before a login is picked");
                        await tab.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('user').focus()");
                        await Wait(() => main.FillChoices.Contains("login:azeem"), 10, "the saved login offered");
                        Screenshots.All("Saved login offered");
                        main.ChooseFill("login:azeem");
                        await WaitAsync(async () => await Value(tab, "pass") == "Kochi-2025!", 10, "the password filled");
                        Expect(await Value(tab, "user") == "azeem", "the name filled");

                        // A page that's not the same site gets nothing.
                        main.Go("https://kudutest.example/second.html");
                        await Wait(() => tab.Title == "Second page" && !tab.IsLoading, 20, "another page");
                        Expect(PasswordStore.Vault.For("https://other.example/").Count == 0, "no logins for another site");

                        // The list is for the page it was shown on: if the page goes to another site before a login is
                        // picked (a trick a page that opened this tab could try), the list goes away and nothing is sent.
                        tab.View.CoreWebView2.SetVirtualHostNameToFolderMapping("kudutest-other.example", _temp, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                        main.Go("https://kudutest.example/login.html");
                        await Wait(() => tab.Title == "Sign in" && !tab.IsLoading, 20, "the sign-in page once more");
                        await tab.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('user').focus()");
                        await Wait(() => main.FillListOpen && main.FillChoices.Contains("login:azeem"), 10, "the saved login offered again");
                        await tab.View.CoreWebView2.ExecuteScriptAsync("location.href = 'https://kudutest-other.example/login.html'");
                        await Wait(() => tab.Url.StartsWith("https://kudutest-other.example/") && !tab.IsLoading, 20, "the page to move to another site");
                        Expect(!main.FillListOpen, "the list closed when the page moved on");
                        main.ChooseFill("login:azeem");
                        Expect(!tab.Fill("https://kudutest.example", "azeem", "Kochi-2025!"), "a login is never sent to another site");
                        await Task.Delay(500);
                        Expect(await Value(tab, "pass") == "", "nothing filled on the other site");

                        // Signing up: a strong password is suggested and fills both boxes.
                        main.Go("https://kudutest.example/signup.html");
                        await Wait(() => tab.Title == "Sign up" && !tab.IsLoading, 20, "the sign-up page");
                        await tab.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('p1').focus()");
                        await Wait(() => main.FillChoices.Contains("generated"), 10, "a strong password suggested");
                        main.ChooseFill("generated");
                        await WaitAsync(async () => (await Value(tab, "p1")).Length == 16, 10, "the strong password filled");
                        Expect(await Value(tab, "p1") == await Value(tab, "p2"), "both boxes the same");

                        var w = PasswordsWindow.Show(main);
                        OffScreen(w);
                        Pump();
                        Expect(w.RowCount == 1, "the passwords window lists it");
                        Screenshots.One(w, "Passwords");
                        var csv = Path.Combine(_temp, "Chrome Passwords.csv");
                        File.WriteAllText(csv, "name,url,username,password,note\nshop,https://shop.example/login,me,Pa55-word!x,\nbank,https://bank.example/,me,another-Pa55,\n");
                        var imp = new ImportPasswordsWindow(w);
                        var msg = imp.Import(csv, true);
                        Note(msg);
                        Expect(msg.StartsWith("2 passwords brought over") && !File.Exists(csv), "brought over from the file, and the file deleted: " + msg);
                        Pump();
                        Expect(w.RowCount == 3, "three passwords listed");
                        Screenshots.One(w, "Passwords after bringing them from Chrome");
                        w.Close();
                    }
                    finally
                    {
                        foreach (var t in main.Tabs.Where(t => !keep.Contains(t)).ToList()) main.CloseTab(t);
                        main.Select(keep.Last());
                    }
                });
                await Step("Two-step sign-in codes: kept with a login, offered in the code box, filled with the password", async () =>
                {
                    var tab = main.NewTab(select: true);
                    Login login = null;
                    try
                    {
                        Page("code.html", "Code", "<form><p>Enter the 6-digit code from your app</p><input id='otp' autocomplete='one-time-code' inputmode='numeric'><button>Go</button></form>");
                        Page("digits.html", "Digits", "<form>" + string.Concat(Enumerable.Range(1, 6).Select(i => $"<input id='d{i}' name='otp{i}' maxlength='1' size='1'>")) + "</form>");
                        Page("logincode.html", "Sign in with a code", "<form><input id='user' autocomplete='username'><input id='pass' type='password'><input id='totp' name='totp'><button>Sign in</button></form>");
                        login = PasswordStore.Vault.Save("https://kudutest.example/", "codes-test", "Munnar-2026!");
                        Expect(!PasswordStore.Vault.SetCodeKey(login, "not a key"), "a wrong key isn't kept");
                        Expect(PasswordStore.Vault.SetCodeKey(login, "otpauth://totp/Test:codes-test?secret=JBSWY3DPEHPK3PXP&issuer=Test"), "the key kept");
                        PasswordStore.Reload();
                        login = PasswordStore.Vault.Find("https://kudutest.example", "codes-test");
                        Expect(login?.CodeKey != null, "read back from the encrypted file");
                        bool IsCode(string v) => new[] { -30, 0, 30 }.Any(d => v == login.CodeNow(DateTimeOffset.UtcNow.AddSeconds(d)));

                        await tab.EnsureView();
                        tab.View.CoreWebView2.SetVirtualHostNameToFolderMapping("kudutest.example", _temp, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                        main.Go("https://kudutest.example/code.html");
                        await Wait(() => tab.Title == "Code" && !tab.IsLoading, 20, "the code page");
                        await tab.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('otp').focus()");
                        await Wait(() => main.FillListOpen && main.FillChoices.Contains("code:codes-test"), 10, "the code offered next to the box");
                        Expect(await Value(tab, "otp") == "", "nothing filled before it's picked");
                        Screenshots.All("Sign-in code offered");
                        main.ChooseFill("code:codes-test");
                        await WaitAsync(async () => IsCode(await Value(tab, "otp")), 10, "the code filled");

                        main.Go("https://kudutest.example/digits.html");
                        await Wait(() => tab.Title == "Digits" && !tab.IsLoading, 20, "the page with a box per digit");
                        await tab.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('d1').focus()");
                        await Wait(() => main.FillChoices.Contains("code:codes-test"), 10, "offered again");
                        main.ChooseFill("code:codes-test");
                        await WaitAsync(async () => IsCode(await tab.View.CoreWebView2.ExecuteScriptAsync(
                            "[1,2,3,4,5,6].map(i => document.getElementById('d' + i).value).join('')") is string v ? v.Trim('\"') : ""), 10, "a digit in each box");

                        main.Go("https://kudutest.example/logincode.html");
                        await Wait(() => tab.Title == "Sign in with a code" && !tab.IsLoading, 20, "a sign-in page with a code box");
                        await tab.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('user').focus()");
                        await Wait(() => main.FillChoices.Contains("login:codes-test"), 10, "the login offered");
                        main.ChooseFill("login:codes-test");
                        await WaitAsync(async () => await Value(tab, "pass") == "Munnar-2026!", 10, "the password filled");
                        Expect(IsCode(await Value(tab, "totp")), "and the code with it");

                        Expect(!File.ReadAllText(PasswordStore.Vault.File).Contains("JBSWY3DP"), "the key isn't readable in the file");
                    }
                    finally
                    {
                        if (login != null) PasswordStore.Vault.Remove(login);
                        main.CloseTab(tab);
                    }
                });
                await Step("A copied password is kept out of the clipboard history and leaves the clipboard again", async () =>
                {
                    var usual = SecretClipboard.ClearAfter;
                    SecretClipboard.ClearAfter = TimeSpan.FromSeconds(2);
                    try
                    {
                        Expect(SecretClipboard.Copy("self-test secret 1"), "copied");
                        var data = Clipboard.GetDataObject();
                        Expect(Clipboard.GetText() == "self-test secret 1", "the secret on the clipboard");
                        Expect(data.GetDataPresent(SecretClipboard.NotInHistory) && data.GetDataPresent(SecretClipboard.NotInCloud) && data.GetDataPresent(SecretClipboard.NotForMonitors),
                            "marked to stay out of the clipboard history and the shared clipboard");
                        await Wait(() => !Clipboard.ContainsText(), 15, "the secret gone from the clipboard by itself");

                        // Something copied afterwards is left alone.
                        Expect(SecretClipboard.Copy("self-test secret 2"), "copied again");
                        Clipboard.SetText("copied by the person afterwards");
                        await Task.Delay(3500);
                        Expect(Clipboard.GetText() == "copied by the person afterwards", "what was copied afterwards is still there");
                        Clipboard.Clear();
                    }
                    finally
                    {
                        SecretClipboard.ClearAfter = usual;
                    }
                });

                await Step("Rooms keep logins apart; private windows keep nothing", async () =>
                {
                    var keep = main.Tabs.ToList();
                    try
                    {
                        async Task<BrowserTab> Open(MainWindow w, string room, string url)
                        {
                            var t = w.NewTab(select: true, room: room);
                            await t.EnsureView();
                            t.View.CoreWebView2.SetVirtualHostNameToFolderMapping("kudutest.example", _temp, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                            w.Go(url);
                            await Wait(() => t.Url.StartsWith(url) && !t.IsLoading, 20, "the page in room " + room);
                            return t;
                        }
                        async Task<string> Cookie(BrowserTab t) => JsonText(await t.View.CoreWebView2.ExecuteScriptAsync("document.cookie"));

                        var personal = await Open(main, Rooms.DefaultId, "https://kudutest.example/second.html");
                        await personal.View.CoreWebView2.ExecuteScriptAsync("document.cookie = 'who=personal; max-age=3600; path=/'");
                        var work = await Open(main, "room-1", "https://kudutest.example/second.html");
                        Expect(await Cookie(work) == string.Empty, "the Work room doesn't see Personal's cookie (it saw \"" + await Cookie(work) + "\")");
                        await work.View.CoreWebView2.ExecuteScriptAsync("document.cookie = 'who=work; max-age=3600; path=/'");
                        Expect(await Cookie(personal) == "who=personal", "Personal keeps its own");
                        Expect(work.Header.BorderThickness.Top > 0 && personal.Header.BorderThickness.Top == 0, "the Work tab shows its room's colour");
                        Screenshots.All("Rooms");

                        // A private window: no history, not kept for next time, and its cookies go when it closes.
                        var priv = main.NewPrivateWindow();
                        OffScreen(priv);
                        var p = await Open(priv, Rooms.DefaultId, "https://kudutest.example/second.html?private=1");
                        Expect(p.IsPrivate && priv.Title.Contains("(private)"), "a private tab");
                        await p.View.CoreWebView2.ExecuteScriptAsync("document.cookie = 'who=secret; max-age=3600; path=/'");
                        Expect(await Cookie(personal) == "who=personal", "the private window doesn't touch the normal one");
                        Screenshots.One(priv, "Private window");
                        Expect(BrowserLibrary.History.Search("private=1").Count == 0, "no history from the private window");
                        MainWindow.SaveAll();
                        Expect(!Session.Load().Tabs.Any(t => t.Url.Contains("private=1")), "private tabs aren't kept for next time");
                        priv.Close();
                        await Task.Delay(1500);
                        var priv2 = main.NewPrivateWindow();
                        OffScreen(priv2);
                        var p2 = await Open(priv2, Rooms.DefaultId, "https://kudutest.example/second.html?private=2");
                        Expect(await Cookie(p2) == string.Empty, "a new private window starts with nothing (it saw \"" + await Cookie(p2) + "\")");
                        priv2.Close();

                        // Clearing one site's data signs out of it.
                        await personal.ClearSiteData();
                        await Wait(() => !personal.IsLoading, 10, "the reload after clearing");
                        Expect(await Cookie(personal) == string.Empty, "the site's cookie cleared");
                        Expect(await Cookie(work) == "who=work", "other rooms untouched");
                    }
                    finally
                    {
                        foreach (var t in main.Tabs.Where(t => !keep.Contains(t)).ToList()) main.CloseTab(t);
                        main.Select(keep.Last());
                    }
                });
                await Step("Downloads, sleeping tabs and one running copy", async () =>
                {
                    var keep = main.Tabs.ToList();
                    try
                    {
                        File.WriteAllText(Path.Combine(_temp, "notes.txt"), "Downloaded by the self-test.");
                        Page("files.html", "Files", "<a id='dl' href='notes.txt' download>Download the notes</a>");
                        var tab = main.NewTab(select: true);
                        await tab.EnsureView();
                        tab.View.CoreWebView2.SetVirtualHostNameToFolderMapping("kudutest.example", _temp, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                        main.Go("https://kudutest.example/files.html");
                        await Wait(() => tab.Title == "Files" && !tab.IsLoading, 20, "the files page");
                        await tab.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('dl').click()");
                        await Wait(() => Downloads.Items.Any(i => i.Done && i.FileName.StartsWith("notes")), 20, "the download to finish");
                        var item = Downloads.Items.First(i => i.Done);
                        Expect(File.ReadAllText(item.Path) == "Downloaded by the self-test.", "the file arrived whole");
                        Expect(item.Path.StartsWith(Downloads.Folder), "in the downloads folder");
                        var dw = DownloadsWindow.Show(main);
                        OffScreen(dw);
                        Pump();
                        Expect(dw.ItemCount == 1, "listed");
                        Screenshots.One(dw, "Downloads");
                        dw.Close();

                        // Sleeping: a tab that isn't shown goes to sleep, and wakes when clicked.
                        BrowserTab.SleepAfter = TimeSpan.Zero;
                        var other = main.NewTab("https://kudutest.example/second.html", true);
                        main.Select(tab);
                        await Task.Delay(300);
                        await main.SleepIdleTabs();
                        Expect(keep.Concat(new[] { other }).Any(t => t.IsSleeping), "a hidden tab went to sleep");
                        var sleeper = keep.Concat(new[] { other }).First(t => t.IsSleeping);
                        main.Select(sleeper);
                        Expect(!sleeper.IsSleeping, "woke up when shown");
                        if (sleeper.View?.CoreWebView2 != null)
                            Expect(await sleeper.View.CoreWebView2.ExecuteScriptAsync("1 + 1") == "2", "the woken page works");
                        BrowserTab.SleepAfter = TimeSpan.FromMinutes(10);

                        // One running copy: a second start hands its address over and a tab opens here.
                        var pipe = "kudubrowse-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                        using (var one = new SingleInstance(pipe))
                        {
                            one.Listen(a => main.Dispatcher.BeginInvoke(new Action(() => App.OpenFromOutside(a))));
                            await Task.Delay(300);
                            var before = MainWindow.Open.Sum(w => w.Tabs.Count);
                            Expect(SingleInstance.Send(pipe, new[] { "example.org" }), "the address handed over");
                            await Wait(() => MainWindow.Open.Sum(w => w.Tabs.Count) == before + 1, 10, "a new tab for it");
                            Expect(MainWindow.Open.SelectMany(w => w.Tabs).Any(t => t.Url == "https://example.org"), "opened at the address given");
                        }
                    }
                    finally
                    {
                        foreach (var w in MainWindow.Open.ToList())
                            foreach (var t in w.Tabs.Where(t => !keep.Contains(t)).ToList()) w.CloseTab(t);
                        main.Select(keep.Last());
                    }
                });
                await Step("Download manager: big files in pieces, pause and carry on, sorting, trying again, kept for next time", async () =>
                {
                    var keep = main.Tabs.ToList();
                    using (var server = new TestServer())
                    {
                        try
                        {
                            var big = TestServer.Made(26 * 1024 * 1024);
                            var bigItem = server.Add("big.bin", new TestServer.Item { Body = big, SlowMs = 20, Disposition = "attachment; filename=\"big.bin\"" });
                            var photo = TestServer.Made(200000, 4);
                            server.Add("photo.png", new TestServer.Item { Body = photo, Type = "image/png", Disposition = "attachment; filename=\"photo.png\"" });
                            var plain = TestServer.Made(3 * 1024 * 1024, 6);
                            server.Add("plain.zip", new TestServer.Item { Body = plain, Parts = false, Type = "application/zip", Disposition = "attachment; filename=\"plain.zip\"" });
                            server.Add("files.html", "<!doctype html><title>Download files</title><a id='big' href='/big.bin'>Big</a> <a id='photo' href='/photo.png'>Photo</a>");
                            var tab = main.NewTab(server.Url("files.html"), true);
                            await Wait(() => tab.Title == "Download files" && !tab.IsLoading && tab.View?.CoreWebView2 != null, 20, "the files page");
                            await tab.View.CoreWebView2.ExecuteScriptAsync("document.cookie = 'session=kudu; path=/'");

                            // A big file: the browser fetches it in pieces at once, with the site's cookies; paused and carried on.
                            await tab.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('big').click()");
                            await Wait(() => Downloads.Items.Any(i => i.FileName == "big.bin"), 20, "the big download to start");
                            var item = Downloads.Items.First(i => i.FileName == "big.bin");
                            Note("big file: " + Downloads.LastChoice);
                            Expect(item.Record.Own, "fetched by the browser itself, not " + Downloads.LastChoice);
                            // A note under the downloads button says it started, and opens the list when clicked.
                            Pump();
                            Expect(main.NoteShown && main.NoteText.Contains("big.bin"), "the \"download started\" note: " + main.NoteText);
                            Screenshots.All("Download started note");
                            await Wait(() => item.Received > 2 * 1024 * 1024 || item.Done, 30, "some of it to arrive");
                            Expect(!item.Done, "still arriving when paused");
                            item.Pause();
                            await Wait(() => item.Paused, 10, "the pause");
                            Expect(item.Record.InPieces, "in pieces: " + item.Record.Pieces?.Count);
                            Expect(File.Exists(item.Record.PartFile), "what arrived is kept");
                            var dw = DownloadsWindow.Show(main);
                            OffScreen(dw);
                            Pump();
                            Screenshots.One(dw, "Downloads, paused");
                            bigItem.SlowMs = 0;
                            item.CarryOn();
                            await Wait(() => item.Ready || item.Failed, 90, "the big download to finish (and the virus check)");
                            Expect(item.Done, "finished: " + item.Record.Error);
                            Expect(File.ReadAllBytes(item.Path).SequenceEqual(big), "the file is exactly the site's");
                            Expect(AttachmentServices.HasMark(item.Path), "marked as from the internet, like the engine's downloads");
                            Expect(server.CookiesSeen.Any(c => c.StartsWith("/big.bin") && c.Contains("session=kudu")), "the site's cookies were sent");
                            // The list shows it as finished: Open, no Pause.
                            dw.Close();
                            dw = DownloadsWindow.Show(main);
                            OffScreen(dw);
                            Pump();
                            var shown = dw.ButtonsFor(item);
                            Expect(shown.Contains("Open the file") && !shown.Any(b => b.StartsWith("Pause")), "the list shows it finished: " + string.Join(", ", shown));
                            dw.Close();

                            // Sorted by type.
                            Settings.SortDownloads = true;
                            // Opened by its address: a second download started by a page script (not a real click) is held back
                            // by the engine's guard against pages starting many downloads.
                            main.Go(server.Url("photo.png"));
                            await Wait(() => Downloads.Items.Any(i => i.FileName == "photo.png" && i.Ready), 20, "the picture");
                            var pic = Downloads.Items.First(i => i.FileName == "photo.png");
                            Expect(Path.GetDirectoryName(pic.Path) == Path.Combine(Downloads.Folder, "Pictures"), "in the Pictures folder: " + pic.Path);
                            Expect(!pic.Record.Own, "small files are left to the engine");
                            Settings.SortDownloads = false;

                            // Kept for next time, and a download that stopped when the browser closed can be tried again.
                            Downloads.SaveNow();
                            var kept = DownloadList.Load(Downloads.ListFile);
                            Expect(kept.Any(r => r.FileName == "big.bin" && r.State == DownloadState.Done), "the list is kept");
                            kept.Insert(0, new DownloadRecord { Url = server.Url("plain.zip"), File = Path.Combine(Downloads.Folder, "plain.zip"), State = DownloadState.Running });
                            DownloadList.Save(Downloads.ListFile, kept);
                            Downloads.Reload();
                            var stopped = Downloads.Items.First(i => i.FileName == "plain.zip");
                            Expect(stopped.Failed && !stopped.ThisSession, "comes back as not finished");
                            stopped.CarryOn();
                            await Wait(() => stopped.Ready || (stopped.Failed && stopped.Record.Own), 60, "trying again");
                            Expect(stopped.Done, "finished when tried again: " + stopped.Record.Error);
                            Expect(File.ReadAllBytes(stopped.Path).SequenceEqual(plain), "whole");
                            dw = DownloadsWindow.Show(main);
                            OffScreen(dw);
                            Pump();
                            Expect(dw.ItemCount >= 4, "all in the list: " + dw.ItemCount);
                            Screenshots.One(dw, "Downloads");
                            dw.Close();
                        }
                        finally
                        {
                            Settings.SortDownloads = false;
                            foreach (var t in main.Tabs.Where(t => !keep.Contains(t)).ToList()) main.CloseTab(t);
                            main.Select(keep.Last());
                        }
                    }
                });
                await Step("Muting a tab, and always muting a site", async () =>
                {
                    var keep = main.Tabs.ToList();
                    try
                    {
                        // A second of a quiet tone, as a WAV file, played over and over.
                        File.WriteAllBytes(Path.Combine(_temp, "tone.wav"), Tone());
                        Page("sound.html", "Sound", "<audio id='a' src='tone.wav' autoplay loop></audio>");
                        var tab = main.NewTab(select: true);
                        await tab.EnsureView();
                        tab.View.CoreWebView2.SetVirtualHostNameToFolderMapping("kudutest.example", _temp, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                        main.Go("https://kudutest.example/sound.html");
                        await Wait(() => tab.Title == "Sound" && !tab.IsLoading, 20, "the sound page");
                        try
                        {
                            await Wait(() => tab.PlayingSound, 10, "the page to play");
                            Note("the page plays sound; the speaker shows on its tab");
                        }
                        catch (Exception)
                        {
                            Note("this machine plays no sound (no sound device); muting is still checked");
                        }
                        tab.SetMuted(true);
                        Expect(tab.Muted && tab.View.CoreWebView2.IsMuted, "muted");
                        Screenshots.All("Muted tab");
                        Expect(tab.ToSaved().Muted, "kept for next time");
                        tab.SetMuted(false);
                        Expect(!tab.View.CoreWebView2.IsMuted, "unmuted");

                        // Always muting the site: its tabs are muted now, and new ones start muted.
                        MainWindow.AlwaysMute("kudutest.example", true);
                        Expect(tab.Muted, "the open tab muted");
                        var other = main.NewTab(select: true);
                        await other.EnsureView();
                        other.View.CoreWebView2.SetVirtualHostNameToFolderMapping("kudutest.example", _temp, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                        main.Go("https://kudutest.example/second.html");
                        await Wait(() => other.Title == "Second page" && !other.IsLoading, 20, "another page of the site");
                        Expect(other.Muted && other.View.CoreWebView2.IsMuted, "a new tab of the site starts muted");
                        MainWindow.AlwaysMute("kudutest.example", false);
                        Expect(!tab.Muted && !other.Muted, "off the list: unmuted again");
                    }
                    finally
                    {
                        Settings.MutedSites = new List<string>();
                        foreach (var t in main.Tabs.Where(t => !keep.Contains(t)).ToList()) main.CloseTab(t);
                        main.Select(keep.Last());
                    }
                });
                await Step("Tabs down the side", () =>
                {
                    try
                    {
                        MainWindow.PlaceTabs(true);
                        Pump();
                        Expect(main.TabsShownOnSide, "every tab is in the list down the side");
                        Screenshots.All("Tabs down the side");
                        main.NewTab(select: true);
                        Pump();
                        Expect(main.TabsShownOnSide, "a new tab joins the list");
                        main.CloseTab(main.Current);
                    }
                    finally
                    {
                        MainWindow.PlaceTabs(false);
                    }
                    Pump();
                    Expect(!main.TabsShownOnSide, "back along the top");
                    return Task.CompletedTask;
                });
                await Step("Find any tab", async () =>
                {
                    string Url(string name, string title) => new Uri(Page(name, title, "<p>A page for finding tabs.</p>")).AbsoluteUri;
                    var a = main.NewTab(Url("find-weather.html", "Weather in Kochi"), select: true);
                    var b = main.NewTab(Url("find-mail.html", "Inbox - Mail"), select: true);
                    var c = main.NewTab(Url("find-recipe.html", "Fish curry recipe"), select: true);
                    await Wait(() => a.Title == "Weather in Kochi" && b.Title == "Inbox - Mail" && c.Title == "Fish curry recipe", 30, "the pages' titles");
                    main.CloseTab(c);
                    var other = new MainWindow();
                    OffScreen(other);
                    other.Show();
                    var d = other.NewTab(Url("find-metro.html", "Kochi Metro timetable"), select: true);
                    await Wait(() => d.Title == "Kochi Metro timetable", 30, "the other window's page");
                    main.Select(b);
                    main.Activate();
                    Pump();

                    var finder = new TabFinder(main) { StayOpen = true };
                    finder.Show();
                    Pump();
                    Expect(finder.Results.Count >= 4, "every tab with no words typed, got " + finder.Results.Count);
                    finder.Query = "kochi";
                    Pump();
                    Expect(finder.Results.Count == 2 && finder.Results[0].Tab == d && finder.Results[1].Tab == a,
                        "the two Kochi tabs, the one whose title starts with it first: " + string.Join(", ", finder.Results.Select(r => r.Title)));
                    Screenshots.One(finder, "Find a tab");
                    finder.Query = "curry";
                    Pump();
                    Expect(finder.Results.Count == 1 && finder.Results[0].Closed != null, "a recently closed tab");
                    // Bookmarks and history are searched too, once something is typed.
                    var mark = BrowserLibrary.Bookmarks.Add("Backwater boat tours", "https://boats.kudutest.invalid/tours");
                    BrowserLibrary.History.Add("https://ferry.kudutest.invalid/timetable", "Backwater ferry timetable");
                    finder.Query = "backwater";
                    Pump();
                    Expect(finder.Results.Count == 2 && finder.Results.Any(r => r.Library == "Bookmarks") && finder.Results.Any(r => r.Library == "History"),
                        "a bookmark and a page from history: " + string.Join(", ", finder.Results.Select(r => r.Library + " " + r.Title)));
                    Screenshots.One(finder, "Find a tab: bookmarks and history");
                    finder.Query = "";
                    Pump();
                    Expect(finder.Results.All(r => r.Library == null), "not before anything is typed");
                    BrowserLibrary.Bookmarks.Remove(mark);
                    finder.Query = "nothing like this";
                    Pump();
                    Expect(finder.Results.Count == 0, "nothing found");
                    finder.Query = "metro";
                    Pump();
                    finder.OpenSelected();
                    Pump();
                    Expect(other.Current == d, "went to the tab in the other window");

                    finder = new TabFinder(main) { StayOpen = true };
                    finder.Show();
                    finder.Query = "curry";
                    Pump();
                    finder.OpenSelected();
                    await Wait(() => main.Tabs.Any(t => t.Title == "Fish curry recipe"), 30, "the closed tab opened again");
                    Expect(!MainWindow.RecentlyClosed.Items.Any(t => (t.Url ?? "").EndsWith("find-recipe.html")), "and taken off the closed list");

                    foreach (var t in main.Tabs.Where(t => (t.Url ?? "").Contains("find-")).ToList()) main.CloseTab(t);
                    other.Close();
                    Pump();
                });
                await Step("Dark pages", async () =>
                {
                    var savedMode = Settings.DarkPages;
                    var savedLight = Settings.LightSites;
                    var tab = main.NewTab(select: true);
                    try
                    {
                        MainWindow.SetDarkPages(DarkMode.Off);
                        Settings.LightSites = new List<string>();
                        Page("light.html", "Light page", "<p>Black words on a white page.</p>");
                        Page("darkalready.html", "Dark already", "<style>body { background: #111; color: #eee; }</style><p>This page is dark by itself.</p>");
                        Page("hasdark.html", "Has a dark look", "<style>@media (prefers-color-scheme: dark) { body { background: #000; color: #fff; } }</style><p>A site with a dark look of its own.</p>");
                        await tab.EnsureView();
                        var core = tab.View.CoreWebView2;
                        core.SetVirtualHostNameToFolderMapping("kudutest.example", _temp, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                        async Task Open(string name, string title)
                        {
                            main.Go("https://kudutest.example/" + name);
                            await Wait(() => tab.Title == title && !tab.IsLoading, 20, title);
                            await Task.Delay(200);
                        }
                        Task<string> Filter() => core.ExecuteScriptAsync("getComputedStyle(document.documentElement).filter");
                        async Task Darkened(bool on, string what) =>
                            await WaitAsync(async () => (await Filter()).Contains("invert") == on, 10, what);

                        await Open("light.html", "Light page");
                        await Darkened(false, "as the site shows it");
                        MainWindow.SetDarkPages(DarkMode.Always);
                        await Darkened(true, "always dark: the page shown now turns dark at once");
                        Screenshots.All("Dark pages");
                        tab.Reload();
                        await Wait(() => !tab.IsLoading, 20, "reloaded");
                        await Darkened(true, "and stays dark when it's opened again");

                        await Open("darkalready.html", "Dark already");
                        await Darkened(false, "a page that's dark already is left as it is");

                        await Open("light.html", "Light page");
                        await Darkened(true, "dark again");
                        MainWindow.DarkenSite("kudutest.example", false);
                        await Darkened(false, "a site on the \"don't darken\" list is left light");
                        tab.Reload();
                        await Wait(() => !tab.IsLoading, 20, "reloaded");
                        await Darkened(false, "and stays light");
                        MainWindow.DarkenSite("kudutest.example", true);
                        await Darkened(true, "darkened again");

                        MainWindow.SetDarkPages(DarkMode.WhenSiteHasIt);
                        await Darkened(false, "only sites with a dark look of their own");
                        await Open("hasdark.html", "Has a dark look");
                        Expect(await core.ExecuteScriptAsync("matchMedia('(prefers-color-scheme: dark)').matches") == "true", "the site is asked for its dark look");
                        Expect(await core.ExecuteScriptAsync("getComputedStyle(document.body).backgroundColor") == "\"rgb(0, 0, 0)\"", "and shows it");
                        Screenshots.All("A site's own dark look");
                        MainWindow.SetDarkPages(DarkMode.Off);
                        await Darkened(false, "off again");
                    }
                    finally
                    {
                        Settings.LightSites = savedLight;
                        MainWindow.SetDarkPages(savedMode);
                        main.CloseTab(tab);
                    }
                });
                await Step("Video in a floating window", async () =>
                {
                    var plain = main.NewTab(new Uri(Page("novideo.html", "No video", "<p>Just words.</p>")).AbsoluteUri, select: true);
                    await Wait(() => plain.Title == "No video" && !plain.IsLoading, 30, "a page without a video");
                    Expect(!await main.FloatVideo(plain), "a page with no video isn't floated");
                    Expect(!main.IsFloating(plain), "nothing floating");

                    // A moving picture drawn on a canvas, played in a video element.
                    var video = main.NewTab(new Uri(Page("video.html", "Video",
                        "<canvas id='c' width='320' height='180' style='display:none'></canvas>" +
                        "<video id='v' autoplay muted playsinline width='480' height='270'></video>" +
                        "<script>const c = document.getElementById('c'), x = c.getContext('2d'); let i = 0;" +
                        "setInterval(() => { x.fillStyle = 'hsl(' + (i++ % 360) + ',70%,50%)'; x.fillRect(0, 0, 320, 180); }, 40);" +
                        "const v = document.getElementById('v'); v.srcObject = c.captureStream(25); v.play();</script>")).AbsoluteUri, select: true);
                    await Wait(() => video.Title == "Video" && !video.IsLoading, 30, "the video page");
                    await WaitAsync(async () => await video.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('v').readyState > 0") == "true", 20, "the video to start");

                    Expect(await main.FloatVideo(video), "floated");
                    var window = main.FloatingWindowOf(video);
                    Expect(window != null && window.IsVisible && window.Topmost, "a small window that stays on top");
                    Expect(ReferenceEquals(window.Content, video.View), "the page is in the small window");
                    Pump();
                    var position = await video.View.CoreWebView2.ExecuteScriptAsync("getComputedStyle(document.querySelector('[data-kudu-float]')).position");
                    Expect(position == "\"fixed\"", "only the video is shown, filling the window: " + position);
                    Expect(await video.View.CoreWebView2.ExecuteScriptAsync("document.title") == "\"Video\"", "the page keeps working in the small window");
                    Expect(main.FloatingNoteShown, "the tab says the video is floating");
                    await Task.Delay(500);
                    Screenshots.One(window, "Video in a floating window");
                    Screenshots.All("Video floating");

                    main.Select(plain);
                    Pump();
                    Expect(!main.FloatingNoteShown && window.IsVisible, "another tab: the video keeps floating");
                    main.Select(video);
                    Pump();
                    Expect(main.FloatingNoteShown, "back on its tab: the note");

                    main.BringBack(video);
                    Pump();
                    Expect(!main.IsFloating(video) && !window.IsVisible, "brought back");
                    await Task.Delay(300);
                    Expect(await video.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('kudu-float-style') === null") == "true", "the page looks as before");
                    Expect(!main.FloatingNoteShown, "the note gone");

                    Expect(await main.FloatVideo(video), "floated again");
                    var again = main.FloatingWindowOf(video);
                    main.CloseTab(video);
                    Pump();
                    Expect(!again.IsVisible, "closing the tab closes its floating window");
                    main.CloseTab(plain);
                });
                await Step("Tab groups and two pages side by side", async () =>
                {
                    var keep = main.Tabs.ToList();
                    try
                    {
                        var a = keep[0];
                        var b = keep[1];
                        var c = main.NewTab(second, true);
                        await Wait(() => c.Title == "Second page", 20, "a third tab");
                        var g = main.AddToGroup(a, null, "Reading");
                        main.AddToGroup(c, g);
                        Expect(main.Tabs.ToList().IndexOf(c) == main.Tabs.ToList().IndexOf(a) + 1, "grouped tabs sit together");
                        Expect(a.Group == g && c.Group == g && b.Group == null, "in the group");
                        MainWindow.SaveAll();
                        var saved = Session.Load().Tabs;
                        Expect(saved.Count(t => t.Group == "Reading" && t.GroupColor == g.Color) == 2, "the group is kept for next time");
                        main.Select(c);
                        main.ToggleGroup(g);
                        Expect(g.Collapsed && main.Current == b, "folding the group moves to a tab outside it");
                        Expect(a.Header.Visibility == Visibility.Collapsed && c.Header.Visibility == Visibility.Collapsed, "its tabs are folded away");
                        Screenshots.All("Tab group folded");
                        main.ToggleGroup(g);
                        Expect(a.Header.Visibility == Visibility.Visible, "unfolded");

                        main.Select(a);
                        await Wait(() => a.View != null, 20, "the first tab's page");
                        main.ShowSideBySide(b);
                        await Wait(() => b.View != null, 20, "the second tab's page");
                        Pump();
                        Expect(main.IsSplit && main.SplitPartner == b, "two pages side by side");
                        Expect(a.View.Visibility == Visibility.Visible && b.View.Visibility == Visibility.Visible, "both shown");
                        Expect(System.Windows.Controls.Grid.GetColumn(a.View) != System.Windows.Controls.Grid.GetColumn(b.View), "next to each other");
                        Expect(a.View.ActualWidth > 100 && b.View.ActualWidth > 100, "each has room");
                        main.Select(b);
                        Expect(main.IsSplit && main.SplitPartner == a, "picking the other half keeps both");
                        Screenshots.All("Side by side");
                        main.Select(c);
                        Expect(!main.IsSplit, "picking another tab ends it");
                        main.Select(a);
                        Expect(b.View.Visibility == Visibility.Hidden, "one page again");
                    }
                    finally
                    {
                        main.EndSideBySide();
                        foreach (var t in main.Tabs.Where(t => !keep.Contains(t)).ToList()) main.CloseTab(t);
                        foreach (var t in keep) main.RemoveFromGroup(t);
                        main.Select(keep.Last());
                    }
                });
                await Step("Reading mode, whole-page screenshot and PDF", async () =>
                {
                    var keep = main.Tabs.ToList();
                    try
                    {
                        var text = string.Concat(Enumerable.Range(1, 12).Select(i =>
                            $"<p>Paragraph {i} of the test article. The backwaters of Kerala are a chain of lagoons and lakes lying parallel to the Arabian Sea coast, " +
                            "linked by canals, rivers and inlets. Houseboats drift slowly past paddy fields, coconut groves and small villages along the water.</p>"));
                        var article = Page("article.html", "A test article", "<nav><a href='#'>Home</a> <a href='#'>News</a></nav><article><h2>On the water</h2>" + text +
                            "</article><div style='height:2600px'></div><footer>The end of the page</footer>");
                        var tab = main.NewTab(select: true);
                        main.Go(article);
                        await Wait(() => tab.Title == "A test article" && !tab.IsLoading, 20, "the article");
                        Expect(await main.ToggleReadingMode() == "open", "reading mode opens on an article");
                        Expect(await tab.View.CoreWebView2.ExecuteScriptAsync("!!document.getElementById('kudubrowse-reader')") == "true", "shown over the page");
                        await Capture(main, "reading mode");
                        Expect(await main.ToggleReadingMode() == "closed", "and closes again");
                        Expect(await tab.View.CoreWebView2.ExecuteScriptAsync("!!document.getElementById('kudubrowse-reader')") == "false", "gone from the page");

                        var png = await main.SaveScreenshot(Path.Combine(_temp, "whole page.png"));
                        Expect(png != null && File.Exists(png), "screenshot saved");
                        var bytes = File.ReadAllBytes(png);
                        Expect(bytes.Length > 24 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G', "a PNG picture");
                        var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
                        Note("screenshot height " + height);
                        Expect(height > 2600, "the whole page, not just the part on screen (" + height + " pixels tall)");
                        Directory.CreateDirectory(Screenshots.Folder);
                        File.Copy(png, Path.Combine(Screenshots.Folder, "web whole page.png"), true);

                        var pdf = await main.SavePdf(Path.Combine(_temp, "page.pdf"));
                        Expect(pdf != null && File.Exists(pdf), "PDF saved");
                        Expect(Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 5) == "%PDF-", "a PDF file");
                    }
                    finally
                    {
                        foreach (var t in main.Tabs.Where(t => !keep.Contains(t)).ToList()) main.CloseTab(t);
                        main.Select(keep.Last());
                    }
                });
                await Step("Tab sets: tabs put away under a name, opened again, renamed and deleted", async () =>
                {
                    var w = new MainWindow();
                    OffScreen(w);
                    w.Show();
                    try
                    {
                        w.NewTab(first, true);
                        await Wait(() => w.Current.Title == "First page", 30, "the first page");
                        w.NewTab(second, true);
                        await Wait(() => w.Current.Title == "Second page", 30, "the second page");
                        var closedBefore = MainWindow.RecentlyClosed.Count;
                        Note("two pages open");
                        var set = w.SaveTabSet("Self-test set", true);
                        Note("set saved");
                        Expect(set != null && set.Tabs.Count == 2, "a set of the two tabs");
                        Expect(w.Tabs.Count == 1 && w.Current.IsBlank, "the tabs were put away, a new tab left: " + w.Tabs.Count);
                        Expect(MainWindow.RecentlyClosed.Count == closedBefore, "tabs put away don't go into closed tabs");
                        Expect(TabSets.Load(BrowserLibrary.TabSets.File).All.Any(x => x.Name == "Self-test set"), "the set is kept in its file");
                        var list = TabSetsWindow.Show(w);
                        Pump();
                        Expect(list.SetCount == 1, "the set is listed: " + list.SetCount);
                        Screenshots.One(list, "Tab sets");
                        list.Close();
                        w.OpenTabSet(set);
                        Pump();
                        Note("set opened again");
                        Expect(w.Tabs.Count == 2, "its two tabs are back, instead of the new tab: " + w.Tabs.Count);
                        Expect(w.Tabs[0].Title == "First page" && w.Tabs[1].Title == "Second page", "in order, with their names");
                        await Wait(() => w.Current.Title == "First page" && w.Current.View != null, 30, "the first tab to open");
                        BrowserLibrary.TabSets.Rename(set, "Renamed set");
                        Expect(TabSets.Load(BrowserLibrary.TabSets.File).All.Single().Name == "Renamed set", "renamed");
                        BrowserLibrary.TabSets.Remove(set);
                        Expect(TabSets.Load(BrowserLibrary.TabSets.File).All.Count == 0, "deleted");
                    }
                    finally { w.Close(); }
                });
                await Step("Read later: a page kept whole opens from this PC, without the internet", async () =>
                {
                    LaterPage page;
                    string story;
                    using (var server = new TestServer())
                    {
                        server.Add("dot.png", new TestServer.Item { Body = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="), Type = "image/png" });
                        server.Add("story.html", "<!doctype html><title>A long story</title><h1>Kept for later</h1><img id='pic' src='/dot.png' width='40' height='40'>");
                        story = server.Url("story.html");
                        var tab = main.NewTab(story, true);
                        await Wait(() => tab.Title == "A long story" && !tab.IsLoading, 30, "the story page");
                        Note("page open; keeping it");
                        page = await main.SaveForLater(tab);
                        Note("kept: " + (page?.Size ?? -1) + " bytes");
                        Expect(page != null, "the page was kept");
                        Expect(page.Size > 0 && File.ReadAllText(BrowserLibrary.ReadLater.FileOf(page)).Contains("Kept for later"), "its copy is on this PC");
                        main.CloseTab(tab);
                    }
                    // The site is gone now: the copy opens all the same.
                    var lib = LibraryWindow.ShowReadLater(main);
                    Pump();
                    Expect(lib.ShowingReadLater && lib.ItemCount == 1, "listed under Read later: " + lib.ItemCount);
                    Screenshots.One(lib, "Read later");
                    lib.Close();
                    Note("opening the copy");
                    var copy = main.NewTab(BrowserLibrary.ReadLater.AddressOf(page), true);
                    await Wait(() => copy.Title == "A long story" && !copy.IsLoading, 30, "the kept copy to open");
                    var width = await copy.View.CoreWebView2.ExecuteScriptAsync("document.getElementById('pic') ? document.getElementById('pic').naturalWidth : -1");
                    Expect(width == "1", "its picture came with it (natural width " + width + ")");
                    await Capture(main, "read later copy");
                    Expect(BrowserLibrary.ReadLater.FindByCopy(copy.Url) == page, "the tab shows the kept page");
                    main.CloseTab(copy);
                    var file = BrowserLibrary.ReadLater.FileOf(page);
                    BrowserLibrary.ReadLater.Remove(page);
                    Expect(!File.Exists(file) && BrowserLibrary.ReadLater.All.Count == 0, "removed with its copy");
                });
                await Step("Commands for scripts (kudubrowse --bookmarks, --history): read from the browser's own files", () =>
                {
                    var mark = BrowserLibrary.Bookmarks.Add("Self-test bookmark", "https://example.com/self-test");
                    BrowserLibrary.SaveAll();
                    (int Code, string Output) Script(params string[] args)
                    {
                        var output = new StringWriter();
                        ScriptOutput.Capture = output;
                        try { return (Commands.Run(args), output.ToString()); }
                        finally { ScriptOutput.Capture = null; }
                    }
                    Commands.DataFolder = BrowserLibrary.Folder;
                    try
                    {
                        var b = Script("--bookmarks", "--search", "self-test");
                        Note(b.Output.Trim());
                        Expect(b.Code == 0 && b.Output.Contains("https://example.com/self-test"), "the bookmark is listed: " + b.Output);
                        var h = Script("--history", "--search", "story.html");
                        Note(h.Output.Trim());
                        Expect(h.Code == 0 && h.Output.Contains("story.html"), "the page visited is in the history: " + h.Output);
                        var html = Path.Combine(_temp, "bookmarks.html");
                        Expect(Script("--bookmarks", "--html", html).Code == 0 && File.ReadAllText(html).Contains("Self-test bookmark"), "saved as a bookmarks file");
                    }
                    finally
                    {
                        Commands.DataFolder = Session.DataFolder;
                        BrowserLibrary.Bookmarks.Remove(mark);
                    }
                    return Task.CompletedTask;
                });
                await Step("Secure connections: a site without https is warned about; going back, or opening it anyway", async () =>
                {
                    // Tabs left open by a failure here are closed, so the steps after it aren't thrown.
                    var had = main.Tabs.ToList();
                    try
                    {
                        using (var server = new TestServer())
                        {
                            server.Add("plain.html", "<!doctype html><title>Plain page</title><p>Only http here.</p>");
                            var port = new Uri(server.Url("plain.html")).Port;
                            var plain = "http://insecure.example:" + port + "/plain.html";
                            var tab = main.NewTab(first, true);
                            await Wait(() => tab.Title == "First page", 30, "a page to go back to");
                            tab.Navigate(plain);
                            await Wait(() => tab.InsecureUrl != null, 30, "the warning (the site has no https)");
                            Note("warning shown");
                            Pump();
                            Expect(tab.Warning.Visibility == Visibility.Visible && tab.View.Visibility != Visibility.Visible, "the warning is shown instead of the page");
                            Expect(main.AddressText.Contains("insecure.example"), "the address bar shows the http address: " + main.AddressText);
                            // The warning is part of the window (the page under it is hidden, so the engine can't take its picture).
                            Screenshots.One(main, "Not a secure connection");
                            tab.LeaveInsecure();
                            await Wait(() => tab.Title == "First page", 30, "back to the page before");
                            Note("went back");
                            Expect(tab.InsecureUrl == null && tab.Warning.Visibility != Visibility.Visible, "the warning has gone");
                            tab.Navigate(plain);
                            await Wait(() => tab.InsecureUrl != null, 30, "the warning again");
                            tab.OpenInsecureAnyway(false);
                            await Wait(() => tab.Title == "Plain page", 30, "the page opened anyway");
                            Note("opened anyway");
                            Expect(tab.Url.StartsWith("http://insecure.example"), "opened over http: " + tab.Url);
                            Expect(Settings.InsecureSites.Count == 0, "not kept for good unless asked");
                            main.CloseTab(tab);
                            var again = main.NewTab(plain, true);
                            await Wait(() => again.Title == "Plain page", 30, "no warning again until the browser closes");
                            main.CloseTab(again);
                            BrowserTab.WarnAgainFor("insecure.example");
                            var local = main.NewTab(server.Url("plain.html"), true);
                            await Wait(() => local.Title == "Plain page", 30, "a page on this PC opens without a warning");
                            Expect(local.InsecureUrl == null && local.Url.StartsWith("http://127.0.0.1"), "left as it is: " + local.Url);
                            main.CloseTab(local);
                        }
                    }
                    finally
                    {
                        foreach (var t in main.Tabs.Where(t => !had.Contains(t)).ToList()) main.CloseTab(t);
                    }
                });
                await Step("Clear when closing: a listed site's cookies and history are forgotten, other sites kept", async () =>
                {
                    // Tabs left open by a failure here are closed, so the steps after it aren't thrown.
                    var had = main.Tabs.ToList();
                    try
                    {
                        using (var server = new TestServer())
                        {
                            server.Add("cookie.html", "<!doctype html><title>Cookie page</title><script>document.cookie='visit=1; max-age=3600; path=/'</script>");
                            var kept = server.Url("cookie.html");
                            var forgotten = kept.Replace("127.0.0.1", "localhost");
                            var a = main.NewTab(kept, true);
                            await Wait(() => a.Title == "Cookie page" && !a.IsLoading, 30, "the page that stays");
                            var b = main.NewTab(forgotten, true);
                            await Wait(() => b.Title == "Cookie page" && !b.IsLoading, 30, "the page to forget");
                            var cookies = a.View.CoreWebView2.CookieManager;
                            // Only this page's own cookie counts (earlier steps leave other cookies on 127.0.0.1).
                            async Task<int> Visits(string url) => (await cookies.GetCookiesAsync(url)).Count(c => c.Name == "visit");
                            int keptCount = 0, forgottenCount = 0;
                            try
                            {
                                await WaitAsync(async () =>
                                {
                                    keptCount = await Visits(kept);
                                    forgottenCount = await Visits(forgotten);
                                    return keptCount == 1 && forgottenCount == 1;
                                }, 10, "both cookies");
                            }
                            catch (Exception) { /* said below */ }
                            Expect(keptCount == 1 && forgottenCount == 1, $"both sites set a cookie (127.0.0.1: {keptCount}, localhost: {forgottenCount})");
                            Expect(BrowserLibrary.History.All.Any(v => v.Url == forgotten), "the page is in the history");
                            (Settings.ForgetWhenClosing, Settings.ForgetCookies, Settings.ForgetHistory) = (ForgetMode.Sites, true, true);
                            Settings.ForgetSites = new List<string>();
                            Forgetting.SetSite("localhost", true);
                            Expect(Forgetting.IsOn, "forgetting is on");
                            Note("forgetting");
                            Expect(await Forgetting.Run(main.Tabs.Select(t => t.Url).ToArray()), "it finished");
                            Expect(!Settings.ForgetPending, "nothing left for the next start");
                            Note("forgotten");
                            Expect(await Visits(forgotten) == 0, "the listed site's cookie is gone");
                            Expect(await Visits(kept) == 1, "the other site's cookie stays");
                            Expect(!BrowserLibrary.History.All.Any(v => v.Url == forgotten), "the listed site's page left the history");
                            Expect(BrowserLibrary.History.All.Any(v => v.Url == kept), "the other site's page stays in the history");
                            Settings.ForgetWhenClosing = ForgetMode.Off;
                            main.CloseTab(a);
                            main.CloseTab(b);
                        }
                    }
                    finally
                    {
                        Settings.ForgetWhenClosing = ForgetMode.Off;
                        foreach (var t in main.Tabs.Where(t => !had.Contains(t)).ToList()) main.CloseTab(t);
                    }
                });
                await Step("Site permissions: what a site may use, room by room; an answer changed, forgotten, and all of a site forgotten", async () =>
                {
                    using (var server = new TestServer())
                    {
                        var origin = new Uri(server.Url("page.html")).GetLeftPart(UriPartial.Authority);
                        var site = SitePermissions.Site(origin);
                        var personal = (await BrowserRooms.Hidden(Rooms.DefaultId))?.Profile;
                        var work = (await BrowserRooms.Hidden("room-1"))?.Profile;
                        Expect(personal != null && work != null, "the rooms' own pages");
                        async Task<string> Kept(Microsoft.Web.WebView2.Core.CoreWebView2Profile profile) => string.Join(", ",
                            (await profile.GetNonDefaultPermissionSettingsAsync())
                            .Where(x => SitePermissions.Normal(x.PermissionOrigin) == SitePermissions.Normal(origin))
                            .Select(x => x.PermissionKind + " " + x.PermissionState).OrderBy(x => x));
                        async Task ForgetAll()
                        {
                            foreach (var profile in new[] { personal, work })
                                foreach (var kind in new[] { Microsoft.Web.WebView2.Core.CoreWebView2PermissionKind.Camera, Microsoft.Web.WebView2.Core.CoreWebView2PermissionKind.Geolocation, Microsoft.Web.WebView2.Core.CoreWebView2PermissionKind.Notifications })
                                    await profile.SetPermissionStateAsync(kind, origin, Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Default);
                        }
                        SitePermissionsWindow w = null;
                        try
                        {
                            await personal.SetPermissionStateAsync(Microsoft.Web.WebView2.Core.CoreWebView2PermissionKind.Camera, origin, Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Allow);
                            await personal.SetPermissionStateAsync(Microsoft.Web.WebView2.Core.CoreWebView2PermissionKind.Geolocation, origin, Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Deny);
                            await work.SetPermissionStateAsync(Microsoft.Web.WebView2.Core.CoreWebView2PermissionKind.Notifications, origin, Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Allow);
                            Note("answers given: " + await Kept(personal) + " | " + await Kept(work));

                            w = SitePermissionsWindow.Show(main, Rooms.DefaultId, "127.0.0.1");
                            await w.Filling;
                            Pump();
                            SitePermissionGroup Shown() => w.Groups.FirstOrDefault(g => g.Site == site);
                            var group = Shown();
                            Expect(group != null, "the site is listed in Personal: " + string.Join(", ", w.Groups.Select(g => g.Site)));
                            Expect(string.Join(", ", group.Permissions.Select(x => x.Kind + (x.Allowed ? " allowed" : " blocked"))) == "Camera allowed, Geolocation blocked",
                                "its camera allowed and its location blocked: " + SitePermissions.Summary(group));
                            Expect(group.NotSecure, "marked as not a secure connection");
                            Screenshots.One(w, "Site permissions");

                            await w.ShowRoom("room-1");
                            group = Shown();
                            Expect(group != null && group.Permissions.Count == 1 && group.Permissions[0].Kind == "Notifications" && group.Permissions[0].Allowed,
                                "the Work room keeps its own answers: " + (group == null ? "none" : SitePermissions.Summary(group)));
                            await w.ShowRoom(Rooms.DefaultId);

                            await w.SetAllowed(Shown().Permissions.First(x => x.Kind == "Camera"), false);
                            Expect(await Kept(personal) == "Camera Deny, Geolocation Deny", "the camera is blocked now: " + await Kept(personal));
                            Expect(!Shown().Permissions.First(x => x.Kind == "Camera").Allowed, "and listed so");
                            await w.Forget(Shown().Permissions.First(x => x.Kind == "Geolocation"));
                            Expect(await Kept(personal) == "Camera Deny", "the location answer is forgotten: " + await Kept(personal));
                            await w.ForgetSite(Shown());
                            Expect(await Kept(personal) == string.Empty && Shown() == null, "every answer for the site is forgotten: " + await Kept(personal));
                            Expect(await Kept(work) == "Notifications Allow", "the other room's answer stays");
                            await w.ShowEverySite();
                            Expect(w.Groups.All(g => g.Site != site), "with every site shown, it's not there either");
                        }
                        finally
                        {
                            w?.Close();
                            await ForgetAll();
                        }
                    }
                });
                await Step("Open on your phone: the page's address as a QR code made on this PC, saved as a picture, in Tamil", async () =>
                {
                    using (var server = new TestServer())
                    {
                        server.Add("phone.html", "<!doctype html><title>For the phone</title><p>Hello</p>");
                        var tab = main.NewTab(server.Url("phone.html"), true);
                        await Wait(() => tab.Title == "For the phone" && !tab.IsLoading, 30, "the page");
                        var w = PhoneCodeWindow.Show(main, tab);
                        Pump();
                        Expect(w != null && w.Code != null, "a code for the page");
                        Expect(w.Address == QrCode.AddressFor(tab.Url), "the page's own address in it");
                        Expect(w.ShowsHomeNote, "an address on this PC: the note about the same Wi-Fi");
                        // The picture shown and the one saved have every square of the code, with the light edge.
                        bool Same(BitmapSource picture, int scale)
                        {
                            var side = picture.PixelWidth;
                            var pixels = new byte[side * side];
                            new FormatConvertedBitmap(picture, PixelFormats.Gray8, null, 0).CopyPixels(pixels, side, 0);
                            if (side != (w.Code.Size + 8) * scale) return false;
                            for (var y = -4; y < w.Code.Size + 4; y++)
                                for (var x = -4; x < w.Code.Size + 4; x++)
                                {
                                    var dark = x >= 0 && y >= 0 && x < w.Code.Size && y < w.Code.Size && w.Code[x, y];
                                    var at = ((y + 4) * scale + scale / 2) * side + (x + 4) * scale + scale / 2;
                                    if ((pixels[at] < 128) != dark) return false;
                                }
                            return true;
                        }
                        Expect(Same(w.Picture, 1), "the picture shown is the code");
                        var png = Path.Combine(_temp, "phone.png");
                        PhoneCodeWindow.SavePng(w.Code, png);
                        using (var file = File.OpenRead(png))
                            Expect(Same(BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], 10), "the saved picture is the code, 10 pixels a square");
                        Screenshots.One(w, "Open on your phone");
                        w.Close();
                        main.CloseTab(tab);
                    }
                    var far = new PhoneCodeWindow(main, "Example", "https://example.com/" + new string('a', 2400));
                    Expect(far.Code == null && far.Picture == null, "an address too long for a QR code");
                    var online = new PhoneCodeWindow(main, "Example", "https://example.com/news");
                    Expect(online.Code != null && !online.ShowsHomeNote, "a site on the internet: no note");
                    LangUi.Use("ta");
                    try
                    {
                        var ta = new PhoneCodeWindow(main, "Example", "https://example.com/news");
                        OffScreen(ta);
                        ta.Show();
                        Pump();
                        var texts = LangTexts(ta);
                        Expect(!texts.Contains("Open this page on your phone") && !texts.Contains("Copy the address"), "in Tamil: " + string.Join(" | ", texts.Take(8)));
                        Expect(texts.Contains("Example") && texts.Contains("https://example.com/news"), "the page's name and address as they are");
                        Screenshots.One(ta, "Open on your phone in ta");
                        ta.Close();
                    }
                    finally
                    {
                        LangUi.Use("en");
                    }
                });
                await Step("Sites as apps: made from a page, its own window, taskbar button and shortcuts; new tabs go to the browser; removed", async () =>
                {
                    SiteAppsUi.StartMenuFolder = Path.Combine(_temp, "start-menu", SiteApps.StartMenuFolderName);
                    SiteAppsUi.DesktopFolder = Path.Combine(_temp, "desktop");
                    // The site's own icon: a red square.
                    byte[] RedPng()
                    {
                        var pixels = Enumerable.Repeat(new byte[] { 0, 0, 255, 255 }, 32 * 32).SelectMany(b => b).ToArray();
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null, pixels, 32 * 4)));
                        using (var ms = new MemoryStream())
                        {
                            encoder.Save(ms);
                            return ms.ToArray();
                        }
                    }
                    using (var server = new TestServer())
                    {
                        server.Add("icon.png", new TestServer.Item { Body = RedPng(), Type = "image/png" });
                        server.Add("chat.html", "<!doctype html><title>(2) Chats - Chatter</title><link rel='icon' href='/icon.png'><p>Chat</p>");
                        var tab = main.NewTab(server.Url("chat.html"), true);
                        await Wait(() => tab.Title.Contains("Chatter") && !tab.IsLoading && !string.IsNullOrEmpty(tab.View?.CoreWebView2?.FaviconUri), 30, "the page and its icon");
                        var ask = SiteAppMakeWindow.Ask(main, tab);
                        Pump();
                        Expect(ask.NameBox.Text == "Chatter", "the name suggested from the title: " + ask.NameBox.Text);
                        Screenshots.One(ask, "Make this site an app");
                        ask.Desktop.IsChecked = true;
                        var app = await ask.MakeIt(open: false);
                        Expect(app != null && SiteAppsUi.All.Find(app.Id) == app, "made and listed");
                        Note("shortcuts: " + string.Join(" | ", app.Shortcuts));
                        Expect(app.Shortcuts.Count == 2 && app.Shortcuts.All(File.Exists) && app.Shortcuts[1].StartsWith(SiteAppsUi.DesktopFolder), "a shortcut in the Start menu and one on the desktop");
                        var (args, taskbarId) = SiteAppShell.ReadShortcut(app.Shortcuts[0]);
                        Expect(args == "--app " + app.Id && taskbarId == app.TaskbarId, "the shortcut starts the app, under its own taskbar id: " + args + " | " + taskbarId);
                        var ico = File.ReadAllBytes(SiteAppsUi.IconPath(app));
                        var sizes = IconFile.Sizes(ico);
                        Expect(sizes != null && sizes.Contains(32) && sizes.Contains(256), "its picture in the sizes Windows uses: " + (sizes == null ? "none" : string.Join(",", sizes)));
                        var frame = BitmapDecoder.Create(new MemoryStream(ico), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.First(f => f.PixelWidth == 32);
                        var centre = new byte[4];
                        new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(16, 16, 1, 1), centre, 4, 0);
                        Expect(centre[2] > 200 && centre[1] < 60 && centre[0] < 60, $"the site's own icon (red) in the picture: {centre[2]},{centre[1]},{centre[0]}");
                        main.CloseTab(tab);

                        var w = MainWindow.OpenApp(app);
                        await Wait(() => w.Current != null && w.Current.Title.Contains("Chatter") && !w.Current.IsLoading, 30, "the app's page");
                        Pump();
                        Expect(w.IsApp && w.Tabs.Count == 1, "one page, no tabs");
                        var windowId = SiteAppShell.WindowTaskbarId(new System.Windows.Interop.WindowInteropHelper(w).Handle);
                        Expect(windowId == app.TaskbarId, "its own taskbar button: " + windowId);
                        Expect(w.Title.Contains("Chatter"), "the page's title: " + w.Title);
                        Expect(MainWindow.OpenApp(app) == w, "opening it again brings its window forward");
                        var opened = w.NewTab(server.Url("chat.html?another"), true);
                        Expect(w.Tabs.Count == 1 && main.Tabs.Contains(opened), "a new tab from the app opens in the browser window");
                        main.CloseTab(opened);
                        await Capture(w, "site app");
                        w.Close();
                        Pump();
                        MainWindow.SaveAll();
                        Expect(!File.ReadAllText(Session.DefaultFile).Contains("chat.html"), "the app's page isn't kept with the browser's tabs");
                        Expect(app.Place != null, "where its window was, for next time");

                        var list = SiteAppsWindow.Show(main);
                        Pump();
                        Expect(list.Count == 1, "listed");
                        Screenshots.One(list, "Site apps");
                        list.Close();
                        LangUi.Use("ta");
                        try
                        {
                            var ta = new SiteAppsWindow(main);
                            OffScreen(ta);
                            ta.Show();
                            Pump();
                            var texts = LangTexts(ta);
                            Expect(!texts.Contains("Site apps") && !texts.Contains("Remove") && texts.Contains("Chatter"), "in Tamil, the app's name as it is: " + string.Join(" | ", texts.Take(8)));
                            Screenshots.One(ta, "Site apps in ta");
                            ta.Close();
                        }
                        finally
                        {
                            LangUi.Use("en");
                        }

                        // Uninstalling takes the shortcuts away (only those that still start an app) and keeps the list.
                        var someoneElses = Path.Combine(SiteAppsUi.StartMenuFolder, "Someone else's.lnk");
                        File.WriteAllText(someoneElses, "not one of ours");
                        app.Shortcuts.Add(someoneElses);
                        var shortcuts = app.Shortcuts.ToList();
                        SiteAppsUi.RemoveShortcuts();
                        Expect(!File.Exists(shortcuts[0]) && !File.Exists(shortcuts[1]) && File.Exists(someoneElses), "the app's shortcuts gone, another file left alone");
                        Expect(SiteAppsUi.All.Find(app.Id) != null, "the list kept");
                        File.Delete(someoneElses);
                        SiteAppsUi.Remove(app);
                        Expect(SiteAppsUi.All.All.Count == 0 && !File.Exists(SiteAppsUi.IconPath(app)) && !Directory.Exists(SiteAppsUi.StartMenuFolder), "removed with its picture, and the empty Start menu folder");
                    }
                });
                await Step("Same bookmarks and passwords on other PCs: set up through a folder, another PC's changes come in, this PC's go out, a copy locked with another password left alone", async () =>
                {
                    var shared = Path.Combine(_temp, "shared folder");
                    Directory.CreateDirectory(shared);
                    var copy = Path.Combine(shared, SyncFile.FileName);
                    var savedSync = (Settings.SyncFolder, Settings.SyncLast);
                    try
                    {
                        BrowserLibrary.Bookmarks.Add("Sync check", "https://sync.example.com/");
                        PasswordStore.Vault.Save("https://sync.example.com/login", "sam", "sync-pass-1");
                        var w = new SyncWindow(main);
                        OffScreen(w);
                        w.Show();
                        w.UseFolder(shared);
                        Pump();
                        Expect(!w.Joining && w.Again.IsVisible, "no copy yet: the password is asked twice");
                        w.Password.Password = "short";
                        Expect(await w.StartSyncing(true) != null && w.Error.IsVisible, "too short a sync password refused");
                        w.Password.Password = "orange kite river 42";
                        w.Again.Password = "orange kite river 43";
                        Expect(await w.StartSyncing(true) != null, "two different passwords refused");
                        w.Again.Password = "orange kite river 42";
                        Pump();
                        Screenshots.One(w, "Sync with your other PCs");
                        Expect(await w.StartSyncing(true) == null, "started: " + w.Error.Text);
                        w.Close();
                        Expect(Syncing.IsOn && File.Exists(copy) && Syncing.LastSynced != null, "on, with the copy in the folder");

                        // Another PC opens the copy with the same sync password.
                        var bytes = File.ReadAllBytes(copy);
                        Expect(Encoding.UTF8.GetString(bytes).IndexOf("sync-pass-1", StringComparison.Ordinal) < 0, "the password isn't readable in the copy");
                        var header = SyncFile.Header(bytes).Value;
                        Expect(header.Rounds == SyncKey.DefaultRounds, "made with the full rounds");
                        var key = SyncKey.Make("orange kite river 42", header.Salt, header.Rounds);
                        var theirs = SyncFile.Open(bytes, key, out _);
                        Expect(theirs != null && theirs.Logins.Any(l => l.Password == "sync-pass-1") && theirs.Bar.AllLinks().Any(b => b.Url == "https://sync.example.com/"), "the other PC sees this one's bookmark and login");

                        // ...adds a bookmark and removes the login; this PC gets both.
                        theirs.Bar.Children.Add(Core.Library.Bookmark.Link("From the laptop", "https://laptop.example.com/"));
                        theirs.Logins.RemoveAll(l => l.Origin == "https://sync.example.com");
                        SyncFile.Write(shared, SyncFile.Seal(theirs, key));
                        var outcome = await Syncing.Sync();
                        Expect(outcome.Problem == SyncProblem.None && outcome.ChangesHere, "synced");
                        Expect(BrowserLibrary.Bookmarks.Contains("https://laptop.example.com/"), "the other PC's bookmark is here");
                        Expect(PasswordStore.Vault.Find("https://sync.example.com", "sam") == null, "the login removed there is gone here");

                        // A bookmark added here goes to the copy.
                        BrowserLibrary.Bookmarks.Add("From here", "https://here.example.com/");
                        Expect(Syncing.Pending, "waiting to sync");
                        await Syncing.Sync();
                        Expect(!Syncing.Pending && SyncFile.Open(File.ReadAllBytes(copy), key, out _).Bar.AllLinks().Any(b => b.Url == "https://here.example.com/"), "this PC's bookmark is in the copy");

                        var settings = new SettingsWindow(main);
                        OffScreen(settings);
                        settings.Show();
                        Pump();
                        Expect(LangTexts(settings).Any(t => t.Contains(shared)), "Settings says where it syncs");
                        settings.Close();

                        LangUi.Use("ta");
                        try
                        {
                            var ta = new SyncWindow(main);
                            OffScreen(ta);
                            ta.Show();
                            Pump();
                            var texts = LangTexts(ta);
                            Expect(!texts.Contains("Sync password") && !texts.Contains("Start syncing") && texts.Contains(shared), "in Tamil, the folder as it is: " + string.Join(" | ", texts.Take(8)));
                            Expect(ta.Joining && !ta.Again.IsVisible, "a copy is there: the password once");
                            Screenshots.One(ta, "Sync with your other PCs in ta");
                            ta.Close();
                        }
                        finally
                        {
                            LangUi.Use("en");
                        }

                        // A copy locked with another password is never written over.
                        SyncFile.Write(shared, SyncFile.Seal(new SyncData(), SyncKey.Make("a different sync password", rounds: SyncKey.LeastRounds)));
                        var before = File.ReadAllBytes(copy);
                        outcome = await Syncing.Sync();
                        Expect(outcome.Problem == SyncProblem.OtherPassword && File.ReadAllBytes(copy).SequenceEqual(before), "left as it was");
                        Expect(BrowserLibrary.Bookmarks.Contains("https://here.example.com/"), "and nothing removed here");

                        Syncing.TurnOff();
                        Expect(!Syncing.IsOn && File.Exists(copy) && BrowserLibrary.Bookmarks.Contains("https://laptop.example.com/"), "turned off: the bookmarks stay, and the copy for the other PCs");
                    }
                    finally
                    {
                        if (Syncing.IsOn) Syncing.TurnOff();
                        (Settings.SyncFolder, Settings.SyncLast) = savedSync;
                    }
                });
                await Step("Chrome extensions: one from a folder runs on pages, its pop-up opens in a tab, turned off and on; a signed store package; removed", async () =>
                {
                    var source = Path.Combine(_temp, "an extension");
                    Directory.CreateDirectory(source);
                    File.WriteAllText(Path.Combine(source, "manifest.json"),
                        "{\"manifest_version\": 3, \"name\": \"KUDU test extension\", \"version\": \"1.2\", \"description\": \"Marks pages.\"," +
                        " \"content_scripts\": [{\"matches\": [\"http://127.0.0.1/*\"], \"js\": [\"mark.js\"]}], \"action\": {\"default_popup\": \"popup.html\"}}");
                    File.WriteAllText(Path.Combine(source, "mark.js"), "document.documentElement.dataset.kuduExtension = 'on';");
                    File.WriteAllText(Path.Combine(source, "popup.html"), "<!doctype html><title>Extension popup</title><p>Hello from the extension</p>");
                    using (var server = new TestServer())
                    {
                        server.Add("page.html", "<!doctype html><title>Extension page</title><p>A page</p>");
                        async Task<string> Mark(BrowserTab t) => await t.View.CoreWebView2.ExecuteScriptAsync("document.documentElement.dataset.kuduExtension || ''");

                        var manifest = Core.ExtensionManifest.Read(source, out _);
                        var ask = new ExtensionAskWindow(main, manifest, false);
                        OffScreen(ask);
                        ask.Show();
                        Pump();
                        Expect(LangTexts(ask).Any(t => t.Contains("127.0.0.1")), "the ask says which sites it can change");
                        Screenshots.One(ask, "Add an extension");
                        ask.Close();

                        Expect(await ExtensionsUi.AddFolder(main, source, ask: false) == null, "added from a folder");
                        var ext = ExtensionsUi.All.All.Single();
                        Note("engine " + Web.RuntimeVersion + ", rooms: " + string.Join(", ", BrowserRooms.All.All.Select(r => r.Id)));
                        Expect(ext.EngineId != null && ExtensionsUi.ProblemWith(ext) == null, "running in the engine: " + ExtensionsUi.ProblemWith(ext));
                        Note("engine id: " + ext.EngineId);
                        var tab = main.NewTab(server.Url("page.html"), true);
                        await Wait(() => tab.Title == "Extension page" && !tab.IsLoading, 30, "the page");
                        await WaitAsync(async () => await Mark(tab) == "\"on\"", 15, "the extension's mark on the page");

                        var popup = main.NewTab(ExtensionsUi.PageUrl(ext, manifest.Popup), true);
                        await Wait(() => popup.Title == "Extension popup", 20, "the extension's pop-up in a tab (" + popup.Title + ")");
                        main.CloseTab(popup);

                        var list = ExtensionsWindow.Show(main);
                        Pump();
                        Expect(list.Count == 1 && list.Switches[ext.Key].IsChecked == true, "listed, on");
                        Screenshots.One(list, "Extensions");
                        await ExtensionsUi.SetOn(ext, false);
                        tab.Reload();
                        await Wait(() => !tab.IsLoading, 20, "the page again");
                        await Task.Delay(1500);
                        Expect(await Mark(tab) == "\"\"", "turned off: no mark");
                        await ExtensionsUi.SetOn(ext, true);
                        tab.Reload();
                        await WaitAsync(async () => await Mark(tab) == "\"on\"", 15, "the mark again, turned on");
                        list.Close();

                        LangUi.Use("ta");
                        try
                        {
                            var ta = new ExtensionsWindow(main);
                            OffScreen(ta);
                            ta.Show();
                            Pump();
                            var texts = LangTexts(ta);
                            Expect(!texts.Contains("Extensions") && !texts.Contains("Remove") && texts.Contains("KUDU test extension"), "in Tamil, the extension's name as it is: " + string.Join(" | ", texts.Take(8)));
                            Screenshots.One(ta, "Extensions in ta");
                            ta.Close();
                        }
                        finally
                        {
                            LangUi.Use("en");
                        }

                        // A store package, signed as the Chrome Web Store's are: checked, unpacked and run.
                        using (var developer = new System.Security.Cryptography.RSACryptoServiceProvider(2048))
                        {
                            var crx = TestCrx(developer, "{\"manifest_version\": 3, \"name\": \"Store test extension\", \"version\": \"3.0\"," +
                                " \"content_scripts\": [{\"matches\": [\"http://127.0.0.1/*\"], \"js\": [\"s.js\"]}]}",
                                "document.documentElement.dataset.kuduStore = 'yes';", out var storeId);
                            Expect(await ExtensionsUi.AddFromStore(main, "https://chromewebstore.google.com/detail/test/" + storeId, false, url =>
                            {
                                Expect(url.StartsWith("https://clients2.google.com/") && url.Contains(storeId), "asked from Google's update service");
                                return Task.FromResult(crx);
                            }) == null, "added from the store");
                            var fromStore = ExtensionsUi.All.Find(storeId);
                            Note("store extension's engine id: " + fromStore.EngineId + (fromStore.EngineId == storeId ? " (the store's id)" : " (not the store's id)"));
                            var t2 = main.NewTab(server.Url("page.html"), true);
                            await Wait(() => t2.Title == "Extension page" && !t2.IsLoading, 30, "the page again");
                            await WaitAsync(async () => await t2.View.CoreWebView2.ExecuteScriptAsync("document.documentElement.dataset.kuduStore || ''") == "\"yes\"", 30, "the store extension's mark");
                            var changed = (byte[])crx.Clone();
                            changed[changed.Length - 30] ^= 1;
                            var refused = await ExtensionsUi.AddFromStore(main, storeId, false, url => Task.FromResult(changed));
                            Expect(refused != null && refused.Contains("signature") && ExtensionsUi.All.Find(storeId).Version == "3.0", "a changed package refused: " + refused);
                            main.CloseTab(t2);
                            var storeEngineId = fromStore.EngineId;
                            await ExtensionsUi.Remove(fromStore);
                            var stillThere = await (await BrowserRooms.Hidden(Rooms.DefaultId)).Profile.GetBrowserExtensionsAsync();
                            Expect(!stillThere.Any(x => x.Id == storeEngineId), "the store extension removed from the engine");
                        }

                        var folder = ext.Folder;
                        var engineId = ext.EngineId;
                        await ExtensionsUi.Remove(ext);
                        // The engine's own extensions stay; ours are gone.
                        var left = await (await BrowserRooms.Hidden(Rooms.DefaultId)).Profile.GetBrowserExtensionsAsync();
                        Note("left in the engine: " + string.Join(", ", left.Select(x => x.Name)));
                        Expect(ExtensionsUi.All.All.Count == 0 && !left.Any(x => x.Id == engineId) && !Directory.Exists(folder), "removed from the list, the engine and the disk");
                        main.CloseTab(tab);
                    }
                });
                await Step("About KUDUBROWSE: who made it, updates, and everything it can do in one window", () =>
                {
                    var f = new AboutWindow(main);
                    Expect(f.TryButtons >= 15, "\"Try it\" buttons, found " + f.TryButtons);
                    ShowAndClose(f);
                    // The note the first start after an update shows.
                    main.ShowUpdatedNote("9.9.9");
                    Pump();
                    Expect(main.NoteShown && main.NoteText.Contains("updated to 9.9.9"), "the \"updated\" note: " + main.NoteText);
                    Screenshots.All("Updated note");
                    return Task.CompletedTask;
                });
                await Step("Can be chosen as the default browser", () =>
                {
                    ShellIntegration.Register();
                    Expect(ShellIntegration.IsRegistered, "known to Windows as a browser");
                    Expect((ShellIntegration.OpenCommand() ?? string.Empty).Contains(Path.GetFileName(AppInfo.ExePath)) && ShellIntegration.OpenCommand().EndsWith("\"%1\""), "opens links with " + ShellIntegration.OpenCommand());
                    ShellIntegration.Unregister();
                    Expect(!ShellIntegration.IsRegistered, "removed again");
                    if (wasRegistered) ShellIntegration.Register();
                    return Task.CompletedTask;
                });
                await Step("Tabs come back next time", async () =>
                {
                    MainWindow.SaveAll();
                    var (saved, selected) = Session.Load();
                    Expect(saved.Count == 2, "two tabs saved, found " + saved.Count);
                    Expect(saved[0].Title == "First page" && saved[1].Title == "Second page", "their titles");
                    Expect(selected == 1, "the selected tab");
                    var again = new MainWindow();
                    OffScreen(again);
                    again.Show();
                    again.Start(null);
                    Pump();
                    Expect(again.Tabs.Count == 2, "two tabs back");
                    Expect(again.Tabs[0].View == null, "tabs not shown yet wait until they're clicked");
                    await Wait(() => again.Current.Title == "Second page", 20, "the selected tab to load");
                    again.Select(again.Tabs[0]);
                    await Wait(() => again.Tabs[0].View?.CoreWebView2 != null && !again.Tabs[0].IsLoading && again.Tabs[0].Url.EndsWith("first.html"), 20,
                        "the other tab to load when clicked");
                    // Closing a window while a page is still starting mustn't cause an error.
                    var starting = again.NewTab(Session.Load().Tabs[1].Url, true);
                    again.Close();
                    await Task.Delay(1500);
                });
                await Step("Dark theme", async () =>
                {
                    ThemeManager.Apply(ThemeMode.Dark);
                    main.NewTab(select: true);
                    Pump();
                    Screenshots.All("Dark theme");
                    ShowAndClose(new SettingsWindow(main));
                    ShowAndClose(About.Build(main));
                    ShowAndClose(new AboutWindow(main));
                    ThemeManager.Apply(ThemeMode.Light);
                    await Task.CompletedTask;
                });
                await Step("Portable mode: settings kept next to the app, and brought from this PC by a new portable copy", () =>
                {
                    // What this PC has in the registry goes into a new portable copy's settings file.
                    Settings.Theme = Settings.Theme; // so there's one to bring
                    var copy = Path.Combine(_temp, "Portable copy");
                    Portable.BringIn(Path.Combine(_temp, "no files"), copy, @"Software\" + AppInfo.Name);
                    var brought = File.Exists(Path.Combine(copy, "settings.txt")) ? File.ReadAllText(Path.Combine(copy, "settings.txt")) : string.Empty;
                    Expect(brought.Contains("\tTheme\t"), "the settings came along: " + brought.Replace("\n", " | "));
                    // In portable mode settings go to the file, not the registry.
                    var before = Settings.Theme;
                    Portable.UseForTests(Path.Combine(_temp, "Portable data"));
                    try
                    {
                        Settings.Theme = ThemeMode.Dark;
                        Expect(Settings.Theme == ThemeMode.Dark && File.ReadAllText(Portable.SettingsFile).Contains("\tTheme\tDark"), "kept in the Data folder");
                    }
                    finally { Portable.UseForTests(null); }
                    Expect(Settings.Theme == before, "the registry's own setting untouched");
                    return Task.CompletedTask;
                });
                await Step("Settings window", () => { ShowAndClose(new SettingsWindow(main)); return Task.CompletedTask; });
            foreach (var (code, heading) in new[] { ("ml", "ക്രമീകരണങ്ങൾ"), ("hi", "सेटिंग्स"), ("ar", "الإعدادات"), ("ta", "அமைப்புகள்") })
                await Step("In another language: " + code, () =>
                {
                    LangUi.Use(code);
                    try
                    {
                        Expect(Lang.Current == code, "the language to be loaded from the app");
                        var w = new SettingsWindow(main);
                        OffScreen(w);
                        w.Show();
                        Pump();
                        var texts = LangTexts(w);
                        Expect(texts.Any(t => t != null && t.Contains(heading)), "the settings window in the language: " + string.Join(" | ", texts.Take(8)));
                        Expect(!texts.Contains("Settings") && !texts.Contains("Appearance") && !texts.Contains("Updates"), "no English headings left: " + string.Join(" | ", texts.Take(12)));
                        Expect(w.FlowDirection == (code == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight), "Arabic windows mirrored, others not");
                        Screenshots.One(w, "Settings in " + code);
                        w.Close();
                        Pump();
                    }
                    finally
                    {
                        LangUi.Use("en");
                    }
                    return Task.CompletedTask;
                });
                await Step("About window", () => { ShowAndClose(About.Build(main)); return Task.CompletedTask; });
                await Step("Close", () =>
                {
                    main.Close();
                    return Task.CompletedTask;
                });
            }

            (Settings.AskWhereToSave, Settings.SortDownloads, Settings.FastDownloads) = savedDownloads;
            Settings.MutedSites = savedMuted;
            Settings.TabsOnSide = savedSide;
            (Settings.SecureConnections, Settings.InsecureSites) = savedSecure;
            (Settings.ForgetWhenClosing, Settings.ForgetCookies, Settings.ForgetHistory, Settings.ForgetSites, Settings.ForgetPending) = savedForget;
            Settings.Theme = savedTheme;
            Settings.RestoreTabs = savedRestore;
            Settings.OfferToSavePasswords = savedOffer;
            Verify.AutoAnswer = null;
            Settings.AllowedSites = savedAllowed;
            (Settings.BlockAds, Settings.HideCookieBanners, Settings.BlockPopups) = savedBlocking;
            _log.AppendLine(Errors.Count == 0 ? "SELF-TEST PASSED" : $"SELF-TEST FAILED ({Errors.Count})");
            try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(AppInfo.ExePath) ?? ".", "self-test.log"), _log.ToString()); }
            catch { /* read-only folder */ }
            await Task.Delay(500); // let the engine let go of the profile folder
            try { Directory.Delete(_temp, true); }
            catch { /* ignore */ }
            return Errors.Count == 0 ? 0 : 1;
        }

        /// <summary>The value of a box on the page.</summary>
        private static async Task<string> Value(BrowserTab tab, string id)
        {
            var json = await tab.View.CoreWebView2.ExecuteScriptAsync($"document.getElementById('{id}').value");
            return JsonText(json);
        }

        /// <summary>A JSON string from the page as plain text.</summary>
        private static string JsonText(string json) => new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<string>(json) ?? string.Empty;

        /// <summary>How a part of the page is shown (its CSS display).</summary>
        private static async Task<string> Display(BrowserTab tab, string selector)
        {
            var json = await tab.View.CoreWebView2.ExecuteScriptAsync($"getComputedStyle(document.querySelector('{selector}')).display");
            return json.Trim('"');
        }

        /// <summary>One second of a quiet 440 Hz tone, as a WAV file.</summary>
        private static byte[] Tone()
        {
            const int rate = 22050;
            var samples = new short[rate];
            for (var i = 0; i < samples.Length; i++) samples[i] = (short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 3000);
            using (var m = new MemoryStream())
            using (var w = new BinaryWriter(m))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + samples.Length * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(samples.Length * 2);
                foreach (var s in samples) w.Write(s);
                w.Flush();
                return m.ToArray();
            }
        }

        /// <summary>Writes a test page and returns its path.</summary>
        private static string Page(string name, string title, string body)
        {
            var path = Path.Combine(_temp, name);
            File.WriteAllText(path, $"<!doctype html><html><head><meta charset='utf-8'><title>{title}</title></head>" +
                                    $"<body style='font-family:Segoe UI;padding:40px'><h1>{title}</h1>{body}</body></html>");
            return path;
        }

        /// <summary>Takes a screenshot of the window.</summary>
        private static async Task Capture(MainWindow main, string name)
        {
            try
            {
                Directory.CreateDirectory(Screenshots.Folder);
                using (var fs = File.Create(Path.Combine(Screenshots.Folder, $"web {name}.png")))
                {
                    // The engine never answers for a page that isn't shown, so it's given 15 seconds.
                    var work = main.Current.View.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, fs);
                    if (await Task.WhenAny(work, Task.Delay(15000)) != work) Note("couldn't capture the page " + name + ": no answer");
                    else await work;
                }
            }
            catch (Exception ex)
            {
                Note("couldn't capture the page: " + ex.Message);
            }
        }

        /// <summary>Runs one step, writing to the log whether it passed.</summary>
        private static async Task Step(string name, Func<Task> action)
        {
            var before = Errors.Count;
            var started = DateTime.UtcNow;
            _log.AppendLine("...   " + name);
            WriteLog();
            try
            {
                // A step that gets stuck fails by itself, so the steps after it still run and the log says which.
                var work = action();
                if (await Task.WhenAny(work, Task.Delay(StepLimit)) != work)
                    throw new TimeoutException($"the step took longer than {StepLimit.TotalSeconds:0} seconds");
                await work;
                Pump();
                Screenshots.All(name);
                if (Errors.Count > before) throw new Exception(string.Join(" | ", Errors.Skip(before)));
                _log.AppendLine($"ok    {name} ({(DateTime.UtcNow - started).TotalSeconds:0.0}s)");
            }
            catch (Exception ex)
            {
                if (Errors.Count == before) Errors.Add(name + ": " + ex.Message);
                _log.AppendLine("FAIL  " + name + ": " + ex);
            }
            WriteLog();
        }

        /// <summary>The longest one step may take.</summary>
        private static readonly TimeSpan StepLimit = TimeSpan.FromSeconds(100);

        /// <summary>Writes the log so far (so it can be read even if the self-test is stopped part way).</summary>
        private static void WriteLog()
        {
            try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(AppInfo.ExePath) ?? ".", "self-test.log"), _log.ToString()); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { /* read-only folder */ }
        }

        /// <summary>Adds a note to the log under the step.</summary>
        private static void Note(string text)
        {
            _log.AppendLine("      " + text);
            WriteLog();
        }

        /// <summary>Fails the step when the condition isn't true.</summary>
        private static void Expect(bool condition, string what)
        {
            if (!condition) throw new Exception("expected " + what);
        }

        /// <summary>Waits until the condition is true (failing after some seconds).</summary>
        private static async Task Wait(Func<bool> condition, int seconds, string what)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (!condition())
            {
                if (DateTime.UtcNow > until) throw new Exception("timed out waiting for " + what);
                await Task.Delay(50);
            }
        }

        // ================================================================ a Chrome Web Store package, made here

        private static byte[] DerLength(int n) =>
            n < 0x80 ? new[] { (byte)n } : n < 0x100 ? new byte[] { 0x81, (byte)n } : new byte[] { 0x82, (byte)(n >> 8), (byte)n };

        private static byte[] Der(byte tag, byte[] body) => new[] { tag }.Concat(DerLength(body.Length)).Concat(body).ToArray();

        private static byte[] DerInteger(byte[] v) => Der(0x02, (v[0] & 0x80) != 0 ? new byte[] { 0 }.Concat(v).ToArray() : v);

        private static byte[] ProtoField(int number, byte[] value)
        {
            var bytes = new List<byte>();
            void Varint(ulong v)
            {
                do
                {
                    var b = (byte)(v & 0x7F);
                    v >>= 7;
                    bytes.Add(v != 0 ? (byte)(b | 0x80) : b);
                } while (v != 0);
            }
            Varint((ulong)(number << 3 | 2));
            Varint((ulong)value.Length);
            bytes.AddRange(value);
            return bytes.ToArray();
        }

        /// <summary>A CRX3 holding these files, signed by a developer key (whose id it gets).</summary>
        private static byte[] TestCrx(System.Security.Cryptography.RSA developer, string manifest, string script, out string id)
        {
            var p = developer.ExportParameters(false);
            var spki = Der(0x30, Der(0x30, new byte[] { 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01, 0x05, 0x00 })
                .Concat(Der(0x03, new byte[] { 0 }.Concat(Der(0x30, DerInteger(p.Modulus).Concat(DerInteger(p.Exponent)).ToArray())).ToArray())).ToArray());
            id = Core.Crx.IdOfKey(spki);
            byte[] archive;
            using (var ms = new MemoryStream())
            {
                using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
                {
                    using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open())) w.Write(manifest);
                    using (var w = new StreamWriter(zip.CreateEntry("s.js").Open())) w.Write(script);
                }
                archive = ms.ToArray();
            }
            byte[] crxId;
            using (var sha = System.Security.Cryptography.SHA256.Create()) crxId = sha.ComputeHash(spki).Take(16).ToArray();
            var signedData = ProtoField(1, crxId);
            var signed = Encoding.ASCII.GetBytes("CRX3 SignedData\0").Concat(BitConverter.GetBytes(signedData.Length)).Concat(signedData).Concat(archive).ToArray();
            var signature = developer.SignData(signed, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
            var header = ProtoField(2, ProtoField(1, spki).Concat(ProtoField(2, signature)).ToArray()).Concat(ProtoField(10000, signedData)).ToArray();
            return Encoding.ASCII.GetBytes("Cr24").Concat(BitConverter.GetBytes(3u)).Concat(BitConverter.GetBytes((uint)header.Length)).Concat(header).Concat(archive).ToArray();
        }

        /// <summary>Waits until an async condition is true.</summary>
        private static async Task WaitAsync(Func<Task<bool>> condition, int seconds, string what)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (!await condition())
            {
                if (DateTime.UtcNow > until) throw new Exception("timed out waiting for " + what);
                await Task.Delay(100);
            }
        }

        /// <summary>Lets the windows handle what's waiting.</summary>
        private static void Pump()
        {
            foreach (Window w in Application.Current.Windows) w.UpdateLayout();
            Application.Current.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }

        /// <summary>Puts a window where it can't be seen.</summary>
        private static void OffScreen(Window w)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.WindowState = WindowState.Normal;
            w.Left = -20000;
            w.Top = -20000;
            w.ShowActivated = false;
            w.ShowInTaskbar = false;
        }

        /// <summary>Shows a window, takes its screenshot and closes it.</summary>
        private static void ShowAndClose(Window w)
        {
            OffScreen(w);
            w.Show();
            Pump();
            Screenshots.One(w, w.Title);
            w.Close();
        }

        /// <summary>Every text a window shows (its title too), for checking it's in the chosen language.</summary>
        private static List<string> LangTexts(Window w)
        {
            var list = new List<string> { w.Title };
            void Walk(DependencyObject o)
            {
                if (o is System.Windows.Controls.TextBlock t) list.Add(t.Text);
                else if (o is System.Windows.Controls.ContentControl c && c.Content is string text) list.Add(text);
                foreach (var child in LogicalTreeHelper.GetChildren(o))
                    if (child is DependencyObject d) Walk(d);
            }
            Walk(w);
            return list;
        }
    }
}
