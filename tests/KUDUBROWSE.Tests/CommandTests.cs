// The commands for scripts: bookmarks (with a bookmarks file other browsers bring in), history, read later and tab
// sets, read from a made-up data folder; and mistakes in the command line.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Kudubrowse.Core;
using Kudubrowse.Core.Library;

namespace Kudubrowse.Tests
{
    public static class CommandTests
    {
        /// <summary>Runs these tests.</summary>
        public static void Run(Action<string, Action> test)
        {
            test("Commands for scripts: bookmarks, history, read later and tab sets, read only", ScriptCommands);
        }

        private static void Equal<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: expected \"{expected}\", got \"{actual}\"");
        }

        private static void Check(bool condition, string what)
        {
            if (!condition) throw new Exception(what);
        }

        /// <summary>Runs a command as a script would: its exit code and what it wrote.</summary>
        private static (int Code, string Output) Script(params string[] args)
        {
            var output = new StringWriter();
            ScriptOutput.Capture = output;
            try
            {
                return (Commands.Run(args), output.ToString().Replace("\r\n", "\n"));
            }
            finally
            {
                ScriptOutput.Capture = null;
            }
        }

        /// <summary>A snapshot of every file in a folder, to see nothing was changed.</summary>
        private static string Files(string dir) =>
            string.Join("\n", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => f + " " + Convert.ToBase64String(File.ReadAllBytes(f))));

        private static void ScriptCommands()
        {
            var dir = Path.Combine(Path.GetTempPath(), "kudubrowse-commands-" + Guid.NewGuid().ToString("N"));
            var data = Path.Combine(dir, "data");
            Directory.CreateDirectory(data);
            var before = Commands.DataFolder;
            Commands.DataFolder = data;
            try
            {
                // Nothing kept yet: exit 1 and plain words.
                var none = Script("--bookmarks");
                Equal(ScriptExit.Found, none.Code, "no bookmarks: 1");
                Equal("No bookmarks.\n", none.Output, "says so");
                Equal(ScriptExit.Found, Script("--history").Code, "no history: 1");
                Equal(ScriptExit.Found, Script("--read-later").Code, "nothing to read later: 1");
                Equal(ScriptExit.Found, Script("--tab-sets").Code, "no tab sets: 1");

                // Bookmarks, a folder inside the bar, and a title from a page that looks like a formula.
                var bookmarks = Bookmarks.Load(Path.Combine(data, "bookmarks.json"));
                bookmarks.Add("Example", "https://example.com/");
                var news = bookmarks.AddFolder("News & papers", bookmarks.Bar);
                bookmarks.Add("The \"Daily\" <paper>", "https://news.example.org/?a=1&b=2", news);
                bookmarks.Add("=SUM(A1)", "https://sheet.example.net/", bookmarks.Other);
                bookmarks.Save();

                var history = History.Load(Path.Combine(data, "history.txt"));
                history.Add("https://old.example.com/", "Old page", DateTime.UtcNow.AddDays(-10));
                history.Add("https://new.example.com/", "New page");
                history.Add("https://new.example.com/", "New page");
                history.Save();

                var later = ReadLater.Load(Path.Combine(data, "ReadLater"));
                var story = later.Add("https://example.com/story", "A long story", SetsAndSafetyTests.Mhtml("story"));
                later.Add("https://example.org/", "Another", SetsAndSafetyTests.Mhtml("other"));
                later.MarkRead(story);

                var sets = TabSets.Load(Path.Combine(data, "tabsets.txt"));
                sets.Add("Work", new[] { new SavedTab { Url = "https://mail.example.com/", Title = "Mail" }, new SavedTab { Url = "https://docs.example.com/", Title = "" } });
                var kept = Files(data);

                var all = Script("--bookmarks");
                Equal(ScriptExit.Done, all.Code, "bookmarks: 0");
                var lines = all.Output.TrimEnd('\n').Split('\n');
                Equal("Bookmarks bar  |  Example  |  https://example.com/", lines[0], "the first bookmark");
                Equal("Bookmarks bar/News & papers  |  The \"Daily\" <paper>  |  https://news.example.org/?a=1&b=2", lines[1], "the one in a folder");
                Equal("Other bookmarks  |  =SUM(A1)  |  https://sheet.example.net/", lines[2], "other bookmarks");
                Equal("3 bookmarks.", lines[3], "the count");
                var daily = Script("--bookmarks", "--search", "DAILY news");
                Check(daily.Output.EndsWith("1 bookmark.\n") && daily.Output.Contains("Daily"), "every word, any case: " + daily.Output);

                var csv = Path.Combine(dir, "out", "bookmarks.csv");
                var html = Path.Combine(dir, "out", "bookmarks.html");
                Equal(ScriptExit.Done, Script("--bookmarks", "--csv", csv, "--html", html).Code, "saved: 0");
                var rows = File.ReadAllLines(csv, Encoding.UTF8);
                Equal("Folder,Name,Address,Added", rows[0].TrimStart('﻿'), "the spreadsheet's headings");
                Check(rows[2].StartsWith("Bookmarks bar/News & papers,\"The \"\"Daily\"\" <paper>\",https://news.example.org/?a=1&b=2,2"), "quotes doubled: " + rows[2]);
                Check(rows[3].StartsWith("Other bookmarks,'=SUM(A1),"), "a formula-like title can't run in a spreadsheet: " + rows[3]);
                var page = File.ReadAllText(html);
                Check(page.StartsWith("<!DOCTYPE NETSCAPE-Bookmark-file-1>"), "the usual bookmarks file");
                Check(page.Contains("<H3 PERSONAL_TOOLBAR_FOLDER=\"true\">Bookmarks bar</H3>") && page.Contains("<H3>News &amp; papers</H3>"), "folders kept: " + page);
                Check(page.Contains("HREF=\"https://news.example.org/?a=1&amp;b=2\"") && page.Contains(">The &quot;Daily&quot; &lt;paper&gt;</A>"), "names and addresses made safe: " + page);
                Equal(page.Split(new[] { "<DL><p>" }, StringSplitOptions.None).Length, page.Split(new[] { "</DL><p>" }, StringSplitOptions.None).Length, "every folder closed");
                Check(page.IndexOf("Other bookmarks", StringComparison.Ordinal) > page.IndexOf("News &amp; papers</H3>", StringComparison.Ordinal), "the order kept");

                // History: newest first, by day and by words, and only as many as asked.
                var h = Script("--history");
                var hl = h.Output.TrimEnd('\n').Split('\n');
                Check(hl[0].Contains("2 visits") && hl[0].EndsWith("New page  |  https://new.example.com/"), "newest first: " + hl[0]);
                Check(hl[1].Contains("1 visit ") && hl[1].EndsWith("|  https://old.example.com/") && hl[2] == "2 pages.", "then older: " + h.Output);
                Check(Script("--history", "--search", "old").Output.EndsWith("1 page.\n"), "--search");
                var day = Script("--history", "--before", DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd"));
                Check(day.Output.Contains("old.example.com") && !day.Output.Contains("new.example.com"), "--before: " + day.Output);
                Check(Script("--history", "--after", DateTime.Now.ToString("yyyy-MM-dd")).Output.EndsWith("1 page.\n"), "--after");
                Check(Script("--history", "--top", "1").Output.EndsWith("1 of 2 pages (--top 0 lists them all).\n"), "--top");
                var hcsv = Path.Combine(dir, "out", "history.csv");
                Script("--history", "--csv", hcsv);
                Equal(3, File.ReadAllLines(hcsv).Length, "a row per page");

                var rl = Script("--read-later");
                Check(rl.Output.Contains("new   Another  |  https://example.org/") && rl.Output.Contains("read  A long story") && rl.Output.EndsWith("2 pages.\n"), "read later: " + rl.Output);
                var unread = Script("--read-later", "--unread");
                Check(unread.Output.EndsWith("1 page.\n") && !unread.Output.Contains("story"), "--unread: " + unread.Output);

                var ts = Script("--tab-sets");
                Check(ts.Output.StartsWith("Work (2 tabs, saved ") && ts.Output.Contains("  Mail  |  https://mail.example.com/")
                      && ts.Output.Contains("  https://docs.example.com/  |  https://docs.example.com/") && ts.Output.EndsWith("1 tab set.\n"), "tab sets: " + ts.Output);

                Equal(kept, Files(data), "nothing the browser keeps was changed");

                // Mistakes in the command line.
                Equal(ScriptExit.WrongUse, Script("--history", "--after", "1 March").Code, "a day in another form");
                Equal(ScriptExit.WrongUse, Script("--history", "--top", "lots").Code, "--top needs a number");
                Equal(ScriptExit.WrongUse, Script("--bookmarks", "--delete").Code, "an option that isn't there");
                Equal(ScriptExit.WrongUse, Script("--tab-sets", "Work").Code, "nothing after --tab-sets");
                Check(Script("--help").Output.Contains("--bookmarks"), "--help lists the commands");
                Check(Commands.IsScript(new[] { "--history" }) && !Commands.IsScript(new[] { "https://example.com/" })
                      && !Commands.IsScript(new[] { "--app", "app-1" }) && !Commands.IsScript(new[] { "--self-test" }), "only these start a command");
            }
            finally
            {
                Commands.DataFolder = before;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }
    }
}
