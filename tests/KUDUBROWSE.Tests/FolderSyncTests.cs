// The tests for the same bookmarks and passwords on several PCs: the sync copy's encryption and checks, the three-way
// merge (additions, changes and deletions on either PC), and whole syncs between "PCs" through a folder, with the copies
// a cloud drive makes when two PCs write at once.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Kudubrowse.Core;
using Kudubrowse.Core.Library;
using Kudubrowse.Core.Passwords;

namespace Kudubrowse.Tests
{
    public static class FolderSyncTests
    {
        /// <summary>Runs these tests.</summary>
        public static void Run(Action<string, Action> test)
        {
            test("Sync: the copy opens only with its sync password, and any changed byte is caught", Sealing);
            test("Sync: bookmarks added, moved, renamed and removed on either PC", Bookmarks);
            test("Sync: logins added, changed and removed on either PC; both changed, the later wins", Logins);
            test("Sync: three PCs through a folder, a cloud drive's extra copy, and a copy locked with another password", ThroughAFolder);
        }

        /// <summary>Fewest rounds, to keep the tests quick.</summary>
        private const int Quick = SyncKey.LeastRounds;

        private static void Equal<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: expected \"{expected}\", got \"{actual}\"");
        }

        private static void Check(bool condition, string what)
        {
            if (!condition) throw new Exception(what);
        }

        private static SyncData Sample()
        {
            var d = new SyncData();
            d.Bar.Children.Add(Bookmark.Link("News", "https://news.example.com/"));
            var work = Bookmark.Folder("Work");
            work.Children.Add(Bookmark.Link("Mail", "https://mail.example.com/"));
            work.Children.Add(Bookmark.Link("Calendar", "https://cal.example.com/"));
            d.Bar.Children.Add(work);
            d.Other.Children.Add(Bookmark.Link("Recipes", "https://food.example.com/"));
            var at = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            d.Logins.Add(new Login { Origin = "https://mail.example.com", Username = "sam", Password = "first-pass", Created = at, LastUsed = at, Changed = at });
            d.Logins.Add(new Login { Origin = "https://shop.example.com", Username = "sam", Password = "shop-pass", Created = at, LastUsed = at, Changed = at });
            d.Never.Add("https://bank.example.com");
            return d;
        }

        /// <summary>The bookmarks as text: "bar/Work/Mail" for each, in order.</summary>
        private static string Shape(SyncData d)
        {
            var parts = new List<string>();
            void Walk(Bookmark f, string path)
            {
                foreach (var c in f.Children)
                {
                    parts.Add(path + "/" + c.Title + (c.IsFolder ? "/" : string.Empty));
                    if (c.IsFolder) Walk(c, path + "/" + c.Title);
                }
            }
            Walk(d.Bar, "bar");
            Walk(d.Other, "other");
            return string.Join(", ", parts);
        }

        private static string Logins(SyncData d) =>
            string.Join(", ", d.Logins.OrderBy(l => l.Origin).ThenBy(l => l.Username).Select(l => new Uri(l.Origin).Host.Split('.')[0] + ":" + l.Username + "=" + l.Password));

        private static void Sealing()
        {
            var key = SyncKey.Make("correct horse battery", rounds: Quick);
            var file = SyncFile.Seal(Sample(), key);
            Equal("KUDUBROWSE-SYNC1", Encoding.ASCII.GetString(file, 0, 16), "how a copy starts");
            Check(Encoding.UTF8.GetString(file).IndexOf("first-pass", StringComparison.Ordinal) < 0 && Encoding.UTF8.GetString(file).IndexOf("News", StringComparison.Ordinal) < 0, "nothing readable in the copy");
            Check(!SyncFile.Seal(Sample(), key).SequenceEqual(file), "a new IV each time");

            var header = SyncFile.Header(file).Value;
            Equal(Quick, header.Rounds, "the rounds in the header");
            var again = SyncKey.Make("correct horse battery", header.Salt, header.Rounds);
            var opened = SyncFile.Open(file, again, out var problem);
            Equal(SyncProblem.None, problem, "opened");
            Check(SyncData.Same(Sample(), opened) || Shape(opened) == Shape(Sample()) && Logins(opened) == Logins(Sample()), "the same data back");
            Equal("first-pass", opened.Logins[0].Password, "a password back");

            // The password typed in another form of the same letters (é as one letter or e + accent) is the same password.
            var composed = SyncKey.Make("café au lait 2026", header.Salt, Quick);
            var decomposed = SyncKey.Make("café au lait 2026", header.Salt, Quick);
            Check(SyncFile.Open(SyncFile.Seal(Sample(), composed), decomposed, out _) != null, "the same letters typed another way");

            Equal(null, SyncFile.Open(file, SyncKey.Make("correct horse batterY", header.Salt, header.Rounds), out problem), "another password");
            Equal(SyncProblem.OtherPassword, problem, "another password said so");
            Equal(null, SyncFile.Open(file, SyncKey.Make("correct horse battery", rounds: Quick), out problem), "keys with another salt");
            Equal(SyncProblem.OtherPassword, problem, "another salt is another password");

            for (var at = 0; at < file.Length; at += 7)
            {
                var changed = (byte[])file.Clone();
                changed[at] ^= 0x20;
                Equal(null, SyncFile.Open(changed, again, out _), "a changed byte at " + at);
            }
            Equal(null, SyncFile.Open(file.Take(file.Length - 1).ToArray(), again, out problem), "cut short");
            Equal(null, SyncFile.Open(Encoding.UTF8.GetBytes("hello"), again, out problem), "not a copy");
            Equal(SyncProblem.Damaged, problem, "not a copy said so");

            // A copy whose header asks for too few rounds (weakened by someone) isn't read at all.
            var weak = (byte[])file.Clone();
            BitConverter.GetBytes(1000).CopyTo(weak, 32);
            Equal(null, SyncFile.Header(weak), "too few rounds");

            var kept = SyncKey.FromBytes(again.ToBytes());
            Check(kept != null && SyncFile.Open(file, kept, out _) != null, "the keys kept and read back still open it");
            Equal(null, SyncKey.FromBytes(new byte[] { 1, 2, 3 }), "not keys");
            var threw = false;
            try { SyncKey.Make("short", rounds: 10); }
            catch (ArgumentOutOfRangeException) { threw = true; }
            Check(threw, "too few rounds can't be made");
        }

        private static void Bookmarks()
        {
            var last = Sample();
            var mine = last.Copy();
            var theirs = last.Copy();
            // Here: a new bookmark on the bar, Recipes removed, Calendar renamed.
            mine.Bar.Children.Insert(0, Bookmark.Link("Weather", "https://weather.example.com/"));
            mine.Other.Children.Clear();
            mine.Bar.Children[2].Children[1].Title = "My calendar";
            // There: Mail moved to Other, News removed, a new folder with a bookmark.
            var mail = theirs.Bar.Children[1].Children[0];
            theirs.Bar.Children[1].Children.Remove(mail);
            theirs.Other.Children.Add(mail);
            theirs.Bar.Children.RemoveAt(0);
            var trips = Bookmark.Folder("Trips");
            trips.Children.Add(Bookmark.Link("Trains", "https://trains.example.com/"));
            theirs.Other.Children.Add(trips);

            var merged = SyncMerge.Merge(last, mine, theirs);
            Equal("bar/Weather, bar/Work/, bar/Work/My calendar, other/Mail, other/Trips/, other/Trips/Trains", Shape(merged), "both PCs' changes");
            Check(SyncData.Same(merged, SyncMerge.Merge(last, merged, merged)), "merging again changes nothing");

            // Removed here but changed there: kept, with the change.
            var mine2 = last.Copy();
            mine2.Bar.Children.RemoveAt(0);
            var theirs2 = last.Copy();
            theirs2.Bar.Children[0].Title = "Morning news";
            Equal("bar/Morning news, bar/Work/, bar/Work/Mail, bar/Work/Calendar, other/Recipes", Shape(SyncMerge.Merge(last, mine2, theirs2)), "a change beats a removal");

            // A whole folder removed here, nothing changed in it there: gone, with what was in it.
            var mine3 = last.Copy();
            mine3.Bar.Children.RemoveAt(1);
            Equal("bar/News, other/Recipes", Shape(SyncMerge.Merge(last, mine3, last.Copy())), "a folder removed");
            // ...but something added to it there brings the folder back with just that.
            var theirs3 = last.Copy();
            theirs3.Bar.Children[1].Children.Add(Bookmark.Link("Chat", "https://chat.example.com/"));
            Equal("bar/News, bar/Work/, bar/Work/Chat, other/Recipes", Shape(SyncMerge.Merge(last, mine3, theirs3)), "a bookmark added in a removed folder is kept");

            // Joining (never synced): everything from both, nothing removed.
            var other = new SyncData();
            other.Bar.Children.Add(Bookmark.Link("Maps", "https://maps.example.com/"));
            other.Bar.Children.Add(Bookmark.Link("News", "https://news.example.com"));
            Equal("bar/Maps, bar/News, bar/Work/, bar/Work/Mail, bar/Work/Calendar, other/Recipes", Shape(SyncMerge.Merge(null, Sample(), other)), "joining keeps both, once each, in their places");

            // The same address twice in different folders stays twice.
            var twice = Sample();
            twice.Other.Children.Add(Bookmark.Link("News again", "https://news.example.com/"));
            Equal(Shape(twice), Shape(SyncMerge.Merge(twice, twice.Copy(), twice.Copy())), "the same address twice");
        }

        private static void Logins()
        {
            var last = Sample();
            var mine = last.Copy();
            var theirs = last.Copy();
            mine.Logins[1].Password = "shop-new";
            mine.Logins[1].Changed = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
            mine.Logins.Add(new Login { Origin = "https://news.example.com", Username = "sam", Password = "news-pass", Changed = DateTime.UtcNow });
            theirs.Logins.RemoveAt(0);
            theirs.Logins.Add(new Login { Origin = "https://maps.example.com", Username = "alex", Password = "maps-pass", Changed = DateTime.UtcNow });
            theirs.Never.Clear();
            theirs.Never.Add("https://pay.example.com");
            var merged = SyncMerge.Merge(last, mine, theirs);
            Equal("maps:alex=maps-pass, news:sam=news-pass, shop:sam=shop-new", Logins(merged), "added, changed and removed");
            Equal("https://pay.example.com", string.Join(",", merged.Never), "never-save sites added and removed");

            // Changed on both PCs: the later change wins; the last use and the first save are kept.
            var a = last.Copy();
            var b = last.Copy();
            a.Logins[0].Password = "from-a";
            a.Logins[0].Changed = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
            a.Logins[0].LastUsed = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
            b.Logins[0].Password = "from-b";
            b.Logins[0].Changed = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
            var both = SyncMerge.Merge(last, a, b);
            Equal("from-b", both.Logins.First(l => l.Origin == "https://mail.example.com").Password, "the later change");
            Equal(new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc), both.Logins.First(l => l.Origin == "https://mail.example.com").LastUsed, "the latest use");
            Equal("from-b", SyncMerge.Merge(last, b, a).Logins.First(l => l.Origin == "https://mail.example.com").Password, "whichever PC merges");

            // Removed here, password changed there: kept.
            var c = last.Copy();
            c.Logins.RemoveAt(0);
            var d = last.Copy();
            d.Logins[0].Password = "changed";
            Equal("changed", SyncMerge.Merge(last, c, d).Logins.First(l => l.Origin == "https://mail.example.com").Password, "a change beats a removal");
            // A sign-in code key added there counts as a change.
            var e = last.Copy();
            e.Logins[0].CodeKey = "JBSWY3DPEHPK3PXP";
            Equal("JBSWY3DPEHPK3PXP", SyncMerge.Merge(last, last.Copy(), e).Logins.First(l => l.Origin == "https://mail.example.com").CodeKey, "a code key");
        }

        private static void ThroughAFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "kudubrowse-sync-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var key = SyncKey.Make("our family sync words", rounds: Quick);
                // PC 1 starts: the copy is made from what it has.
                var pc1 = Sample();
                var first = FolderSync.Run(folder, key, pc1, null);
                Check(first.Wrote && !first.ChangesHere && first.Problem == SyncProblem.None, "the first copy written");
                var pc1Last = first.Data;
                Equal(1, Directory.GetFiles(folder).Length, "one file, nothing left over");

                // PC 2 joins with its own bookmarks: it gets PC 1's, and PC 1's copy gets its.
                var header = SyncFile.Header(File.ReadAllBytes(Path.Combine(folder, SyncFile.FileName))).Value;
                var key2 = SyncKey.Make("our family sync words", header.Salt, header.Rounds);
                var pc2 = new SyncData();
                pc2.Bar.Children.Add(Bookmark.Link("Maps", "https://maps.example.com/"));
                var join = FolderSync.Run(folder, key2, pc2, null);
                Check(join.Wrote && join.ChangesHere, "joined");
                Equal("bar/News, bar/Work/, bar/Work/Mail, bar/Work/Calendar, bar/Maps, other/Recipes", Shape(join.Data), "PC 2 has both");
                pc2 = join.Data;
                var pc2Last = join.Data.Copy();

                // PC 2 removes News; PC 1 syncs and loses it too.
                pc2.Bar.Children.RemoveAt(0);
                var r2 = FolderSync.Run(folder, key2, pc2, pc2Last);
                Check(r2.Wrote && !r2.ChangesHere, "PC 2's removal written");
                pc2Last = r2.Data;
                var r1 = FolderSync.Run(folder, key, pc1, pc1Last);
                Check(r1.ChangesHere, "PC 1 gets the change");
                Equal("bar/Work/, bar/Work/Mail, bar/Work/Calendar, bar/Maps, other/Recipes", Shape(r1.Data), "News gone and Maps come on PC 1");
                pc1 = r1.Data;
                pc1Last = r1.Data.Copy();
                Check(!FolderSync.Run(folder, key, pc1, pc1Last).Wrote, "nothing new: the copy isn't written again");

                // Both PCs write at once: the cloud drive keeps PC 2's as an extra copy. The next sync merges and removes it.
                var pc3 = pc1.Copy();
                pc3.Other.Children.Add(Bookmark.Link("Books", "https://books.example.com/"));
                pc3.Logins.Add(new Login { Origin = "https://books.example.com", Username = "sam", Password = "books-pass", Changed = DateTime.UtcNow });
                File.WriteAllBytes(Path.Combine(folder, "KUDUBROWSE sync-LAPTOP.kbsync"), SyncFile.Seal(pc3, key));
                File.WriteAllText(Path.Combine(folder, "KUDUBROWSE sync (notes).kbsync"), "someone's own file");
                pc1.Bar.Children.Add(Bookmark.Link("Radio", "https://radio.example.com/"));
                var r3 = FolderSync.Run(folder, key, pc1, pc1Last);
                Equal(1, r3.CopiesMerged, "the extra copy merged");
                Check(!File.Exists(Path.Combine(folder, "KUDUBROWSE sync-LAPTOP.kbsync")), "and removed");
                Check(File.Exists(Path.Combine(folder, "KUDUBROWSE sync (notes).kbsync")), "a file that isn't a copy is left alone");
                Equal("bar/Work/, bar/Work/Mail, bar/Work/Calendar, bar/Maps, bar/Radio, other/Recipes, other/Books", Shape(r3.Data), "both writes kept");
                Check(r3.Data.Logins.Any(l => l.Password == "books-pass"), "the login from the extra copy");

                // A copy locked with another password is never written over.
                var before = File.ReadAllBytes(Path.Combine(folder, SyncFile.FileName));
                var stranger = FolderSync.Run(folder, SyncKey.Make("not our words at all", rounds: Quick), new SyncData(), null);
                Equal(SyncProblem.OtherPassword, stranger.Problem, "another password");
                Check(!stranger.Wrote && File.ReadAllBytes(Path.Combine(folder, SyncFile.FileName)).SequenceEqual(before), "the copy left as it was");

                Equal(SyncProblem.NoFolder, FolderSync.Run(Path.Combine(folder, "gone"), key, pc1, null).Problem, "a folder that isn't there");
            }
            finally
            {
                Directory.Delete(folder, true);
            }

            // Two PCs that joined with the same things in another order, saved at other times: after a sync each, neither
            // writes the copy again (they never take turns writing it).
            folder = Path.Combine(Path.GetTempPath(), "kudubrowse-sync-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var key = SyncKey.Make("our family sync words", rounds: Quick);
                var a = Sample();
                var b = Sample();
                b.Bar.Children.Reverse();
                b.Logins.Reverse();
                foreach (var l in b.Logins) l.Changed = l.Changed.AddDays(3);
                foreach (var bm in b.Bar.Children.Where(x => !x.IsFolder)) bm.Added = bm.Added.AddDays(-3);
                b.Never.Add("https://other.example.com");
                SyncData aLast = null, bLast = null;
                var writes = new List<string>();
                for (var round = 0; round < 4; round++)
                {
                    var ra = FolderSync.Run(folder, key, a, aLast);
                    a = ra.Data;
                    aLast = ra.Data.Copy();
                    var rb = FolderSync.Run(folder, key, b, bLast);
                    b = rb.Data;
                    bLast = rb.Data.Copy();
                    writes.Add((ra.Wrote ? "a" : "-") + (rb.Wrote ? "b" : "-"));
                }
                Equal("ab,--,--,--", string.Join(",", writes), "the copy settles after one write from each");
                Check(SyncMerge.SameContent(a, b), "both PCs hold the same");
                Check(!Directory.GetFiles(folder).Any(f => f.EndsWith(".tmp")), "no half-written files left");
                Check(a.Never.Contains("https://other.example.com"), "PC 2's addition reached PC 1");

            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
