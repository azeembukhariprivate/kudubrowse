// Chrome extensions: reading an extension's manifest (what it is, what it may do, in plain words), checking and unpacking
// a package from the Chrome Web Store (CRX3: the developer's signature must match the extension's id), unpacking safely,
// and the list of extensions added (extensions.txt). The engine runs them (Views/ExtensionsUi.cs).
// lang.py: only Lang.T texts
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Kudubrowse.Core
{
    /// <summary>A small JSON reader for extension manifests (which may hold comments): objects, lists, text, numbers, true/false/null.</summary>
    public static class MiniJson
    {
        /// <summary>Reads JSON: Dictionary&lt;string, object&gt;, List&lt;object&gt;, string, double, bool or null. Throws FormatException.</summary>
        public static object Parse(string text)
        {
            var i = 0;
            var value = Value(text ?? string.Empty, ref i, 0);
            Skip(text, ref i);
            if (i != text.Length) throw new FormatException("text after the end");
            return value;
        }

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length)
            {
                if (char.IsWhiteSpace(s[i]) || s[i] == '﻿') i++;
                else if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; }
                else if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '*')
                {
                    var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (end < 0) throw new FormatException("an unfinished comment");
                    i = end + 2;
                }
                else break;
            }
        }

        private static object Value(string s, ref int i, int depth)
        {
            if (depth > 64) throw new FormatException("too deep");
            Skip(s, ref i);
            if (i >= s.Length) throw new FormatException("the end came too soon");
            var c = s[i];
            if (c == '{')
            {
                i++;
                var d = new Dictionary<string, object>();
                Skip(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return d; }
                while (true)
                {
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != '"') throw new FormatException("a name was expected");
                    var key = Text(s, ref i);
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException(": was expected");
                    i++;
                    d[key] = Value(s, ref i, depth + 1);
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return d; }
                    throw new FormatException(", or } was expected");
                }
            }
            if (c == '[')
            {
                i++;
                var list = new List<object>();
                Skip(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return list; }
                while (true)
                {
                    list.Add(Value(s, ref i, depth + 1));
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return list; }
                    throw new FormatException(", or ] was expected");
                }
            }
            if (c == '"') return Text(s, ref i);
            if (Word(s, ref i, "true")) return true;
            if (Word(s, ref i, "false")) return false;
            if (Word(s, ref i, "null")) return null;
            var m = Regex.Match(s.Substring(i, Math.Min(40, s.Length - i)), @"^-?\d+(\.\d+)?([eE][+-]?\d+)?");
            if (!m.Success) throw new FormatException("a value was expected");
            i += m.Length;
            return double.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static bool Word(string s, ref int i, string w)
        {
            if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) return false;
            i += w.Length;
            return true;
        }

        private static string Text(string s, ref int i)
        {
            i++; // the opening "
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                var c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                var e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code)) throw new FormatException("a bad \\u");
                        sb.Append((char)code);
                        i += 4;
                        break;
                    default: sb.Append(e); break;
                }
            }
            throw new FormatException("an unfinished text");
        }
    }

    /// <summary>What an extension's manifest.json says about it.</summary>
    public sealed class ExtensionManifest
    {
        public string Name { get; private set; }
        public string Version { get; private set; }
        public string Description { get; private set; }
        public int ManifestVersion { get; private set; }
        /// <summary>The page its toolbar button would open (opened in a tab here), or null.</summary>
        public string Popup { get; private set; }
        /// <summary>Its options page, or null.</summary>
        public string Options { get; private set; }
        /// <summary>What it asks to use ("tabs", "cookies"...).</summary>
        public List<string> Permissions { get; private set; } = new List<string>();
        /// <summary>The sites it can read and change (match patterns).</summary>
        public List<string> Sites { get; private set; } = new List<string>();
        /// <summary>Its public key, when the manifest has one (it fixes the extension's id).</summary>
        public string Key { get; private set; }

        /// <summary>Reads a folder's manifest.json; null with what's wrong, in plain words.</summary>
        public static ExtensionManifest Read(string folder, out string problem)
        {
            problem = null;
            var path = Path.Combine(folder ?? string.Empty, "manifest.json");
            if (string.IsNullOrEmpty(folder) || !File.Exists(path))
            {
                problem = Lang.T("This folder has no manifest.json, so it isn't an unpacked extension.");
                return null;
            }
            Dictionary<string, object> m;
            try { m = MiniJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>; }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { m = null; }
            if (m == null)
            {
                problem = Lang.T("The extension's manifest.json can't be read.");
                return null;
            }
            var version = m.TryGetValue("manifest_version", out var mv) && mv is double dv ? (int)dv : 0;
            if (version != 2 && version != 3)
            {
                problem = Lang.T("Only extensions made for manifest version 2 or 3 can be added.");
                return null;
            }
            if (m.ContainsKey("theme"))
            {
                problem = Lang.T("Themes that change Chrome's own look can't be used in KUDUBROWSE.");
                return null;
            }
            var messages = Messages(folder, Str(m, "default_locale"));
            var x = new ExtensionManifest
            {
                ManifestVersion = version,
                Name = Localized(Str(m, "name"), messages),
                Version = Str(m, "version") ?? string.Empty,
                Description = Localized(Str(m, "description"), messages) ?? string.Empty,
                Key = Str(m, "key"),
                Options = Str(Obj(m, "options_ui"), "page") ?? Str(m, "options_page"),
                Popup = Str(Obj(m, "action"), "default_popup") ?? Str(Obj(m, "browser_action"), "default_popup") ?? Str(Obj(m, "page_action"), "default_popup")
            };
            if (string.IsNullOrWhiteSpace(x.Name))
            {
                problem = Lang.T("The extension's manifest.json can't be read.");
                return null;
            }
            foreach (var p in Strings(m, "permissions"))
            {
                if (p.Contains("://") || p == "<all_urls>") x.Sites.Add(p);
                else x.Permissions.Add(p);
            }
            x.Sites.AddRange(Strings(m, "host_permissions"));
            if (m.TryGetValue("content_scripts", out var cs) && cs is List<object> scripts)
                foreach (var script in scripts.OfType<Dictionary<string, object>>())
                    x.Sites.AddRange(Strings(script, "matches"));
            x.Sites = x.Sites.Distinct().ToList();
            x.Permissions = x.Permissions.Distinct().ToList();
            return x;
        }

        private static Dictionary<string, object> Obj(Dictionary<string, object> m, string key) =>
            m != null && m.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;

        private static string Str(Dictionary<string, object> m, string key) =>
            m != null && m.TryGetValue(key, out var v) && v is string s && s.Length > 0 ? s : null;

        private static IEnumerable<string> Strings(Dictionary<string, object> m, string key) =>
            m != null && m.TryGetValue(key, out var v) && v is List<object> list ? list.OfType<string>() : Enumerable.Empty<string>();

        /// <summary>The extension's own words for "__MSG_name__" texts, from its default language (else English).</summary>
        private static Dictionary<string, string> Messages(string folder, string locale)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var code in new[] { locale, "en", "en_US" }.Where(c => !string.IsNullOrEmpty(c) && Regex.IsMatch(c, @"^[A-Za-z_-]{2,10}$")))
            {
                var file = Path.Combine(folder, "_locales", code, "messages.json");
                if (!File.Exists(file)) continue;
                try
                {
                    if (MiniJson.Parse(File.ReadAllText(file, Encoding.UTF8)) is Dictionary<string, object> all)
                        foreach (var kv in all)
                            if (kv.Value is Dictionary<string, object> entry && entry.TryGetValue("message", out var msg) && msg is string text && !d.ContainsKey(kv.Key))
                                d[kv.Key] = text;
                }
                catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { }
            }
            return d;
        }

        private static string Localized(string text, Dictionary<string, string> messages)
        {
            if (text == null) return null;
            var m = Regex.Match(text, @"^__MSG_(\w+)__$");
            return m.Success ? messages.TryGetValue(m.Groups[1].Value, out var t) ? t : null : text;
        }

        /// <summary>True when it can read and change every site.</summary>
        public bool AllSites => Sites.Any(p => p == "<all_urls>" || Regex.IsMatch(p, @"^(\*|https?|wss?|file)://\*/"));

        /// <summary>The sites it can read and change, by name ("example.com").</summary>
        public List<string> SiteNames() =>
            Sites.Select(p => Regex.Match(p, @"^[a-z*]+://(\*\.)?([^/:]+)")).Where(m => m.Success && m.Groups[2].Value != "*")
                .Select(m => m.Groups[2].Value).Distinct().ToList();

        /// <summary>What it may do, in plain words, the most far-reaching first.</summary>
        public List<string> Powers()
        {
            var list = new List<string>();
            if (AllSites) list.Add(Lang.T("Read and change everything on every site you visit"));
            else
            {
                var names = SiteNames();
                if (names.Count > 0)
                    list.Add(Lang.T("Read and change what's on these sites: {0}", string.Join(", ", names.Take(6)) + (names.Count > 6 ? ", …" : string.Empty)));
            }
            var has = new HashSet<string>(Permissions);
            if (has.Contains("debugger")) list.Add(Lang.T("Take full control of pages, as a developer tool does"));
            if (has.Contains("nativeMessaging")) list.Add(Lang.T("Talk to programs installed on this PC"));
            if (has.Contains("proxy")) list.Add(Lang.T("Send your browsing through another server"));
            if (has.Contains("cookies")) list.Add(Lang.T("Read and change sites' cookies, which keep you signed in"));
            if (has.Contains("history")) list.Add(Lang.T("Read and change your history"));
            if (has.Contains("webNavigation") || has.Contains("tabs")) list.Add(Lang.T("See the addresses of the pages you open"));
            if (has.Contains("webRequest") || has.Contains("declarativeNetRequest") || has.Contains("declarativeNetRequestWithHostAccess"))
                list.Add(Lang.T("See or block what pages load"));
            if (has.Contains("clipboardRead")) list.Add(Lang.T("Read what you copy"));
            if (has.Contains("downloads")) list.Add(Lang.T("Manage your downloads"));
            if (has.Contains("management")) list.Add(Lang.T("See and turn off your other extensions"));
            if (has.Contains("privacy")) list.Add(Lang.T("Change privacy settings"));
            if (has.Contains("geolocation")) list.Add(Lang.T("Know where you are, when you allow it"));
            if (has.Contains("notifications")) list.Add(Lang.T("Show notifications"));
            if (list.Count == 0) list.Add(Lang.T("Nothing on the sites you visit: it only has its own pages"));
            return list;
        }
    }

    /// <summary>Chrome Web Store packages (CRX3): checked, then their ZIP part taken out.</summary>
    public static class Crx
    {
        /// <summary>An extension id: 32 letters a to p, from the first 16 bytes of the SHA-256 of its public key.</summary>
        public static string IdOf(byte[] first16) => new string(first16.Take(16).SelectMany(b => new[] { (char)('a' + (b >> 4)), (char)('a' + (b & 15)) }).ToArray());

        /// <summary>The id an extension with this public key (DER, as in a manifest's "key") has.</summary>
        public static string IdOfKey(byte[] publicKey)
        {
            using (var sha = SHA256.Create()) return IdOf(sha.ComputeHash(publicKey));
        }

        /// <summary>
        /// Checks a package and gives its ZIP part: it must be CRX3, say it's the extension asked for, and be signed with
        /// the key that id comes from. Null with what's wrong otherwise. <paramref name="publicKey"/> is that key (DER).
        /// </summary>
        public static byte[] Unpack(byte[] crx, string expectedId, out byte[] publicKey, out string problem)
        {
            publicKey = null;
            problem = Lang.T("The download isn't a Chrome extension.");
            if (crx == null || crx.Length < 12 || Encoding.ASCII.GetString(crx, 0, 4) != "Cr24") return null;
            if (BitConverter.ToUInt32(crx, 4) != 3)
            {
                problem = Lang.T("The extension comes in an older kind of package that can't be checked.");
                return null;
            }
            var headerLength = BitConverter.ToUInt32(crx, 8);
            if (headerLength > (uint)(crx.Length - 12)) return null;
            var header = new ArraySegment<byte>(crx, 12, (int)headerLength);
            var archiveAt = 12 + (int)headerLength;
            var proofs = new List<(byte[] Key, byte[] Signature)>();
            byte[] signedData = null;
            try
            {
                foreach (var (field, value) in Proto(header))
                {
                    if (field == 2)
                    {
                        byte[] key = null, sig = null;
                        foreach (var (f, v) in Proto(new ArraySegment<byte>(value)))
                        {
                            if (f == 1) key = v;
                            else if (f == 2) sig = v;
                        }
                        if (key != null && sig != null) proofs.Add((key, sig));
                    }
                    else if (field == 10000) signedData = value;
                }
            }
            catch (FormatException) { return null; }
            if (signedData == null) return null;
            byte[] crxId = null;
            try
            {
                foreach (var (f, v) in Proto(new ArraySegment<byte>(signedData)))
                    if (f == 1) crxId = v;
            }
            catch (FormatException) { return null; }
            problem = Lang.T("The extension's signature doesn't match, so it wasn't added.");
            if (crxId == null || crxId.Length != 16 || IdOf(crxId) != expectedId) return null;
            var signed = Encoding.ASCII.GetBytes("CRX3 SignedData\0").Concat(BitConverter.GetBytes(signedData.Length)).Concat(signedData)
                .Concat(new ArraySegment<byte>(crx, archiveAt, crx.Length - archiveAt)).ToArray();
            foreach (var (key, signature) in proofs)
            {
                if (IdOfKey(key) != expectedId) continue; // the store's own key signs too; the developer's is the one the id comes from
                if (!VerifyRsa(key, signed, signature)) return null;
                publicKey = key;
                problem = null;
                return crx.Skip(archiveAt).ToArray();
            }
            return null;
        }

        /// <summary>The fields of a protobuf message that are bytes (wire type 2); other kinds are stepped over.</summary>
        private static IEnumerable<(int Field, byte[] Value)> Proto(ArraySegment<byte> data)
        {
            var list = new List<(int, byte[])>();
            var i = data.Offset;
            var end = data.Offset + data.Count;
            while (i < end)
            {
                var tag = Varint(data.Array, ref i, end);
                var field = (int)(tag >> 3);
                switch (tag & 7)
                {
                    case 0: Varint(data.Array, ref i, end); break;
                    case 1: i += 8; break;
                    case 5: i += 4; break;
                    case 2:
                        var length = Varint(data.Array, ref i, end);
                        if (length > (ulong)(end - i)) throw new FormatException("too long");
                        list.Add((field, data.Array.Skip(i).Take((int)length).ToArray()));
                        i += (int)length;
                        break;
                    default: throw new FormatException("an unknown kind");
                }
                if (i > end) throw new FormatException("cut short");
            }
            return list;
        }

        private static ulong Varint(byte[] b, ref int i, int end)
        {
            ulong v = 0;
            for (var shift = 0; shift < 64; shift += 7)
            {
                if (i >= end) throw new FormatException("cut short");
                var x = b[i++];
                v |= (ulong)(x & 0x7F) << shift;
                if ((x & 0x80) == 0) return v;
            }
            throw new FormatException("too long");
        }

        /// <summary>Checks an RSA PKCS#1 v1.5 SHA-256 signature with a public key given as SubjectPublicKeyInfo (DER).</summary>
        public static bool VerifyRsa(byte[] publicKeyInfo, byte[] data, byte[] signature)
        {
            var p = RsaKey(publicKeyInfo);
            if (p == null) return false;
            try
            {
                using (var rsa = RSA.Create())
                {
                    rsa.ImportParameters(p.Value);
                    return rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
            }
            catch (CryptographicException) { return false; }
        }

        /// <summary>The modulus and exponent from a SubjectPublicKeyInfo holding an RSA key, or null.</summary>
        private static RSAParameters? RsaKey(byte[] der)
        {
            try
            {
                var i = 0;
                Expect(der, ref i, 0x30); // SubjectPublicKeyInfo
                Length(der, ref i);
                Expect(der, ref i, 0x30); // AlgorithmIdentifier
                var algLength = Length(der, ref i);
                var alg = der.Skip(i).Take(algLength).ToArray();
                // 1.2.840.113549.1.1.1 (rsaEncryption)
                var rsaOid = new byte[] { 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01 };
                if (alg.Length < rsaOid.Length || !alg.Take(rsaOid.Length).SequenceEqual(rsaOid)) return null;
                i += algLength;
                Expect(der, ref i, 0x03); // BIT STRING
                Length(der, ref i);
                if (der[i++] != 0) return null; // no unused bits
                Expect(der, ref i, 0x30); // RSAPublicKey
                Length(der, ref i);
                var modulus = Integer(der, ref i);
                var exponent = Integer(der, ref i);
                return new RSAParameters { Modulus = modulus, Exponent = exponent };
            }
            catch (Exception ex) when (ex is FormatException || ex is IndexOutOfRangeException) { return null; }
        }

        private static void Expect(byte[] d, ref int i, byte tag)
        {
            if (d[i++] != tag) throw new FormatException("an unexpected part");
        }

        private static int Length(byte[] d, ref int i)
        {
            int b = d[i++];
            if (b < 0x80) return b;
            var count = b & 0x7F;
            if (count < 1 || count > 3) throw new FormatException("a bad length");
            var length = 0;
            for (var k = 0; k < count; k++) length = (length << 8) | d[i++];
            if (length > d.Length - i) throw new FormatException("too long");
            return length;
        }

        private static byte[] Integer(byte[] d, ref int i)
        {
            Expect(d, ref i, 0x02);
            var length = Length(d, ref i);
            var value = d.Skip(i).Take(length).SkipWhile((b, k) => b == 0 && k < length - 1).ToArray();
            i += length;
            return value;
        }
    }

    /// <summary>The Chrome Web Store: extension ids from its addresses, and where its packages are downloaded.</summary>
    public static class ExtensionStore
    {
        /// <summary>The extension id in a store address (or an id on its own), or null.</summary>
        public static string IdFrom(string text)
        {
            var m = Regex.Match((text ?? string.Empty).Trim(), @"(?<![a-z])([a-p]{32})(?![a-z])");
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>Where Chrome downloads an extension's package from (Google's update service).</summary>
        public static string DownloadUrl(string id, string engineVersion)
        {
            var version = Regex.IsMatch(engineVersion ?? string.Empty, @"^\d+(\.\d+){0,3}$") ? engineVersion : "130.0.0.0";
            return "https://clients2.google.com/service/update2/crx?response=redirect&prodversion=" + version +
                   "&acceptformat=crx3&x=id%3D" + id + "%26uc";
        }

        /// <summary>The store page of an extension.</summary>
        public static string PageUrl(string id) => "https://chromewebstore.google.com/detail/" + id;

        /// <summary>The largest package downloaded.</summary>
        public const int MostBytes = 150 * 1024 * 1024;
    }

    /// <summary>Unpacking and copying extensions' files.</summary>
    public static class ExtensionFiles
    {
        /// <summary>All of an extension's files together may be this big at most.</summary>
        public const long MostBytes = 300L * 1024 * 1024;

        /// <summary>
        /// Unpacks a ZIP into an empty folder. Names that would land outside it, or too much in all, stop it (false; the
        /// folder is then removed).
        /// </summary>
        public static bool Unzip(byte[] zip, string folder)
        {
            var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            try
            {
                Directory.CreateDirectory(root);
                long total = 0;
                using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
                {
                    if (archive.Entries.Count > 20000) throw new InvalidDataException("too many files");
                    foreach (var entry in archive.Entries)
                    {
                        var name = entry.FullName.Replace('\\', '/');
                        if (name.Length == 0 || name.StartsWith("/") || name.Contains(":") || name.Split('/').Any(p => p == ".." )) throw new InvalidDataException("a name outside the folder");
                        var path = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
                        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("a name outside the folder");
                        if (name.EndsWith("/"))
                        {
                            Directory.CreateDirectory(path);
                            continue;
                        }
                        total += entry.Length;
                        if (total > MostBytes) throw new InvalidDataException("too big");
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using (var from = entry.Open())
                        using (var to = File.Create(path))
                        {
                            var buffer = new byte[81920];
                            long written = 0;
                            int n;
                            while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                written += n;
                                if (written > entry.Length || written > MostBytes) throw new InvalidDataException("bigger than it said");
                                to.Write(buffer, 0, n);
                            }
                        }
                    }
                }
                return true;
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException)
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, true); }
                catch (Exception del) when (del is IOException || del is UnauthorizedAccessException) { }
                return false;
            }
        }

        /// <summary>Copies an extension's folder (links inside are left out; too much in all stops it: false).</summary>
        public static bool CopyFolder(string from, string to)
        {
            long total = 0;
            bool Copy(DirectoryInfo source, string target)
            {
                Directory.CreateDirectory(target);
                foreach (var f in source.GetFiles())
                {
                    if ((f.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    total += f.Length;
                    if (total > MostBytes) return false;
                    f.CopyTo(Path.Combine(target, f.Name), true);
                }
                foreach (var d in source.GetDirectories())
                {
                    if ((d.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (!Copy(d, Path.Combine(target, d.Name))) return false;
                }
                return true;
            }
            try
            {
                if (Copy(new DirectoryInfo(from), to)) return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            try { if (Directory.Exists(to)) Directory.Delete(to, true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return false;
        }

        /// <summary>
        /// Puts the store's public key in an unpacked package's manifest when it has none, so the extension keeps its store
        /// id (some extensions need it).
        /// </summary>
        public static void AddKey(string folder, byte[] publicKey)
        {
            var path = Path.Combine(folder, "manifest.json");
            var text = File.ReadAllText(path, Encoding.UTF8);
            if (MiniJson.Parse(text) is Dictionary<string, object> m && m.ContainsKey("key")) return;
            var at = text.IndexOf('{');
            if (at < 0) return;
            text = text.Substring(0, at + 1) + "\n  \"key\": \"" + Convert.ToBase64String(publicKey) + "\"," + text.Substring(at + 1);
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
    }

    /// <summary>An extension added to the browser.</summary>
    public sealed class AddedExtension
    {
        /// <summary>Its own key in the list: the store id, or "folder-N" for one added from a folder.</summary>
        public string Key { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        /// <summary>The folder its files are in (inside KUDUBROWSE's Extensions folder).</summary>
        public string Folder { get; set; }
        /// <summary>True when it's on.</summary>
        public bool On { get; set; } = true;
        /// <summary>The id the engine gave it (for its pages), once added there.</summary>
        public string EngineId { get; set; }
        /// <summary>True when it came from the Chrome Web Store.</summary>
        public bool FromStore => Key != null && Regex.IsMatch(Key, "^[a-p]{32}$");
    }

    /// <summary>The extensions added, kept in extensions.txt.</summary>
    public sealed class ExtensionList
    {
        private readonly List<AddedExtension> _items = new List<AddedExtension>();
        /// <summary>Where they're kept.</summary>
        public string File { get; }
        /// <summary>Added, changed or removed.</summary>
        public event Action Changed;

        private ExtensionList(string file)
        {
            File = file;
        }

        /// <summary>Every extension, in the order added.</summary>
        public IReadOnlyList<AddedExtension> All => _items;
        /// <summary>True once extensions were ever used (so the engine's own list is still checked when this one is empty).</summary>
        public bool EverUsed => System.IO.File.Exists(File);

        public AddedExtension Find(string key) => _items.FirstOrDefault(e => e.Key == key);

        /// <summary>Reads the list (a line each: key, name, version, folder, on, engine id).</summary>
        public static ExtensionList Load(string file)
        {
            var list = new ExtensionList(file);
            try
            {
                if (System.IO.File.Exists(file))
                    foreach (var line in System.IO.File.ReadAllLines(file, Encoding.UTF8))
                    {
                        var p = line.Split('\t');
                        if (p.Length < 5 || !ValidKey(p[0]) || list.Find(p[0]) != null || p[3].Length == 0) continue;
                        list._items.Add(new AddedExtension { Key = p[0], Name = p[1], Version = p[2], Folder = p[3], On = p[4] != "0", EngineId = p.Length > 5 && p[5].Length > 0 ? p[5] : null });
                    }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return list;
        }

        /// <summary>Keeps the list.</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File));
                System.IO.File.WriteAllLines(File, _items.Select(e => string.Join("\t", e.Key, Clean(e.Name), Clean(e.Version), e.Folder, e.On ? "1" : "0", e.EngineId ?? string.Empty)), Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            Changed?.Invoke();
        }

        /// <summary>Adds an extension, or puts it in place of the one with the same key (a newer version).</summary>
        public AddedExtension Put(AddedExtension e)
        {
            var at = _items.FindIndex(x => x.Key == e.Key);
            if (at >= 0) _items[at] = e;
            else _items.Add(e);
            Save();
            return e;
        }

        /// <summary>Takes an extension off the list.</summary>
        public bool Remove(AddedExtension e)
        {
            if (!_items.Remove(e)) return false;
            Save();
            return true;
        }

        /// <summary>A key for an extension added from a folder.</summary>
        public string NewFolderKey()
        {
            var n = 1;
            while (Find("folder-" + n) != null) n++;
            return "folder-" + n;
        }

        /// <summary>Keys are store ids or "folder-N".</summary>
        public static bool ValidKey(string key) =>
            key != null && (Regex.IsMatch(key, "^[a-p]{32}$") || Regex.IsMatch(key, "^folder-[1-9][0-9]{0,5}$"));

        private static string Clean(string s) => (s ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}
