// The same bookmarks and passwords on several PCs without an account: one encrypted copy ("KUDUBROWSE sync.kbsync") in a
// folder the PCs share (OneDrive, Google Drive, a USB stick, a NAS). Each PC merges what it has with the copy and with
// what was there when it last synced, so additions, changes and deletions on any PC reach the others.
// The copy is locked with a sync password the person chooses: PBKDF2-SHA256 (600,000 rounds) makes two keys from it,
// AES-256-CBC encrypts and HMAC-SHA256 checks every byte before anything is decrypted. The password itself is never kept.
// lang.py: only Lang.T texts
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using Kudubrowse.Core.Library;
using Kudubrowse.Core.Passwords;

namespace Kudubrowse.Core
{
    /// <summary>What's synced: the bookmarks, the saved logins and the sites never to save passwords for.</summary>
    [DataContract]
    public sealed class SyncData
    {
        [DataMember(Name = "bar", Order = 1)] public Bookmark Bar { get; set; } = Bookmark.Folder("Bookmarks bar");
        [DataMember(Name = "other", Order = 2)] public Bookmark Other { get; set; } = Bookmark.Folder("Other bookmarks");
        [DataMember(Name = "logins", Order = 3)] public List<Login> Logins { get; set; } = new List<Login>();
        [DataMember(Name = "never", Order = 4)] public List<string> Never { get; set; } = new List<string>();

        /// <summary>The data as JSON bytes.</summary>
        public byte[] ToBytes()
        {
            using (var m = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(SyncData)).WriteObject(m, this);
                return m.ToArray();
            }
        }

        /// <summary>Data read from JSON bytes (missing parts made empty).</summary>
        public static SyncData FromBytes(byte[] json)
        {
            using (var m = new MemoryStream(json))
            {
                var d = (SyncData)new DataContractJsonSerializer(typeof(SyncData)).ReadObject(m) ?? new SyncData();
                if (d.Bar?.Children == null) d.Bar = Bookmark.Folder("Bookmarks bar");
                if (d.Other?.Children == null) d.Other = Bookmark.Folder("Other bookmarks");
                d.Logins = (d.Logins ?? new List<Login>()).Where(l => l?.Origin != null).ToList();
                foreach (var l in d.Logins)
                {
                    l.Username = l.Username ?? string.Empty;
                    l.Password = l.Password ?? string.Empty;
                }
                d.Never = (d.Never ?? new List<string>()).Where(n => n != null).ToList();
                return d;
            }
        }

        /// <summary>A copy that shares nothing with this one.</summary>
        public SyncData Copy() => FromBytes(ToBytes());

        /// <summary>True when both hold the same bookmarks (in the same places and order), logins and sites.</summary>
        public static bool Same(SyncData a, SyncData b) => a != null && b != null && a.ToBytes().SequenceEqual(b.ToBytes());
    }

    /// <summary>The keys made from a sync password, with what they were made with (kept, encrypted for the Windows user).</summary>
    public sealed class SyncKey
    {
        /// <summary>Rounds of PBKDF2-SHA256 for a new copy.</summary>
        public const int DefaultRounds = 600000;
        /// <summary>Fewer rounds than this in a copy's header isn't accepted (a weakened copy someone put there).</summary>
        public const int LeastRounds = 100000;
        /// <summary>More than this isn't accepted either (it would take minutes).</summary>
        public const int MostRounds = 10000000;
        /// <summary>The shortest sync password allowed.</summary>
        public const int ShortestPassword = 12;

        /// <summary>The random salt the keys were made with (in the copy's header).</summary>
        public byte[] Salt { get; private set; }
        /// <summary>The rounds the keys were made with (in the copy's header).</summary>
        public int Rounds { get; private set; }
        /// <summary>The AES-256 key.</summary>
        internal byte[] Encrypt { get; private set; }
        /// <summary>The HMAC-SHA256 key.</summary>
        internal byte[] Check { get; private set; }

        /// <summary>Makes the keys from a sync password (a new salt when none is given). Takes about half a second.</summary>
        public static SyncKey Make(string password, byte[] salt = null, int rounds = DefaultRounds)
        {
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("No sync password", nameof(password));
            if (rounds < LeastRounds || rounds > MostRounds) throw new ArgumentOutOfRangeException(nameof(rounds));
            if (salt == null)
            {
                salt = new byte[16];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            }
            if (salt.Length != 16) throw new ArgumentException("The salt is 16 bytes", nameof(salt));
            var bytes = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
            try
            {
                using (var kdf = new Rfc2898DeriveBytes(bytes, salt, rounds, HashAlgorithmName.SHA256))
                {
                    var both = kdf.GetBytes(64);
                    var key = new SyncKey { Salt = (byte[])salt.Clone(), Rounds = rounds, Encrypt = both.Take(32).ToArray(), Check = both.Skip(32).ToArray() };
                    Array.Clear(both, 0, both.Length);
                    return key;
                }
            }
            finally
            {
                Array.Clear(bytes, 0, bytes.Length);
            }
        }

        /// <summary>True when these keys were made with this salt and rounds (they fit a copy with that header).</summary>
        public bool Fits(byte[] salt, int rounds) => salt != null && rounds == Rounds && salt.SequenceEqual(Salt);

        /// <summary>The keys as bytes, to keep (encrypted for the Windows user).</summary>
        public byte[] ToBytes() => new byte[] { 1 }.Concat(BitConverter.GetBytes(Rounds)).Concat(Salt).Concat(Encrypt).Concat(Check).ToArray();

        /// <summary>Keys read back, or null when the bytes aren't keys.</summary>
        public static SyncKey FromBytes(byte[] b)
        {
            if (b == null || b.Length != 1 + 4 + 16 + 32 + 32 || b[0] != 1) return null;
            var rounds = BitConverter.ToInt32(b, 1);
            if (rounds < LeastRounds || rounds > MostRounds) return null;
            return new SyncKey { Rounds = rounds, Salt = b.Skip(5).Take(16).ToArray(), Encrypt = b.Skip(21).Take(32).ToArray(), Check = b.Skip(53).Take(32).ToArray() };
        }
    }

    /// <summary>Why a sync copy couldn't be read.</summary>
    public enum SyncProblem
    {
        /// <summary>Read (or nothing wrong).</summary>
        None,
        /// <summary>It isn't a sync copy, or it's cut short or changed.</summary>
        Damaged,
        /// <summary>It was locked with another sync password (or the same password chosen again).</summary>
        OtherPassword,
        /// <summary>The folder or the file can't be reached.</summary>
        NoFolder
    }

    /// <summary>The sync copy's file: its header, sealing and opening.</summary>
    public static class SyncFile
    {
        /// <summary>The copy's name in the shared folder.</summary>
        public const string FileName = "KUDUBROWSE sync.kbsync";
        /// <summary>The copy and the copies a cloud drive makes of it.</summary>
        public const string CopyPattern = "KUDUBROWSE sync*.kbsync";
        /// <summary>Extra words mixed into Windows' encryption of the kept keys and of the data at the last sync.</summary>
        public const string KeysEntropy = "KUDUBROWSE sync keys v1", LastEntropy = "KUDUBROWSE last sync v1";
        /// <summary>The folder Google Drive's app keeps in the user's own folder.</summary>
        public const string GoogleDriveFolder = "Google Drive";
        /// <summary>How every copy starts (16 bytes).</summary>
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("KUDUBROWSE-SYNC1");
        /// <summary>The header: the start, the salt and the rounds.</summary>
        private const int HeaderLength = 16 + 16 + 4;

        /// <summary>Encrypts the data into a copy: header, a random IV, the encrypted data, then the check of all of it.</summary>
        public static byte[] Seal(SyncData data, SyncKey key)
        {
            var plain = data.ToBytes();
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = key.Encrypt;
                    aes.GenerateIV();
                    byte[] sealedData;
                    using (var enc = aes.CreateEncryptor()) sealedData = enc.TransformFinalBlock(plain, 0, plain.Length);
                    var body = Magic.Concat(key.Salt).Concat(BitConverter.GetBytes(key.Rounds)).Concat(aes.IV).Concat(sealedData).ToArray();
                    using (var mac = new HMACSHA256(key.Check)) return body.Concat(mac.ComputeHash(body)).ToArray();
                }
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        /// <summary>A copy's salt and rounds, or null when it isn't a sync copy (or asks for rounds that aren't allowed).</summary>
        public static (byte[] Salt, int Rounds)? Header(byte[] file)
        {
            if (file == null || file.Length < HeaderLength + 16 + 16 + 32 || !file.Take(16).SequenceEqual(Magic)) return null;
            var rounds = BitConverter.ToInt32(file, 32);
            if (rounds < SyncKey.LeastRounds || rounds > SyncKey.MostRounds) return null;
            return (file.Skip(16).Take(16).ToArray(), rounds);
        }

        /// <summary>
        /// Opens a copy: every byte is checked before anything is decrypted. Null with the reason when it can't be read
        /// with these keys.
        /// </summary>
        public static SyncData Open(byte[] file, SyncKey key, out SyncProblem problem)
        {
            problem = SyncProblem.Damaged;
            var header = Header(file);
            if (header == null) return null;
            if (!key.Fits(header.Value.Salt, header.Value.Rounds))
            {
                problem = SyncProblem.OtherPassword;
                return null;
            }
            var bodyLength = file.Length - 32;
            if ((bodyLength - HeaderLength - 16) % 16 != 0) return null;
            using (var mac = new HMACSHA256(key.Check))
            {
                var expected = mac.ComputeHash(file, 0, bodyLength);
                var diff = 0;
                for (var i = 0; i < 32; i++) diff |= expected[i] ^ file[bodyLength + i];
                if (diff != 0)
                {
                    // Same header and a failed check: either another password chosen with the same salt (it can't be
                    // told apart) or a changed file. Both mean it can't be trusted.
                    problem = SyncProblem.OtherPassword;
                    return null;
                }
            }
            byte[] plain = null;
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = key.Encrypt;
                    aes.IV = file.Skip(HeaderLength).Take(16).ToArray();
                    using (var dec = aes.CreateDecryptor()) plain = dec.TransformFinalBlock(file, HeaderLength + 16, bodyLength - HeaderLength - 16);
                }
                var data = SyncData.FromBytes(plain);
                problem = SyncProblem.None;
                return data;
            }
            catch (Exception ex) when (ex is CryptographicException || ex is SerializationException || ex is InvalidCastException || ex is ArgumentException)
            {
                return null;
            }
            finally
            {
                if (plain != null) Array.Clear(plain, 0, plain.Length);
            }
        }

        /// <summary>
        /// The sync copies in a folder: the copy itself first, then copies a cloud drive made when two PCs wrote at once
        /// ("KUDUBROWSE sync-DESKTOP.kbsync", "KUDUBROWSE sync (1).kbsync").
        /// </summary>
        public static List<string> Copies(string folder)
        {
            var main = Path.Combine(folder, FileName);
            var list = new List<string>();
            if (File.Exists(main)) list.Add(main);
            try
            {
                list.AddRange(Directory.GetFiles(folder, CopyPattern)
                    .Where(f => !string.Equals(f, main, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return list;
        }

        /// <summary>Writes the copy (under a new name first, then put in place, so a half-written copy is never seen).</summary>
        public static void Write(string folder, byte[] file)
        {
            var path = Path.Combine(folder, FileName);
            var temp = Path.Combine(folder, "." + FileName + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            File.WriteAllBytes(temp, file);
            try
            {
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                throw;
            }
        }
    }

    /// <summary>
    /// Three-way merging: what this PC has, what the copy has, and what both had when this PC last synced. A thing changed
    /// on one side takes that side's version; removed on one side and unchanged on the other is removed; changed on both,
    /// this PC's (for logins, the one changed last). Nothing is removed when there's no last sync (joining).
    /// </summary>
    public static class SyncMerge
    {
        /// <summary>Merges the copy's data into this PC's. <paramref name="last"/> is null when never synced.</summary>
        public static SyncData Merge(SyncData last, SyncData mine, SyncData theirs)
        {
            var result = new SyncData();
            MergeBookmarks(last, mine, theirs, result);
            MergeLogins(last, mine, theirs, result);
            result.Never = MergeSet(last?.Never, mine.Never, theirs.Never);
            return result;
        }

        // ================================================================ bookmarks

        /// <summary>A bookmark or folder, flat: where it is and what it is.</summary>
        private sealed class Entry
        {
            public string Key;
            /// <summary>"bar" or "other", then the folders' names down to it.</summary>
            public List<string> Path;
            public string Title;
            public string Url;
            public DateTime Added;
            public bool IsFolder => Url == null;
            /// <summary>Same place and same title.</summary>
            public bool SameAs(Entry e) => e != null && Title == e.Title && Path.SequenceEqual(e.Path);
        }

        /// <summary>Every bookmark and folder in order (a folder before what's in it), keyed by address or by folder path.</summary>
        private static List<Entry> Flatten(SyncData d)
        {
            var list = new List<Entry>();
            var seen = new Dictionary<string, int>();
            void Walk(Bookmark folder, List<string> path)
            {
                foreach (var item in folder.Children ?? new List<Bookmark>())
                {
                    if (item == null) continue;
                    if (item.IsFolder)
                    {
                        var inside = path.Concat(new[] { item.Title ?? string.Empty }).ToList();
                        var key = "F\u001f" + string.Join("\u001f", inside);
                        if (!seen.ContainsKey(key))
                        {
                            seen[key] = 1;
                            list.Add(new Entry { Key = key, Path = path, Title = item.Title ?? string.Empty });
                        }
                        Walk(item, inside);
                    }
                    else
                    {
                        // The same address twice is kept twice ("#2").
                        var basic = "L\u001f" + (item.Url ?? string.Empty).TrimEnd('/').ToLowerInvariant();
                        seen.TryGetValue(basic, out var n);
                        seen[basic] = n + 1;
                        list.Add(new Entry { Key = n == 0 ? basic : basic + "#" + (n + 1), Path = path, Title = item.Title, Url = item.Url, Added = item.Added });
                    }
                }
            }
            Walk(d.Bar, new List<string> { "bar" });
            Walk(d.Other, new List<string> { "other" });
            return list;
        }

        private static void MergeBookmarks(SyncData last, SyncData mine, SyncData theirs, SyncData result)
        {
            var b = last == null ? new Dictionary<string, Entry>() : Flatten(last).ToDictionary(e => e.Key);
            var m = Flatten(mine);
            var t = Flatten(theirs);
            var md = m.ToDictionary(e => e.Key);
            var td = t.ToDictionary(e => e.Key);
            var kept = new Dictionary<string, Entry>();
            foreach (var key in md.Keys.Concat(td.Keys).Distinct())
            {
                md.TryGetValue(key, out var me);
                td.TryGetValue(key, out var them);
                b.TryGetValue(key, out var was);
                var take = Pick(was, me, them, (x, y) => x.SameAs(y));
                if (take == null) continue;
                // On both PCs: the earlier "added", so every PC ends up with the same.
                if (me != null && them != null && !take.IsFolder)
                    take = new Entry { Key = take.Key, Path = take.Path, Title = take.Title, Url = take.Url, Added = Earlier(me.Added, them.Added) };
                kept[key] = take;
            }
            // Laid out in this PC's order; what only the copy has goes straight after what comes before it there.
            var order = m.Select(e => e.Key).ToList();
            var placed = new HashSet<string>(order);
            string before = null;
            foreach (var e in t)
            {
                if (placed.Add(e.Key)) order.Insert(before == null ? 0 : order.IndexOf(before) + 1, e.Key);
                before = e.Key;
            }
            var folders = new Dictionary<string, Bookmark> { ["bar"] = result.Bar, ["other"] = result.Other };
            Bookmark FolderAt(List<string> path)
            {
                var key = string.Join("\u001f", path);
                if (folders.TryGetValue(key, out var f)) return f;
                var parent = FolderAt(path.Take(path.Count - 1).ToList());
                f = Bookmark.Folder(path[path.Count - 1]);
                parent.Children.Add(f);
                folders[key] = f;
                return f;
            }
            foreach (var key in order)
            {
                if (!kept.TryGetValue(key, out var e)) continue;
                if (e.IsFolder) FolderAt(e.Path.Concat(new[] { e.Title }).ToList());
                else FolderAt(e.Path).Children.Add(new Bookmark { Title = e.Title, Url = e.Url, Added = e.Added });
            }
        }

        /// <summary>
        /// The three-way choice for one thing: null when it's gone. <paramref name="same"/> says two versions don't differ.
        /// </summary>
        private static T Pick<T>(T was, T mine, T theirs, Func<T, T, bool> same) where T : class
        {
            if (mine == null && theirs == null) return null;
            if (was == null) return mine ?? theirs; // new on one side (or both: this PC's)
            if (mine == null) return same(theirs, was) ? null : theirs; // removed here: kept only if changed there
            if (theirs == null) return same(mine, was) ? null : mine; // removed there: kept only if changed here
            return same(mine, was) ? theirs : mine;
        }

        /// <summary>
        /// True when both hold the same bookmarks (each in the same folder), logins and sites, in whatever order. A copy
        /// isn't written again just for another order, so two PCs never take turns writing it.
        /// </summary>
        public static bool SameContent(SyncData a, SyncData b)
        {
            if (a == null || b == null) return false;
            IEnumerable<string> Lines(SyncData d) =>
                Flatten(d).Select(e => "B\u001f" + e.Key + "\u001f" + string.Join("\u001f", e.Path) + "\u001f" + e.Title + "\u001f" + e.Url + "\u001f" + Ticks(e.Added))
                    .Concat(d.Logins.Select(l => "L\u001f" + LoginKey(l) + "\u001f" + l.Password + "\u001f" + l.CodeKey + "\u001f" + Ticks(l.Created) + "\u001f" + Ticks(l.LastUsed) + "\u001f" + Ticks(l.Changed)))
                    .Concat(d.Never.Select(n => "N\u001f" + n))
                    .OrderBy(x => x, StringComparer.Ordinal);
            return Lines(a).SequenceEqual(Lines(b));
        }

        /// <summary>A time to the millisecond, as the copy keeps it.</summary>
        private static long Ticks(DateTime t) => t == default ? 0 : t.ToUniversalTime().Ticks / TimeSpan.TicksPerMillisecond;

        // ================================================================ logins

        private static string LoginKey(Login l) => l.Origin + "\n" + (l.Username ?? string.Empty);

        private static bool SameLogin(Login a, Login b) => a.Password == b.Password && a.CodeKey == b.CodeKey;

        private static void MergeLogins(SyncData last, SyncData mine, SyncData theirs, SyncData result)
        {
            Dictionary<string, Login> Map(IEnumerable<Login> logins)
            {
                var d = new Dictionary<string, Login>();
                foreach (var l in logins) if (!d.ContainsKey(LoginKey(l))) d[LoginKey(l)] = l;
                return d;
            }
            var b = last == null ? new Dictionary<string, Login>() : Map(last.Logins);
            var md = Map(mine.Logins);
            var td = Map(theirs.Logins);
            foreach (var key in md.Keys.Concat(td.Keys).Distinct())
            {
                md.TryGetValue(key, out var me);
                td.TryGetValue(key, out var them);
                b.TryGetValue(key, out var was);
                Login take;
                if (me != null && them != null && was != null && !SameLogin(me, was) && !SameLogin(them, was))
                    take = them.Changed > me.Changed ? them : me; // changed on both PCs: the later change
                else if (me != null && them != null && was == null && !SameLogin(me, them))
                    take = them.Changed > me.Changed ? them : me; // saved on both PCs since: the later one
                else
                    take = Pick(was, me, them, SameLogin);
                if (take == null) continue;
                var copy = new Login
                {
                    Origin = take.Origin, Username = take.Username, Password = take.Password, CodeKey = take.CodeKey,
                    Changed = me != null && them != null && SameLogin(me, them) ? Later(me.Changed, them.Changed) : take.Changed,
                    Created = me != null && them != null ? Earlier(me.Created, them.Created) : take.Created,
                    LastUsed = me != null && them != null ? Later(me.LastUsed, them.LastUsed) : take.LastUsed
                };
                result.Logins.Add(copy);
            }
        }

        private static DateTime Earlier(DateTime a, DateTime b) => a <= b ? a : b;
        private static DateTime Later(DateTime a, DateTime b) => a >= b ? a : b;

        /// <summary>Three-way for a list of names: added on either side kept, removed on either side gone.</summary>
        private static List<string> MergeSet(List<string> last, List<string> mine, List<string> theirs)
        {
            var b = new HashSet<string>(last ?? new List<string>());
            var m = new HashSet<string>(mine);
            var t = new HashSet<string>(theirs);
            return mine.Concat(theirs).Distinct()
                .Where(x => (m.Contains(x) && t.Contains(x)) || !b.Contains(x))
                .ToList();
        }
    }

    /// <summary>What a sync did.</summary>
    public sealed class SyncOutcome
    {
        /// <summary>The merged data (null when nothing could be done).</summary>
        public SyncData Data { get; set; }
        /// <summary>True when this PC's bookmarks or passwords need changing to the merged data.</summary>
        public bool ChangesHere { get; set; }
        /// <summary>True when the copy in the folder was written.</summary>
        public bool Wrote { get; set; }
        /// <summary>Why it couldn't sync (the copy is then left as it is).</summary>
        public SyncProblem Problem { get; set; }
        /// <summary>Copies the cloud drive made that were merged in and removed.</summary>
        public int CopiesMerged { get; set; }
    }

    /// <summary>One sync with the folder.</summary>
    public static class FolderSync
    {
        /// <summary>
        /// Merges this PC's data with every copy in the folder (and copies a cloud drive made), writes the merged copy when
        /// it differs, and removes the extra copies that were merged. A copy locked with another password stops it, so it's
        /// never written over. <paramref name="last"/> is the data at the last sync here (null: never, nothing is removed).
        /// </summary>
        public static SyncOutcome Run(string folder, SyncKey key, SyncData mine, SyncData last)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return new SyncOutcome { Problem = SyncProblem.NoFolder };
            var merged = mine.Copy();
            var main = Path.Combine(folder, SyncFile.FileName);
            SyncData mainData = null;
            var extras = new List<string>();
            foreach (var path in SyncFile.Copies(folder))
            {
                byte[] bytes;
                try { bytes = File.ReadAllBytes(path); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    if (path == main) return new SyncOutcome { Problem = SyncProblem.NoFolder };
                    continue;
                }
                var theirs = SyncFile.Open(bytes, key, out var problem);
                if (theirs == null)
                {
                    // The copy itself must be readable (else it would be written over); others that can't be read are left alone.
                    if (path == main) return new SyncOutcome { Problem = problem };
                    continue;
                }
                if (path == main) mainData = theirs;
                else extras.Add(path);
                merged = SyncMerge.Merge(last, merged, theirs);
            }
            var outcome = new SyncOutcome { Data = merged, ChangesHere = !SyncMerge.SameContent(merged, mine) };
            if (mainData == null || !SyncMerge.SameContent(merged, mainData) || extras.Count > 0)
            {
                try { SyncFile.Write(folder, SyncFile.Seal(merged, key)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return new SyncOutcome { Problem = SyncProblem.NoFolder };
                }
                outcome.Wrote = true;
            }
            foreach (var extra in extras)
            {
                try
                {
                    File.Delete(extra);
                    outcome.CopiesMerged++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            return outcome;
        }
    }
}
