// The tests for Chrome extensions: the manifest reader (and what an extension may do, in plain words), Chrome Web Store
// packages (a real CRX3 made here and signed with a made-up developer key: checked, refused when changed or for another
// id), safe unpacking, the store's addresses and the list of extensions.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Kudubrowse.Core;

namespace Kudubrowse.Tests
{
    public static class ExtensionTests
    {
        /// <summary>Runs these tests.</summary>
        public static void Run(Action<string, Action> test)
        {
            test("Extensions: manifests read (with comments and the extension's own words), and what they may do in plain words", Manifests);
            test("Extensions: Chrome Web Store packages are checked against the extension's id and signature", Packages);
            test("Extensions: unpacking never writes outside the folder; store addresses; the list kept", FilesAndList);
        }

        private static void Equal<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: expected \"{expected}\", got \"{actual}\"");
        }

        private static void Check(bool condition, string what)
        {
            if (!condition) throw new Exception(what);
        }

        private static string TempFolder()
        {
            var dir = Path.Combine(Path.GetTempPath(), "kudubrowse-ext-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void Manifests()
        {
            var json = (Dictionary<string, object>)MiniJson.Parse("{ // a comment\n \"a\": [1, 2.5, -3e2, true, false, null], /* another */ \"b\": \"x\\\"y\\u00e9\\n\", \"c\": {} }");
            Equal(3, ((List<object>)json["a"]).OfType<double>().Count(), "numbers");
            Equal(-300.0, ((List<object>)json["a"])[2], "a number with a power");
            Equal("x\"y\u00e9\n", json["b"], "escapes");
            foreach (var bad in new[] { "{", "{\"a\" 1}", "[1,]x", "\"open", "{\"a\":1} 2", "/* open" })
            {
                var threw = false;
                try { MiniJson.Parse(bad); }
                catch (FormatException) { threw = true; }
                Check(threw, "not JSON: " + bad);
            }

            var dir = TempFolder();
            try
            {
                Equal(null, ExtensionManifest.Read(dir, out var problem), "no manifest");
                Check(problem.Contains("manifest.json"), "said so");
                File.WriteAllText(Path.Combine(dir, "manifest.json"), @"{
                    // made for the tests
                    ""manifest_version"": 3, ""name"": ""__MSG_appName__"", ""version"": ""2.1.0"",
                    ""description"": ""__MSG_appDesc__"", ""default_locale"": ""fr"",
                    ""permissions"": [""storage"", ""tabs"", ""cookies""],
                    ""host_permissions"": [""https://*.example.com/*""],
                    ""content_scripts"": [{ ""matches"": [""https://mail.example.org/*"", ""https://*.example.com/*""], ""js"": [""a.js""] }],
                    ""action"": { ""default_popup"": ""popup.html"" },
                    ""options_ui"": { ""page"": ""options.html"" }
                }");
                Directory.CreateDirectory(Path.Combine(dir, "_locales", "fr"));
                File.WriteAllText(Path.Combine(dir, "_locales", "fr", "messages.json"), "{ \"APPNAME\": { \"message\": \"Lecteur\" }, \"appDesc\": { \"message\": \"Lit les pages\" } }");
                var m = ExtensionManifest.Read(dir, out problem);
                Check(m != null, "read: " + problem);
                Equal("Lecteur", m.Name, "its name in its own words (names are matched in any case)");
                Equal("Lit les pages", m.Description, "its description");
                Equal("2.1.0", m.Version, "its version");
                Equal("popup.html", m.Popup, "its button's page");
                Equal("options.html", m.Options, "its options page");
                Check(!m.AllSites, "not every site");
                Equal("example.com, mail.example.org", string.Join(", ", m.SiteNames()), "its sites by name");
                var powers = m.Powers();
                Check(powers[0].Contains("example.com") && powers.Any(p => p.Contains("cookies")) && powers.Any(p => p.Contains("addresses")), "what it may do: " + string.Join(" | ", powers));
                Check(!powers.Any(p => p.Contains("storage")), "keeping its own things isn't worth saying");

                File.WriteAllText(Path.Combine(dir, "manifest.json"), "{\"manifest_version\": 2, \"name\": \"Everywhere\", \"version\": \"1\", \"permissions\": [\"<all_urls>\", \"nativeMessaging\"]}");
                m = ExtensionManifest.Read(dir, out _);
                Check(m.AllSites && m.Powers()[0].Contains("every site") && m.Powers().Any(p => p.Contains("programs")), "every site, and programs on the PC");
                File.WriteAllText(Path.Combine(dir, "manifest.json"), "{\"manifest_version\": 3, \"name\": \"Quiet\", \"version\": \"1\"}");
                Check(ExtensionManifest.Read(dir, out _).Powers().Single().Contains("own pages"), "nothing on sites");
                File.WriteAllText(Path.Combine(dir, "manifest.json"), "{\"manifest_version\": 1, \"name\": \"Old\", \"version\": \"1\"}");
                Equal(null, ExtensionManifest.Read(dir, out _), "manifest version 1");
                File.WriteAllText(Path.Combine(dir, "manifest.json"), "{\"manifest_version\": 3, \"name\": \"Dark look\", \"version\": \"1\", \"theme\": {}}");
                Equal(null, ExtensionManifest.Read(dir, out _), "a theme");
                File.WriteAllText(Path.Combine(dir, "manifest.json"), "{\"manifest_version\": 3, \"version\": \"1\"}");
                Equal(null, ExtensionManifest.Read(dir, out _), "no name");
                File.WriteAllText(Path.Combine(dir, "manifest.json"), "not json");
                Equal(null, ExtensionManifest.Read(dir, out _), "not JSON");
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        // ================================================================ a CRX3, made as Chrome Web Store makes them

        private static byte[] Varint(ulong v)
        {
            var list = new List<byte>();
            do
            {
                var b = (byte)(v & 0x7F);
                v >>= 7;
                if (v != 0) b |= 0x80;
                list.Add(b);
            } while (v != 0);
            return list.ToArray();
        }

        private static byte[] Field(int number, byte[] value) =>
            Varint((ulong)(number << 3 | 2)).Concat(Varint((ulong)value.Length)).Concat(value).ToArray();

        private static byte[] Zip(params (string Name, string Text)[] files)
        {
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                    foreach (var (name, text) in files)
                        using (var w = new StreamWriter(zip.CreateEntry(name).Open())) w.Write(text);
                return ms.ToArray();
            }
        }

        /// <summary>A CRX3 for an archive, signed by the developer's key (its id) and by another key, as the store does.</summary>
        private static byte[] MakeCrx(RSA developer, RSA store, byte[] archive, byte[] claimedId = null)
        {
            var devKey = developer.ExportSubjectPublicKeyInfo();
            var crxId = claimedId ?? SHA256.HashData(devKey).Take(16).ToArray();
            var signedData = Field(1, crxId);
            var signed = Encoding.ASCII.GetBytes("CRX3 SignedData\0").Concat(BitConverter.GetBytes(signedData.Length)).Concat(signedData).Concat(archive).ToArray();
            byte[] Proof(RSA key) => Field(2, Field(1, key.ExportSubjectPublicKeyInfo()).Concat(Field(2, key.SignData(signed, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))).ToArray());
            var header = Proof(store).Concat(Proof(developer)).Concat(Field(10000, signedData)).ToArray();
            return Encoding.ASCII.GetBytes("Cr24").Concat(BitConverter.GetBytes(3u)).Concat(BitConverter.GetBytes((uint)header.Length)).Concat(header).Concat(archive).ToArray();
        }

        private static void Packages()
        {
            using (var developer = RSA.Create(2048))
            using (var store = RSA.Create(2048))
            using (var stranger = RSA.Create(2048))
            {
                var id = Crx.IdOfKey(developer.ExportSubjectPublicKeyInfo());
                Check(id.Length == 32 && id.All(c => c >= 'a' && c <= 'p'), "an id is 32 letters a to p: " + id);
                Equal("abcdefghijklmnopabcdefghijklmnop", Crx.IdOf(new byte[] { 0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF, 0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF }), "letters from the bytes");
                var archive = Zip(("manifest.json", "{\"manifest_version\": 3, \"name\": \"Packed\", \"version\": \"1.0\"}"));
                var crx = MakeCrx(developer, store, archive);

                var zip = Crx.Unpack(crx, id, out var key, out var problem);
                Check(zip != null && zip.SequenceEqual(archive), "checked and taken out: " + problem);
                Check(key.SequenceEqual(developer.ExportSubjectPublicKeyInfo()), "the developer's key given");

                Equal(null, Crx.Unpack(crx, Crx.IdOfKey(stranger.ExportSubjectPublicKeyInfo()), out _, out problem), "asked for another extension");
                Check(problem.Contains("signature"), "said so: " + problem);
                var changed = (byte[])crx.Clone();
                changed[changed.Length - 5] ^= 1;
                Equal(null, Crx.Unpack(changed, id, out _, out _), "a changed byte in the files");
                // Someone signs their own files and claims the extension's id: their key doesn't give that id.
                Equal(null, Crx.Unpack(MakeCrx(stranger, store, archive, Convert.FromHexString(Hex(id))), id, out _, out _), "another key claiming the id");
                // ...and a signature by the right key over other files fails.
                var swapped = MakeCrx(developer, store, archive).Take(crx.Length - archive.Length).Concat(Zip(("manifest.json", "{\"name\":\"evil\"}"))).ToArray();
                Equal(null, Crx.Unpack(swapped, id, out _, out _), "files swapped after signing");
                Equal(null, Crx.Unpack(Encoding.ASCII.GetBytes("<html>not found</html>"), id, out _, out problem), "a web page");
                Check(problem.Contains("isn't a Chrome extension"), "said so");
                var crx2 = (byte[])crx.Clone();
                BitConverter.GetBytes(2u).CopyTo(crx2, 4);
                Equal(null, Crx.Unpack(crx2, id, out _, out problem), "the older kind");
                Check(problem.Contains("older"), "said so");
                Equal(null, Crx.Unpack(crx.Take(40).ToArray(), id, out _, out _), "cut short");

                // The key put in the manifest keeps the store's id when it's loaded from a folder.
                var dir = TempFolder();
                try
                {
                    Check(ExtensionFiles.Unzip(zip, Path.Combine(dir, "x")), "unpacked");
                    ExtensionFiles.AddKey(Path.Combine(dir, "x"), key);
                    var m = ExtensionManifest.Read(Path.Combine(dir, "x"), out _);
                    Equal("Packed", m.Name, "still readable");
                    Equal(id, Crx.IdOfKey(Convert.FromBase64String(m.Key)), "the key gives the store's id");
                    ExtensionFiles.AddKey(Path.Combine(dir, "x"), new byte[] { 1, 2, 3 });
                    Equal(m.Key, ExtensionManifest.Read(Path.Combine(dir, "x"), out _).Key, "a key already there is kept");
                }
                finally
                {
                    Directory.Delete(dir, true);
                }
            }
        }

        /// <summary>The bytes an id stands for, as hex.</summary>
        private static string Hex(string id) => new string(id.Select(c => "0123456789abcdef"[c - 'a']).ToArray());

        private static void FilesAndList()
        {
            var dir = TempFolder();
            try
            {
                var ok = Path.Combine(dir, "ok");
                Check(ExtensionFiles.Unzip(Zip(("manifest.json", "{}"), ("js/a.js", "1;")), ok), "unpacked");
                Check(File.Exists(Path.Combine(ok, "js", "a.js")), "a file in a folder");
                foreach (var bad in new[] { "../evil.txt", "js/../../evil.txt", "C:/evil.txt", "/evil.txt" })
                {
                    var target = Path.Combine(dir, "bad");
                    Check(!ExtensionFiles.Unzip(Zip(("manifest.json", "{}"), (bad, "x")), target), "refused: " + bad);
                    Check(!Directory.Exists(target) && !File.Exists(Path.Combine(dir, "evil.txt")), "nothing left: " + bad);
                }
                Check(!ExtensionFiles.Unzip(Encoding.ASCII.GetBytes("not a zip"), Path.Combine(dir, "nz")), "not a ZIP");

                var copy = Path.Combine(dir, "copy");
                Check(ExtensionFiles.CopyFolder(ok, copy) && File.Exists(Path.Combine(copy, "js", "a.js")), "copied");
            }
            finally
            {
                Directory.Delete(dir, true);
            }

            Equal("cjpalhdlnbpafiamejdnhcphjbkeiagm", ExtensionStore.IdFrom("https://chromewebstore.google.com/detail/ublock-origin/cjpalhdlnbpafiamejdnhcphjbkeiagm?hl=en"), "the new store's address");
            Equal("eimadpbcbfnmbkopoojfekhnkhdbieeh", ExtensionStore.IdFrom("https://chrome.google.com/webstore/detail/dark-reader/eimadpbcbfnmbkopoojfekhnkhdbieeh"), "the old store's address");
            Equal("eimadpbcbfnmbkopoojfekhnkhdbieeh", ExtensionStore.IdFrom("  eimadpbcbfnmbkopoojfekhnkhdbieeh "), "an id on its own");
            Equal(null, ExtensionStore.IdFrom("https://example.com/eimadpbcbfnmbkopoojfekhnkhdbieehx"), "33 letters isn't an id");
            Equal(null, ExtensionStore.IdFrom("hello"), "not an address");
            var url = ExtensionStore.DownloadUrl("eimadpbcbfnmbkopoojfekhnkhdbieeh", "131.0.2903.70");
            Check(url.StartsWith("https://clients2.google.com/") && url.Contains("prodversion=131.0.2903.70") && url.Contains("id%3Deimadpbcbfnmbkopoojfekhnkhdbieeh"), "where it's downloaded: " + url);
            Check(ExtensionStore.DownloadUrl("eimadpbcbfnmbkopoojfekhnkhdbieeh", "x&y=1").Contains("prodversion=130.0.0.0"), "an odd version isn't put in the address");

            var listDir = TempFolder();
            try
            {
                var file = Path.Combine(listDir, "extensions.txt");
                var list = ExtensionList.Load(file);
                Check(!list.EverUsed && list.All.Count == 0, "none at first");
                Equal("folder-1", list.NewFolderKey(), "the first folder key");
                list.Put(new AddedExtension { Key = "folder-1", Name = "Mine\tnow", Version = "1", Folder = @"C:\x\folder-1" });
                list.Put(new AddedExtension { Key = "eimadpbcbfnmbkopoojfekhnkhdbieeh", Name = "Dark", Version = "4.9", Folder = @"C:\x\dark", On = false, EngineId = "abc" });
                list.Put(new AddedExtension { Key = "eimadpbcbfnmbkopoojfekhnkhdbieeh", Name = "Dark", Version = "5.0", Folder = @"C:\x\dark2", On = false, EngineId = "abc" });
                Equal("folder-2", list.NewFolderKey(), "the next folder key");
                var again = ExtensionList.Load(file);
                Check(again.EverUsed && again.All.Count == 2, "two kept (a newer version takes the older one's place)");
                Equal("Mine now", again.Find("folder-1").Name, "no tabs in names");
                var dark = again.Find("eimadpbcbfnmbkopoojfekhnkhdbieeh");
                Check(dark.Version == "5.0" && !dark.On && dark.EngineId == "abc" && dark.FromStore, "the newer version, off, with its engine id");
                Check(!again.Find("folder-1").FromStore && again.Find("folder-1").On, "from a folder, on");
                File.AppendAllText(file, "../evil\tx\t1\tC:\\x\t1\n");
                Equal(2, ExtensionList.Load(file).All.Count, "a bad key is left out");
                again.Remove(dark);
                Equal(1, ExtensionList.Load(file).All.Count, "removed");
            }
            finally
            {
                Directory.Delete(listDir, true);
            }
        }
    }
}
