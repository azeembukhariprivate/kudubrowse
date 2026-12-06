// Sites as apps: making one from a page (its name, its picture from the site's icon, shortcuts in the Start menu and
// on the desktop when asked), the list of them (open, remove), and taking their shortcuts away when uninstalling.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kudubrowse.Controls;
using Kudubrowse.Core;
using Microsoft.Web.WebView2.Core;

namespace Kudubrowse.Views
{
    /// <summary>The site apps: where they and their pictures and shortcuts are kept.</summary>
    public static class SiteAppsUi
    {
        private static SiteApps _all;
        /// <summary>Every site app (apps.txt next to the bookmarks).</summary>
        public static SiteApps All => _all ?? (_all = SiteApps.Load(Path.Combine(BrowserLibrary.Folder, "apps.txt")));
        /// <summary>An app's picture (an icon file, for its shortcuts and window).</summary>
        public static string IconPath(SiteApp app) => Path.Combine(BrowserLibrary.Folder, "Apps", app.IconFileName);
        /// <summary>Where the Start menu shortcuts go (the self-test uses its own folder).</summary>
        public static string StartMenuFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), SiteApps.StartMenuFolderName);
        /// <summary>The desktop (the self-test uses its own folder).</summary>
        public static string DesktopFolder { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        /// <summary>The app id after "--app" in a start's arguments, or null.</summary>
        public static string AppIdIn(string[] args)
        {
            var i = Array.FindIndex(args, a => string.Equals(a, "--app", StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length && SiteApps.ValidId(args[i + 1]) ? args[i + 1] : null;
        }

        /// <summary>Makes an app of a tab's page: its picture and shortcuts (on the desktop too when asked).</summary>
        public static async Task<SiteApp> Make(BrowserTab tab, string name, bool desktop)
        {
            var app = All.Add(name, tab.Url, tab.Room);
            if (app == null) return null;
            WriteIcon(app, await Favicon(tab));
            foreach (var folder in desktop ? new[] { StartMenuFolder, DesktopFolder } : new[] { StartMenuFolder })
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    var path = SiteApps.FreeShortcutPath(folder, app.Name);
                    SiteAppShell.MakeShortcut(app, path, IconPath(app));
                    app.Shortcuts.Add(path);
                }
                catch (Exception ex) when (ex is COMException || ex is IOException || ex is UnauthorizedAccessException) { }
            }
            All.Save();
            return app;
        }

        /// <summary>Removes an app: its window closes, its shortcuts and picture go. The site's logins stay in its room.</summary>
        public static void Remove(SiteApp app)
        {
            foreach (var w in MainWindow.Open.Where(w => w.App?.Id == app.Id).ToList()) w.Close();
            DeleteShortcuts(app);
            try { File.Delete(IconPath(app)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            All.Remove(app);
        }

        /// <summary>Takes every app's shortcuts away (the uninstaller asks for this; the apps' list stays).</summary>
        public static void RemoveShortcuts()
        {
            foreach (var app in All.All) DeleteShortcuts(app);
            All.Save();
        }

        /// <summary>Deletes an app's shortcuts: only those that still start it, so a file put there since is left alone.</summary>
        private static void DeleteShortcuts(SiteApp app)
        {
            foreach (var path in app.Shortcuts)
            {
                try
                {
                    if (File.Exists(path) && SiteAppShell.ReadShortcut(path).Arguments == app.Arguments) File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            app.Shortcuts.Clear();
            try
            {
                if (Directory.Exists(StartMenuFolder) && !Directory.EnumerateFileSystemEntries(StartMenuFolder).Any()) Directory.Delete(StartMenuFolder);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>The site's own icon from the page, as a PNG, or null.</summary>
        private static async Task<byte[]> Favicon(BrowserTab tab)
        {
            try
            {
                var core = tab.View?.CoreWebView2;
                if (core == null) return null;
                using (var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png))
                {
                    if (stream == null) return null;
                    var ms = new MemoryStream();
                    await stream.CopyToAsync(ms);
                    return ms.Length > 0 ? ms.ToArray() : null;
                }
            }
            catch (Exception ex) when (ex is COMException || ex is InvalidOperationException || ex is ArgumentException || ex is NotImplementedException)
            {
                return null;
            }
        }

        /// <summary>The app's picture in the sizes Windows uses: the site's icon, else its first letter on a colour.</summary>
        public static void WriteIcon(SiteApp app, byte[] faviconPng)
        {
            BitmapSource favicon = null;
            if (faviconPng != null)
            {
                try { favicon = BitmapDecoder.Create(new MemoryStream(faviconPng), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0]; }
                catch (Exception ex) when (ex is NotSupportedException || ex is FileFormatException || ex is ArgumentException || ex is COMException) { }
            }
            var pictures = new List<(int, byte[])>();
            foreach (var size in new[] { 16, 24, 32, 48, 64, 256 }) pictures.Add((size, Png(Draw(app, favicon, size))));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(IconPath(app)));
                File.WriteAllBytes(IconPath(app), IconFile.FromPngs(pictures));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>One size of the app's picture.</summary>
        private static BitmapSource Draw(SiteApp app, BitmapSource favicon, int size)
        {
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                if (favicon != null) dc.DrawImage(favicon, new Rect(0, 0, size, size));
                else
                {
                    // The colours rooms use, picked by the name, so an app keeps its colour.
                    var colour = (Color)ColorConverter.ConvertFromString(Rooms.Colors[app.Name.Sum(c => c) % Rooms.Colors.Length]);
                    dc.DrawRoundedRectangle(new SolidColorBrush(colour), null, new Rect(0, 0, size, size), size * 0.22, size * 0.22);
                    var first = app.Name.FirstOrDefault(char.IsLetterOrDigit);
                    var letter = first == default(char) ? "?" : char.ToUpper(first, CultureInfo.CurrentCulture).ToString();
                    var text = new FormattedText(letter, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size * 0.6, Brushes.White, 1.0);
                    dc.DrawText(text, new Point((size - text.Width) / 2, (size - text.Height) / 2));
                }
            }
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        private static byte[] Png(BitmapSource picture)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using (var ms = new MemoryStream())
            {
                encoder.Save(ms);
                return ms.ToArray();
            }
        }

        /// <summary>The app's picture for its window, or null (read whole, so the file isn't kept open).</summary>
        public static BitmapFrame WindowIcon(SiteApp app)
        {
            try
            {
                if (!File.Exists(IconPath(app))) return null;
                return BitmapFrame.Create(new MemoryStream(File.ReadAllBytes(IconPath(app))), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is FileFormatException)
            {
                return null;
            }
        }

        /// <summary>A text shown as it is (a site's name or address), never put into another language.</summary>
        public static TextBlock AsItIs(TextBlock text)
        {
            text.SetBinding(TextBlock.TextProperty, new Binding { Source = text.Text, Mode = BindingMode.OneTime });
            return text;
        }
    }

    /// <summary>"Make this site an app": its name, and the desktop too or not.</summary>
    public sealed class SiteAppMakeWindow : Window
    {
        /// <summary>The name box.</summary>
        public TextBox NameBox { get; } = new TextBox { MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 13.5 };
        /// <summary>"Put it on the desktop too".</summary>
        public CheckBox Desktop { get; } = new CheckBox { Content = "Put it on the desktop too", IsChecked = true, Margin = new Thickness(0, 12, 0, 0) };
        /// <summary>The app made, once it is.</summary>
        public SiteApp Made { get; private set; }

        private readonly BrowserTab _tab;

        /// <summary>Asks about making an app of a tab's page.</summary>
        public static SiteAppMakeWindow Ask(MainWindow browser, BrowserTab tab)
        {
            if (tab == null || !SiteApps.IsWebAddress(tab.Url)) return null;
            var w = new SiteAppMakeWindow(browser, tab);
            w.Show();
            return w;
        }

        public SiteAppMakeWindow(Window owner, BrowserTab tab)
        {
            _tab = tab;
            Width = 460;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            Dialogs.Prepare(this, "Make this site an app · " + AppInfo.Name, owner);
            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            root.Children.Add(Ui.Heading("Make this site an app", 18));
            root.Children.Add(Ui.Subtle("It opens in a window of its own, with its own button on the taskbar, and you'll find it in the Start menu.", 12.5).Margin(0, 4, 0, 14));
            root.Children.Add(Ui.Text("Name", 12.5).Margin(0, 0, 0, 4));
            NameBox.Text = SiteApps.SuggestName(tab.Title, tab.Url);
            root.Children.Add(NameBox);
            var address = SiteAppsUi.AsItIs(Ui.Subtle(AddressBar.Display(tab.Url), 12, false));
            address.TextTrimming = TextTrimming.CharacterEllipsis;
            address.Margin = new Thickness(0, 6, 0, 0);
            root.Children.Add(address);
            if (BrowserRooms.All.All.Count > 1 && tab.Room != Rooms.DefaultId)
                root.Children.Add(Ui.Subtle(Lang.T("It uses your logins in the {0} room.", BrowserRooms.All.Find(tab.Room).Name), 12).Margin(0, 6, 0, 0));
            root.Children.Add(Desktop);
            var buttons = Ui.Row();
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Margin = new Thickness(0, 18, 0, 0);
            var cancel = Ui.Button("Cancel");
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.Click += (s, e) => Close();
            var make = Ui.Button("Make the app", "IconPlus", "PrimaryButton");
            make.IsDefault = true;
            make.Click += async (s, e) =>
            {
                make.IsEnabled = false;
                await MakeIt();
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(make);
            root.Children.Add(buttons);
            Content = root;
            Loaded += (s, e) =>
            {
                NameBox.Focus();
                NameBox.SelectAll();
            };
        }

        /// <summary>Makes the app, closes this window and opens the app.</summary>
        public async Task<SiteApp> MakeIt(bool open = true)
        {
            Made = await SiteAppsUi.Make(_tab, NameBox.Text, Desktop.IsChecked == true);
            Close();
            if (Made != null && open) MainWindow.OpenApp(Made);
            return Made;
        }
    }

    /// <summary>The list of site apps: open one, or remove it.</summary>
    public sealed class SiteAppsWindow : Window
    {
        private static SiteAppsWindow _open;
        private readonly StackPanel _list = new StackPanel();

        /// <summary>Shows the list (bringing it forward when it's open).</summary>
        public static SiteAppsWindow Show(Window owner)
        {
            if (_open == null || !_open.IsLoaded)
            {
                _open = new SiteAppsWindow(owner);
                _open.Show();
            }
            _open.Activate();
            return _open;
        }

        /// <summary>How many apps are listed.</summary>
        public int Count => SiteAppsUi.All.All.Count;

        public SiteAppsWindow(Window owner)
        {
            Width = 580;
            Height = 480;
            Dialogs.Prepare(this, "Site apps · " + AppInfo.Name, owner);
            var root = new Grid { Margin = new Thickness(20, 16, 20, 16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.Children.Add(Ui.Column(Ui.Heading("Site apps", 18),
                Ui.Subtle("Sites in a window of their own, with their own button on the taskbar. Make one from the menu on any site.", 12.5).Margin(0, 4, 0, 0)).At(0, 0));
            root.Children.Add(new Border
            {
                Child = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 12, 0, 12),
                Padding = new Thickness(6)
            }.Res(Border.BorderBrushProperty, "BorderBrush").Res(Border.BackgroundProperty, "SurfaceBg").At(1, 0));
            root.Children.Add(Ui.Subtle("To keep an app on the taskbar, right-click its button there and choose Pin to taskbar.", 12).At(2, 0));
            Content = root;
            Fill();
            Action changed = () => Dispatcher.BeginInvoke(new Action(Fill));
            SiteAppsUi.All.Changed += changed;
            Closed += (s, e) =>
            {
                SiteAppsUi.All.Changed -= changed;
                _open = null;
            };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) Close();
            };
        }

        /// <summary>A row per app.</summary>
        private void Fill()
        {
            _list.Children.Clear();
            if (SiteAppsUi.All.All.Count == 0)
            {
                _list.Children.Add(Ui.Subtle("No site apps yet. Open a site, then choose Menu › Make this site an app.", 12.5).Margin(10, 12, 10, 12));
                return;
            }
            foreach (var app in SiteAppsUi.All.All.ToList())
            {
                var row = Ui.Columns(Ui.Auto, Ui.Star(), Ui.Auto, Ui.Auto);
                row.Margin = new Thickness(6, 6, 6, 6);
                var icon = SiteAppsUi.WindowIcon(app);
                if (icon != null) row.Children.Add(new Image { Source = icon, Width = 32, Height = 32, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }.At(0, 0));
                var name = SiteAppsUi.AsItIs(Ui.Text(app.Name, 13.5, bold: true));
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var address = SiteAppsUi.AsItIs(Ui.Subtle(AddressBar.Display(app.Url), 12, false));
                address.TextTrimming = TextTrimming.CharacterEllipsis;
                var about = Ui.Column(name, address);
                if (app.Room != Rooms.DefaultId)
                    about.Children.Add(Ui.Subtle(Lang.T("In the {0} room", BrowserRooms.All.Find(app.Room).Name), 11.5, false));
                about.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(about.At(0, 1));
                var open = Ui.Small(Ui.Button("Open", "IconExternal"));
                open.Margin = new Thickness(8, 0, 0, 0);
                open.Click += (s, e) => MainWindow.OpenApp(app);
                row.Children.Add(open.At(0, 2));
                var remove = Ui.Small(Ui.Button("Remove", "IconTrash", "GhostButton"));
                remove.Margin = new Thickness(6, 0, 0, 0);
                remove.ToolTip = "Remove the app and its shortcuts (your logins on the site stay)";
                remove.Click += (s, e) =>
                {
                    if (Dialogs.Confirm(this, Lang.T("Remove {0}? Its window and shortcuts go; your logins on the site stay.", app.Name)))
                        SiteAppsUi.Remove(app);
                };
                row.Children.Add(remove.At(0, 3));
                _list.Children.Add(row);
            }
        }
    }
}
