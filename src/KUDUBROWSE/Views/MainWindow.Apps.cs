// A browser window that is a site app (Core/SiteApps.cs): one page, no tab strip, the app's name, picture and its own
// taskbar button. New tabs and links that open a new window go to a browser window; its tab isn't kept with the
// browser's tabs.
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Kudubrowse.Controls;
using Kudubrowse.Core;

namespace Kudubrowse.Views
{
    public sealed partial class MainWindow
    {
        /// <summary>The site app this window shows, or null for a browser window.</summary>
        public SiteApp App { get; private set; }
        /// <summary>True for a site app's window.</summary>
        public bool IsApp => App != null;

        /// <summary>
        /// True once last time's tabs were put back in a window (Start). Until then they aren't saved over: the browser
        /// may have been started as a site app only.
        /// </summary>
        private static bool _sessionLoaded;

        /// <summary>The browser window used last (private ones too, not site apps), or null.</summary>
        public static MainWindow LastBrowser => Open.Where(w => !w.IsApp).OrderBy(w => w._activatedAt).LastOrDefault();

        /// <summary>Opens a site app's window (or brings it forward when it's open).</summary>
        public static MainWindow OpenApp(SiteApp app)
        {
            var open = Open.FirstOrDefault(w => w.App?.Id == app.Id);
            if (open != null)
            {
                if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
                open.Activate();
                return open;
            }
            var w = new MainWindow(false, app);
            w.Show();
            if (app.Maximized) w.WindowState = WindowState.Maximized;
            w.NewTab(app.Url, true, null, app.Room);
            w.Activate();
            return w;
        }

        /// <summary>
        /// A browser window to open things in from a site app: the last one used, else a new one (with last time's tabs,
        /// when the browser was started as an app).
        /// </summary>
        public static MainWindow ForBrowsing()
        {
            var w = Open.Where(x => !x.IsApp && !x.IsPrivate).OrderBy(x => x._activatedAt).LastOrDefault();
            if (w != null) return w;
            w = new MainWindow();
            w.Show();
            w.Start(null, newTabIfEmpty: false);
            return w;
        }

        /// <summary>Makes this window the app's: called last in the constructor.</summary>
        private void BecomeApp(SiteApp app)
        {
            App = app;
            Title = app.Name;
            ApplyTabsPlace();
            _address.IsReadOnly = true;
            _address.ToolTip = "The page's address";
            var icon = SiteAppsUi.WindowIcon(app);
            if (icon != null) Icon = icon;
            if (app.Place != null && OnScreen(app.Place))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = app.Place[0];
                Top = app.Place[1];
                Width = app.Place[2];
                Height = app.Place[3];
            }
            else
            {
                Width = 1000;
                Height = 760;
            }
            // Its own taskbar button: marked before Windows first shows it, and unmarked before it goes, as Windows asks.
            SourceInitialized += (s, e) => Mark(app);
            Closing += (s, e) =>
            {
                var place = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
                if (!place.IsEmpty && SiteAppsUi.All.Find(app.Id) != null)
                    SiteAppsUi.All.Remember(app, place.Left, place.Top, place.Width, place.Height, WindowState == WindowState.Maximized);
                Mark(null);
            };
        }

        /// <summary>Puts the app's taskbar marks on the window, or takes them off.</summary>
        private void Mark(SiteApp app)
        {
            try { SiteAppShell.MarkWindow(new WindowInteropHelper(this).Handle, app, app == null ? null : SiteAppsUi.IconPath(app)); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException) { }
        }

        /// <summary>True when a window kept from last time would still be on one of the screens.</summary>
        private static bool OnScreen(double[] place)
        {
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            var window = new Rect(place[0], place[1], place[2], place[3]);
            window.Intersect(screen);
            return !window.IsEmpty && window.Width >= 120 && window.Height >= 80;
        }

        /// <summary>The window's title: the page's own, else the app's name.</summary>
        private string AppTitle(BrowserTab t) => string.IsNullOrWhiteSpace(t?.Title) || t.IsBlank ? App.Name : t.Title;

        /// <summary>A site app's menu: the page in the browser, and the few things that make sense for one page.</summary>
        private void ShowAppMenu(Button anchor)
        {
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            menu.Items.Add(Item("Open in the browser", () =>
            {
                if (Current == null || Current.IsBlank) return;
                var w = ForBrowsing();
                w.NewTab(Current.Url, true, null, Current.Room);
                w.Activate();
            }));
            menu.Items.Add(Item("New window", NewWindow, "Ctrl+N"));
            menu.Items.Add(new Separator());
            var zoom = new MenuItem { Header = $"Zoom ({Math.Round((Current?.Zoom ?? 1) * 100)}%)" };
            zoom.Items.Add(Item("Bigger", () => ZoomBy(1.1), "Ctrl++"));
            zoom.Items.Add(Item("Smaller", () => ZoomBy(1 / 1.1), "Ctrl+-"));
            zoom.Items.Add(Item("Normal size", () => { if (Current != null) Current.Zoom = 1; }, "Ctrl+0"));
            menu.Items.Add(zoom);
            menu.Items.Add(Item("Print...", Print, "Ctrl+P"));
            menu.Items.Add(Item("Save the page as PDF...", async () => await SavePdf()));
            var phone = Item("Open on your phone (QR code)...", () => PhoneCodeWindow.Show(this, Current));
            phone.IsEnabled = QrCode.AddressFor(Current?.Url) != null;
            menu.Items.Add(phone);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Downloads", () => DownloadsWindow.Show(this), "Ctrl+J"));
            menu.Items.Add(Item("Passwords", () => PasswordsWindow.Show(this)));
            menu.Items.Add(Item("Site apps", () => SiteAppsWindow.Show(this)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Settings", () => new SettingsWindow(this).ShowDialog()));
            menu.Items.Add(Item("About " + AppInfo.Name, () => About.Show(this)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Lang.T("Close {0}", App.Name), Close, "Ctrl+W"));
            menu.IsOpen = true;
        }
    }
}
