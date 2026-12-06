// Sites as apps (apps.txt): a site such as WhatsApp or Gmail in its own window, with its own name, picture and taskbar
// button, started from a shortcut in the Start menu (and on the desktop when asked).
// lang.py: only Lang.T texts
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Kudubrowse.Core
{
    /// <summary>A site made into an app.</summary>
    public sealed class SiteApp
    {
        /// <summary>Its id ("app-1"): in its shortcut (--app app-1), its picture's name and its taskbar id.</summary>
        public string Id { get; set; }
        /// <summary>Its name, as the shortcut and the window show it.</summary>
        public string Name { get; set; }
        /// <summary>The page it opens.</summary>
        public string Url { get; set; }
        /// <summary>The room it opens in (its logins).</summary>
        public string Room { get; set; } = Rooms.DefaultId;
        /// <summary>The shortcuts made for it (removed with it).</summary>
        public List<string> Shortcuts { get; set; } = new List<string>();
        /// <summary>Where its window was last: left, top, width, height (empty until it's been closed once).</summary>
        public double[] Place { get; set; }
        /// <summary>True when its window was last made full size.</summary>
        public bool Maximized { get; set; }

        /// <summary>Its picture's file name (in the Apps folder).</summary>
        public string IconFileName => Id + ".ico";
        /// <summary>Windows' taskbar id for its window and shortcuts, so it gets its own button.</summary>
        public string TaskbarId => SiteApps.TaskbarPrefix + Id;
        /// <summary>What its shortcuts run.</summary>
        public string Arguments => "--app " + Id;
    }

    /// <summary>The site apps, kept in %LocalAppData%\KUDUBROWSE\apps.txt.</summary>
    public sealed class SiteApps
    {
        /// <summary>The start of every app's taskbar id ("KUDUBROWSE.App.app-1").</summary>
        public const string TaskbarPrefix = "KUDUBROWSE.App.";
        /// <summary>The folder in the Start menu for the apps' shortcuts.</summary>
        public const string StartMenuFolderName = "KUDUBROWSE apps";

        private readonly List<SiteApp> _apps = new List<SiteApp>();
        /// <summary>Where they're kept.</summary>
        public string File { get; }
        /// <summary>An app was added, changed or removed.</summary>
        public event Action Changed;

        private SiteApps(string file)
        {
            File = file;
        }

        /// <summary>Every app, in the order they were made.</summary>
        public IReadOnlyList<SiteApp> All => _apps;

        /// <summary>The app with this id, or null.</summary>
        public SiteApp Find(string id) => _apps.FirstOrDefault(a => a.Id == id);

        /// <summary>Reads the apps (a line each: id, name, address, room, shortcuts, place, full size).</summary>
        public static SiteApps Load(string file)
        {
            var apps = new SiteApps(file);
            try
            {
                if (System.IO.File.Exists(file))
                    foreach (var line in System.IO.File.ReadAllLines(file, Encoding.UTF8))
                    {
                        var p = line.Split('\t');
                        if (p.Length < 4 || !ValidId(p[0]) || apps.Find(p[0]) != null || !IsWebAddress(p[2])) continue;
                        var app = new SiteApp { Id = p[0], Name = p[1].Length > 0 ? p[1] : p[2], Url = p[2], Room = Rooms.ValidId(p[3]) ? p[3] : Rooms.DefaultId };
                        if (p.Length > 4) app.Shortcuts = p[4].Split('|').Where(s => s.Length > 0).ToList();
                        if (p.Length > 5) app.Place = ParsePlace(p[5]);
                        if (p.Length > 6) app.Maximized = p[6] == "max";
                        apps._apps.Add(app);
                    }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return apps;
        }

        /// <summary>Keeps the apps.</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File));
                System.IO.File.WriteAllLines(File, _apps.Select(a => string.Join("\t", a.Id, Clean(a.Name), Clean(a.Url), a.Room,
                    string.Join("|", a.Shortcuts.Select(Clean)), PlaceText(a.Place), a.Maximized ? "max" : string.Empty)), Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            Changed?.Invoke();
        }

        /// <summary>Adds an app for a page (in a room) and keeps the list. Null for an address that isn't a web page.</summary>
        public SiteApp Add(string name, string url, string room)
        {
            if (!IsWebAddress(url)) return null;
            var n = 1;
            while (Find("app-" + n) != null) n++;
            var app = new SiteApp
            {
                Id = "app-" + n,
                Name = string.IsNullOrWhiteSpace(name) ? Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url : Clean(name).Trim(),
                Url = url,
                Room = Rooms.ValidId(room) ? room : Rooms.DefaultId
            };
            _apps.Add(app);
            Save();
            return app;
        }

        /// <summary>Takes an app off the list (its shortcuts and picture are removed by the caller).</summary>
        public bool Remove(SiteApp app)
        {
            if (!_apps.Remove(app)) return false;
            Save();
            return true;
        }

        /// <summary>Notes where an app's window was, for next time.</summary>
        public void Remember(SiteApp app, double left, double top, double width, double height, bool maximized)
        {
            app.Place = new[] { left, top, width, height };
            app.Maximized = maximized;
            Save();
        }

        /// <summary>Ids are "app-" and a number.</summary>
        public static bool ValidId(string id) => id != null && id.StartsWith("app-") && int.TryParse(id.Substring(4), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0;

        /// <summary>Only http and https pages can be apps.</summary>
        public static bool IsWebAddress(string url) =>
            Uri.TryCreate(url ?? string.Empty, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

        /// <summary>
        /// A name for a page's app: the part of its title that names the site ("Inbox (3) - me@gmail.com - Gmail" gives
        /// "Gmail"), else the site's own name from its address ("web.whatsapp.com" gives "Whatsapp").
        /// </summary>
        public static string SuggestName(string title, string url)
        {
            Uri.TryCreate(url ?? string.Empty, UriKind.Absolute, out var uri);
            var host = uri?.Host ?? string.Empty;
            var site = Blocking.Domains.Registrable(host);
            var label = site.Split('.')[0];
            // Counts of new messages at the start, like "(3) WhatsApp", aren't part of the name.
            var parts = Regex.Split(title ?? string.Empty, @"\s+[-–—|·•]\s+")
                .Select(p => Regex.Replace(p, @"^\(\d+\+?\)\s*", string.Empty).Trim())
                .Where(p => p.Length > 0 && !p.Contains("@"))
                .ToList();
            var named = parts.FirstOrDefault(p => label.Length > 1 && p.IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0 && p.Length <= 40);
            if (named != null) return named;
            if (parts.Count > 0 && parts[parts.Count - 1].Length <= 30) return parts[parts.Count - 1];
            if (label.Length > 0 && !System.Net.IPAddress.TryParse(host, out _)) return char.ToUpperInvariant(label[0]) + label.Substring(1);
            return host.Length > 0 ? host : "Site";
        }

        /// <summary>A shortcut's file name for an app's name (letters Windows doesn't allow in names left out).</summary>
        public static string ShortcutName(string name)
        {
            const string bad = "<>:\"/\\|?*"; // the letters Windows doesn't allow in names (and control characters)
            var clean = Regex.Replace(new string((name ?? string.Empty).Where(c => bad.IndexOf(c) < 0 && c >= ' ').ToArray()), @"\s+", " ").Trim().TrimEnd('.', ' ');
            if (clean.Length > 60) clean = clean.Substring(0, 60).Trim();
            return (clean.Length == 0 ? "Site" : clean) + ".lnk";
        }

        /// <summary>
        /// A shortcut file name in a folder that isn't taken yet ("WhatsApp.lnk", then "WhatsApp (2).lnk"), so another
        /// shortcut is never replaced.
        /// </summary>
        public static string FreeShortcutPath(string folder, string name)
        {
            var file = ShortcutName(name);
            var path = Path.Combine(folder, file);
            for (var n = 2; System.IO.File.Exists(path); n++)
                path = Path.Combine(folder, Path.GetFileNameWithoutExtension(file) + " (" + n + ").lnk");
            return path;
        }

        /// <summary>The place a window was, or null.</summary>
        private static double[] ParsePlace(string text)
        {
            var p = (text ?? string.Empty).Split(',');
            if (p.Length != 4) return null;
            var place = new double[4];
            for (var i = 0; i < 4; i++)
                if (!double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out place[i]) || double.IsNaN(place[i]) || double.IsInfinity(place[i])) return null;
            return place[2] >= 200 && place[3] >= 150 ? place : null;
        }

        private static string PlaceText(double[] place) =>
            place == null ? string.Empty : string.Join(",", place.Select(x => Math.Round(x).ToString(CultureInfo.InvariantCulture)));

        /// <summary>A text without tabs, line breaks or the shortcut separator.</summary>
        private static string Clean(string s) => (s ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Replace('|', ' ');
    }
}
