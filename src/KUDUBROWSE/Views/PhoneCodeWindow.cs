// "Open on your phone": the page's address as a QR code, made on this PC (Core/QrCode.cs), for the phone's camera.
// Nothing is sent anywhere: the phone reads the address from the screen and opens the page itself.
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kudubrowse.Controls;
using Kudubrowse.Core;

namespace Kudubrowse.Views
{
    public sealed class PhoneCodeWindow : Window
    {
        /// <summary>Light squares around the code, as the standard asks, so a camera finds its edge.</summary>
        private const int QuietSquares = 4;

        /// <summary>The address in the code.</summary>
        public string Address { get; }
        /// <summary>The code, or null when the address is too long for one.</summary>
        public QrCode Code { get; }
        /// <summary>The picture shown.</summary>
        public BitmapSource Picture { get; }
        /// <summary>True when the "same Wi-Fi" note is shown.</summary>
        public bool ShowsHomeNote { get; }

        /// <summary>Shows the code for a tab's page, or says why a page can't be sent.</summary>
        public static PhoneCodeWindow Show(MainWindow browser, BrowserTab tab)
        {
            var address = QrCode.AddressFor(tab?.Url);
            if (address == null)
            {
                Dialogs.Info(browser, "Only web pages can be opened on a phone this way.");
                return null;
            }
            var w = new PhoneCodeWindow(browser, tab.Title, address);
            w.Show();
            return w;
        }

        /// <summary>Makes the window for a page's title and address.</summary>
        public PhoneCodeWindow(Window owner, string title, string address)
        {
            Address = address;
            Code = QrCode.Make(address);
            ShowsHomeNote = Code != null && QrCode.IsLocalAddress(address);
            Width = 440;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            Dialogs.Prepare(this, "Open on your phone · " + AppInfo.Name, owner);

            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            root.Children.Add(Ui.Heading("Open this page on your phone", 18));
            if (Code == null)
            {
                root.Children.Add(Ui.Subtle("This address is too long for a QR code. Copy it and send it to your phone another way.", 12.5).Margin(0, 6, 0, 0));
            }
            else
            {
                root.Children.Add(Ui.Subtle("Point your phone's camera at the code, then tap the link it shows.", 12.5).Margin(0, 4, 0, 14));
                Picture = Draw(Code, 1);
                // Always dark on white, whatever the theme: phones read a QR code best that way round.
                var side = Math.Max(220, Math.Min(390, (Code.Size + QuietSquares * 2) * 4));
                var image = new Image { Source = Picture, Width = side, Height = side, SnapsToDevicePixels = true };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                root.Children.Add(new Border
                {
                    Child = image,
                    Background = Brushes.White,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            var name = Ui.Text(string.IsNullOrWhiteSpace(title) ? address : title, 13, bold: true);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.Margin = new Thickness(0, 14, 0, 0);
            root.Children.Add(Shown(name));
            var shownAddress = Ui.Subtle(address, 12, false);
            shownAddress.TextTrimming = TextTrimming.CharacterEllipsis;
            shownAddress.ToolTip = address;
            root.Children.Add(Shown(shownAddress));
            if (ShowsHomeNote)
                root.Children.Add(Ui.Subtle("This page is on your own network: your phone can open it only when it's on the same Wi-Fi.", 12)
                    .Margin(0, 10, 0, 0).Res(TextBlock.ForegroundProperty, "WarnText"));

            var buttons = Ui.Row();
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Margin = new Thickness(0, 18, 0, 0);
            var copy = Ui.Button("Copy the address", "IconCopy");
            copy.Click += (s, e) => Ui.Copy(address);
            copy.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(copy);
            if (Code != null)
            {
                var save = Ui.Button("Save the picture…", "IconSave");
                save.Click += (s, e) => SavePicture(title);
                save.Margin = new Thickness(0, 0, 8, 0);
                buttons.Children.Add(save);
            }
            var close = Ui.Button("Close", null, "PrimaryButton");
            close.IsDefault = true;
            close.IsCancel = true;
            close.Click += (s, e) => Close();
            buttons.Children.Add(close);
            root.Children.Add(buttons);
            Content = root;
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) Close();
            };
        }

        /// <summary>A page's own title or address: shown as it is, never put into another language.</summary>
        private static TextBlock Shown(TextBlock text)
        {
            text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding { Source = text.Text, Mode = System.Windows.Data.BindingMode.OneTime });
            return text;
        }

        /// <summary>The code as a black and white picture, with its light edge, at a number of pixels per square.</summary>
        public static BitmapSource Draw(QrCode code, int scale)
        {
            var side = (code.Size + QuietSquares * 2) * scale;
            var pixels = new byte[side * side];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = 255;
            for (var y = 0; y < code.Size; y++)
                for (var x = 0; x < code.Size; x++)
                {
                    if (!code[x, y]) continue;
                    for (var dy = 0; dy < scale; dy++)
                    {
                        var row = ((y + QuietSquares) * scale + dy) * side + (x + QuietSquares) * scale;
                        for (var dx = 0; dx < scale; dx++) pixels[row + dx] = 0;
                    }
                }
            var bitmap = BitmapSource.Create(side, side, 96, 96, PixelFormats.Gray8, null, pixels, side);
            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>Saves the code as a PNG, 10 pixels a square, for printing or sending.</summary>
        private void SavePicture(string title)
        {
            var name = DownloadRules.SafeName((string.IsNullOrWhiteSpace(title) ? "page" : title.Trim()) + QrCode.PictureSuffix);
            var path = Dialogs.SaveFile(this, "Save the QR code", name, "PNG picture (*.png)|*.png");
            if (path == null) return;
            try { SavePng(Code, path); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Dialogs.Error(this, Lang.T("The picture couldn't be saved: {0}", ex.Message));
            }
        }

        /// <summary>Writes the code to a PNG file, 10 pixels a square.</summary>
        public static void SavePng(QrCode code, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Draw(code, 10)));
            using (var file = File.Create(path)) encoder.Save(file);
        }
    }
}
