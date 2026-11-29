// Site permissions: what each site was allowed or blocked from using (the camera, the microphone, where you are,
// notifications...), as the engine keeps them for each room. This part is plain data: the names in everyday words, the
// sites in order and the permissions grouped by site. Views/SitePermissionsWindow.cs reads and changes them.
// lang.py: only Lang.T texts
using System;
using System.Collections.Generic;
using System.Linq;

namespace Kudubrowse.Core
{
    /// <summary>One thing a site was allowed or blocked from using.</summary>
    public sealed class SitePermission
    {
        /// <summary>The site, as the engine names it ("https://meet.example.com").</summary>
        public string Origin { get; set; } = string.Empty;
        /// <summary>What it is, by the engine's name for it ("Camera", "Geolocation"...).</summary>
        public string Kind { get; set; } = string.Empty;
        /// <summary>True when it's allowed, false when blocked.</summary>
        public bool Allowed { get; set; }
    }

    /// <summary>A site and what it may or may not use.</summary>
    public sealed class SitePermissionGroup
    {
        /// <summary>The site, as the engine names it.</summary>
        public string Origin { get; set; } = string.Empty;
        /// <summary>The site as shown ("meet.example.com").</summary>
        public string Site { get; set; } = string.Empty;
        /// <summary>True when the site's pages aren't sent securely (http).</summary>
        public bool NotSecure { get; set; }
        /// <summary>What it may or may not use, in the usual order.</summary>
        public List<SitePermission> Permissions { get; } = new List<SitePermission>();
    }

    public static class SitePermissions
    {
        /// <summary>The kinds in the order they're listed, with their names in everyday words.</summary>
        private static readonly (string Kind, string Name)[] Kinds =
        {
            ("Camera", "Camera"),
            ("Microphone", "Microphone"),
            ("Geolocation", "Your location"),
            ("Notifications", "Notifications"),
            ("ClipboardRead", "Reading what you copied"),
            ("MultipleAutomaticDownloads", "Downloading several files at once"),
            ("Autoplay", "Playing sound by itself"),
            ("FileReadWrite", "Files and folders on this PC"),
            ("LocalFonts", "Fonts on this PC"),
            ("WindowManagement", "Windows on all your screens"),
            ("MidiSystemExclusiveMessages", "Music devices (MIDI)"),
            ("OtherSensors", "Motion and light sensors")
        };

        /// <summary>What a kind is, in everyday words.</summary>
        public static string Name(string kind)
        {
            foreach (var k in Kinds)
                if (string.Equals(k.Kind, kind, StringComparison.OrdinalIgnoreCase)) return Lang.T(k.Name);
            return Lang.T("Something else");
        }

        /// <summary>Where a kind comes in the list (unknown ones last).</summary>
        public static int Order(string kind)
        {
            for (var i = 0; i < Kinds.Length; i++)
                if (string.Equals(Kinds[i].Kind, kind, StringComparison.OrdinalIgnoreCase)) return i;
            return Kinds.Length;
        }

        /// <summary>
        /// A site as shown: its host name, with the port when it isn't the usual one ("meet.example.com",
        /// "127.0.0.1:8080"). An origin that can't be read is shown as it is.
        /// </summary>
        public static string Site(string origin)
        {
            if (Uri.TryCreate((origin ?? string.Empty).Trim(), UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
                return uri.IsDefaultPort ? uri.Host : uri.Host + ":" + uri.Port;
            return (origin ?? string.Empty).Trim();
        }

        /// <summary>The origin in one way of writing it, so the same site isn't listed twice ("https://a.com/" and "https://a.com").</summary>
        public static string Normal(string origin)
        {
            if (Uri.TryCreate((origin ?? string.Empty).Trim(), UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
                return uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
            return (origin ?? string.Empty).Trim().TrimEnd('/').ToLowerInvariant();
        }

        /// <summary>
        /// The permissions grouped by site: sites in order of their name (the main name first, so www.example.com comes
        /// with example.com), and in each site the usual order. When <paramref name="onlySite"/> is given, only that site
        /// and the other names of the same site (mail.example.com with example.com) are kept.
        /// </summary>
        public static List<SitePermissionGroup> Group(IEnumerable<SitePermission> permissions, string onlySite = null)
        {
            var only = string.IsNullOrEmpty(onlySite) ? null : Blocking.Domains.Registrable(HostOf(onlySite));
            var groups = new Dictionary<string, SitePermissionGroup>(StringComparer.Ordinal);
            foreach (var p in permissions ?? Enumerable.Empty<SitePermission>())
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Origin)) continue;
                var key = Normal(p.Origin);
                if (only != null && !string.Equals(Blocking.Domains.Registrable(HostOf(key)), only, StringComparison.OrdinalIgnoreCase)) continue;
                if (!groups.TryGetValue(key, out var g))
                {
                    groups[key] = g = new SitePermissionGroup
                    {
                        Origin = p.Origin.Trim(),
                        Site = Site(p.Origin),
                        NotSecure = key.StartsWith("http://", StringComparison.Ordinal)
                    };
                }
                var same = g.Permissions.FirstOrDefault(x => string.Equals(x.Kind, p.Kind, StringComparison.OrdinalIgnoreCase));
                if (same != null) same.Allowed = p.Allowed; // the same thing twice: the last one counts
                else g.Permissions.Add(new SitePermission { Origin = g.Origin, Kind = p.Kind, Allowed = p.Allowed });
            }
            foreach (var g in groups.Values)
                g.Permissions.Sort((a, b) => Order(a.Kind) != Order(b.Kind) ? Order(a.Kind).CompareTo(Order(b.Kind)) : string.CompareOrdinal(a.Kind, b.Kind));
            return groups.Values
                .OrderBy(g => Blocking.Domains.Registrable(HostOf(g.Origin)), StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.Site.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? g.Site.Substring(4) : g.Site, StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.NotSecure)
                .ToList();
        }

        /// <summary>The host of an origin or address ("meet.example.com"), or the text itself when it's only a name.</summary>
        private static string HostOf(string text)
        {
            text = (text ?? string.Empty).Trim();
            if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)) return uri.Host;
            var colon = text.IndexOf(':');
            return colon > 0 ? text.Substring(0, colon) : text;
        }

        /// <summary>A line about one site: "Allowed: Camera, Microphone · Blocked: Your location".</summary>
        public static string Summary(SitePermissionGroup group)
        {
            var allowed = group.Permissions.Where(p => p.Allowed).Select(p => Name(p.Kind)).ToList();
            var blocked = group.Permissions.Where(p => !p.Allowed).Select(p => Name(p.Kind)).ToList();
            var parts = new List<string>();
            if (allowed.Count > 0) parts.Add(Lang.T("Allowed: {0}", string.Join(", ", allowed)));
            if (blocked.Count > 0) parts.Add(Lang.T("Blocked: {0}", string.Join(", ", blocked)));
            return string.Join(" · ", parts);
        }
    }
}
