// The tests for sites as apps: the list kept and read back, names suggested from a page's title, shortcut names, where
// a window was, and the icon files their pictures go in.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Kudubrowse.Core;

namespace Kudubrowse.Tests
{
    public static class SiteAppsTests
    {
        /// <summary>Runs these tests.</summary>
        public static void Run(Action<string, Action> test)
        {
            test("Site apps: kept and read back, ids, rooms, shortcuts and where the window was", KeptAndRead);
            test("Site apps: a name from the page's title, else from its address; shortcut names never replace a file", Names);
            test("Site apps: icon files hold each size as a PNG", Icons);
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
            var dir = Path.Combine(Path.GetTempPath(), "kudubrowse-apps-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void KeptAndRead()
        {
            var dir = TempFolder();
            try
            {
                var file = Path.Combine(dir, "apps.txt");
                var apps = SiteApps.Load(file);
                Equal(0, apps.All.Count, "none at first");
                var changed = 0;
                apps.Changed += () => changed++;
                var chat = apps.Add("WhatsApp", "https://web.whatsapp.com/", Rooms.DefaultId);
                var mail = apps.Add("Mail\tfor\nwork|x", "https://mail.google.com/mail/u/0/", "room-1");
                Equal(null, apps.Add("Notes", "file:///C:/notes.html", null), "only web pages");
                Equal(null, apps.Add("Blank", "about:blank", null), "not an empty tab");
                Equal("app-1", chat.Id, "the first id");
                Equal("app-2", mail.Id, "the next id");
                Equal("KUDUBROWSE.App.app-1", chat.TaskbarId, "its own taskbar id");
                Equal("--app app-1", chat.Arguments, "what its shortcuts run");
                Equal("Mail for work x", mail.Name, "no tabs, line breaks or bars in names");
                Equal("room-1", mail.Room, "its room");
                Equal(Rooms.DefaultId, apps.Add("Odd", "https://example.com/", "../../evil").Room, "a room that can't be is the usual one");
                mail.Shortcuts.Add(@"C:\Users\me\Desktop\Mail.lnk");
                mail.Shortcuts.Add(@"C:\Users\me\Start Menu\Mail.lnk");
                apps.Remember(mail, -8.4, 20, 1200, 800.6, true);
                Check(changed >= 4, "each change is told");

                var again = SiteApps.Load(file);
                Equal(3, again.All.Count, "three apps read back");
                var m = again.Find("app-2");
                Equal("https://mail.google.com/mail/u/0/", m.Url, "the address");
                Equal("room-1", m.Room, "the room");
                Equal(2, m.Shortcuts.Count, "both shortcuts");
                Equal(@"C:\Users\me\Start Menu\Mail.lnk", m.Shortcuts[1], "a shortcut's path");
                Equal("-8,20,1200,801", string.Join(",", m.Place), "where its window was, in whole pixels");
                Check(m.Maximized, "full size");
                Equal(null, again.Find("app-1").Place, "not known until it's closed once");

                Check(again.Remove(again.Find("app-1")), "removed");
                Equal("app-1", again.Add("Chat", "https://web.whatsapp.com/", null).Id, "a removed id is used again");

                File.WriteAllLines(file, new[]
                {
                    "app-1\tGood\thttps://example.com/\tDefault",
                    "app-1\tTwice\thttps://example.org/\tDefault",
                    "nope\tBad id\thttps://example.com/\tDefault",
                    "app-3\tNot a page\tjavascript:alert(1)\tDefault",
                    "app-4\tShort",
                    "app-5\t\thttps://example.net/\troom-2\t\t1,2,3,4\t",
                    "app-6\tWindow\thttps://example.net/\tDefault\t\t10,10,900,700\tmax"
                }, Encoding.UTF8);
                var read = SiteApps.Load(file);
                Equal("app-1,app-5,app-6", string.Join(",", read.All.Select(a => a.Id)), "damaged lines left out");
                Equal("Good", read.Find("app-1").Name, "the first of two with the same id");
                Equal("https://example.net/", read.Find("app-5").Name, "no name: its address");
                Equal(null, read.Find("app-5").Place, "a window too small to be real");
                Check(read.Find("app-6").Maximized && read.Find("app-6").Place[2] == 900, "a window kept");

                Check(SiteApps.ValidId("app-12") && !SiteApps.ValidId("app-0") && !SiteApps.ValidId("app-1x") && !SiteApps.ValidId("app--1") && !SiteApps.ValidId(null), "ids");
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        private static void Names()
        {
            Equal("WhatsApp", SiteApps.SuggestName("WhatsApp", "https://web.whatsapp.com/"), "the title is the name");
            Equal("WhatsApp", SiteApps.SuggestName("(3) WhatsApp", "https://web.whatsapp.com/"), "without the count of new messages");
            Equal("Gmail", SiteApps.SuggestName("Inbox (12) - someone@gmail.com - Gmail", "https://mail.google.com/mail/u/0/#inbox"), "the last part, not the email address");
            Equal("YouTube Music", SiteApps.SuggestName("Home - YouTube Music", "https://music.youtube.com/"), "the part naming the site");
            Equal("Outlook", SiteApps.SuggestName("Mail - Sam Person - Outlook", "https://outlook.live.com/mail/"), "another site's way");
            Equal("Example", SiteApps.SuggestName("", "https://www.example.com/"), "no title: the site's name");
            Equal("Bbc", SiteApps.SuggestName("  ", "https://www.bbc.co.uk/news"), "a country's ending left out");
            Equal("192.168.1.1", SiteApps.SuggestName(null, "http://192.168.1.1/"), "an address by number as it is");

            Equal("WhatsApp.lnk", SiteApps.ShortcutName("WhatsApp"), "a shortcut's name");
            Equal("Mail work.lnk", SiteApps.ShortcutName("Mail: work?"), "letters Windows doesn't allow left out");
            Equal("Site.lnk", SiteApps.ShortcutName("..."), "a name of nothing usable");
            Equal(64, SiteApps.ShortcutName(new string('a', 100)).Length, "60 letters at most");

            var dir = TempFolder();
            try
            {
                Equal(Path.Combine(dir, "Chat.lnk"), SiteApps.FreeShortcutPath(dir, "Chat"), "free");
                File.WriteAllText(Path.Combine(dir, "Chat.lnk"), "someone's own");
                File.WriteAllText(Path.Combine(dir, "Chat (2).lnk"), "and another");
                Equal(Path.Combine(dir, "Chat (3).lnk"), SiteApps.FreeShortcutPath(dir, "Chat"), "files there are never replaced");
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        private static void Icons()
        {
            // Two tiny "PNG" payloads: the icon file only carries them.
            var small = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
            var big = new byte[] { 0x89, 0x50, 0x4E, 0x47, 4, 5, 6, 7, 8 };
            var ico = IconFile.FromPngs(new List<(int, byte[])> { (16, small), (256, big) });
            Equal(6 + 32 + small.Length + big.Length, ico.Length, "the header, two entries and both pictures");
            Equal("0,1,2", $"{BitConverter.ToUInt16(ico, 0)},{BitConverter.ToUInt16(ico, 2)},{BitConverter.ToUInt16(ico, 4)}", "an icon with two pictures");
            Equal(16, (int)ico[6], "16 pixels wide");
            Equal(0, (int)ico[22], "256 is written as 0");
            Equal(32, (int)BitConverter.ToUInt16(ico, 6 + 6), "32 bits a pixel");
            Equal(38, BitConverter.ToInt32(ico, 6 + 12), "the first picture straight after the entries");
            Equal(38 + small.Length, BitConverter.ToInt32(ico, 22 + 12), "the second after the first");
            Check(ico.Skip(38).Take(small.Length).SequenceEqual(small) && ico.Skip(38 + small.Length).SequenceEqual(big), "the pictures as they are");
            Equal("16,256", string.Join(",", IconFile.Sizes(ico)), "the sizes read back");
            Equal(null, IconFile.Sizes(ico.Take(30).ToArray()), "a cut-short file isn't an icon");
            Equal(null, IconFile.Sizes(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0 }), "a PNG isn't an icon");
            var threw = false;
            try { IconFile.FromPngs(new List<(int, byte[])> { (300, small) }); }
            catch (ArgumentOutOfRangeException) { threw = true; }
            Check(threw, "sizes over 256 can't be written");
        }
    }
}
