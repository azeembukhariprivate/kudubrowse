// KUDUBROWSE's commands for scripts (no window): your bookmarks, history, pages kept to read later and tab sets, read
// from the browser's own files on this PC. They only read: nothing is changed, and nothing is sent anywhere. Lists are
// saved only where the command line says. What this writes stays in English.
// lang.py: only Lang.T texts
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Kudubrowse.Core.Library;

namespace Kudubrowse.Core
{
    public static class Commands
    {
        /// <summary>What --help shows.</summary>
        public const string HelpText =
@"Commands for scripts (they open no window, change nothing and send nothing anywhere):

  kudubrowse --bookmarks [options]
      Lists your bookmarks: the folder, the name and the address.
      --search <words>       only bookmarks with all these words in the name or address
      --csv <file.csv>       also save them as a spreadsheet
      --html <file.html>     also save them as a bookmarks file other browsers can bring in
      Exit code 0, or 1 when there are none.

  kudubrowse --history [options]
      Lists the pages you visited, newest first (the last 90 days; private windows are never kept).
      --search <words>       only pages with all these words in the title or address
      --after <yyyy-MM-dd>   visited on or after this day
      --before <yyyy-MM-dd>  visited before this day
      --top <n>              how many to list (the usual: 50; 0 lists everything)
      --csv <file.csv>       also save the list as a spreadsheet
      Exit code 0, or 1 when there are none.

  kudubrowse --read-later [--unread] [--csv <file.csv>]
      Lists the pages kept to read later, newest first (--unread: only those not opened yet).
      Exit code 0, or 1 when there are none.

  kudubrowse --tab-sets
      Lists the saved tab sets and the pages in each.
      Exit code 0, or 1 when there are none.

  KUDUBROWSE saves history every half minute while it's open, so the newest pages can take a moment to show.

  kudubrowse --help | --version";

        /// <summary>True when the command line asks for a script command rather than a window.</summary>
        public static bool IsScript(string[] args)
        {
            var first = args.FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal))?.ToLowerInvariant();
            return first == "--bookmarks" || first == "--history" || first == "--read-later" || first == "--tab-sets"
                || first == "--help" || first == "--version" || args.Any(a => a == "-h" || a == "/?");
        }

        /// <summary>Where the browser keeps its files (the tests use their own folder).</summary>
        public static string DataFolder { get; set; } = Session.DataFolder;

        /// <summary>Runs a script command and returns its exit code.</summary>
        public static int Run(string[] args) => ScriptOutput.Run(() =>
        {
            if (args.Any(a => a == "-h" || a == "/?")) return ScriptOutput.Help(HelpText);
            var cmd = ScriptArgs.Parse(args, "unread");
            if (cmd.Plain.Count > 0) throw new ScriptUsageException($"--{cmd.Command} doesn't take \"{cmd.Plain[0]}\" (see --help).");
            switch (cmd.Command)
            {
                case "help": return ScriptOutput.Help(HelpText);
                case "version":
                    ScriptOutput.Line($"{AppInfo.Name} {AppInfo.VersionText}");
                    return ScriptExit.Done;
                case "bookmarks": return ListBookmarks(cmd);
                case "history": return ListHistory(cmd);
                case "read-later": return ListReadLater(cmd);
                case "tab-sets": return ListTabSets(cmd);
                default: throw new ScriptUsageException($"Unknown command --{cmd.Command}.");
            }
        });

        /// <summary>A bookmark with the folder it's in ("Bookmarks bar/News").</summary>
        public sealed class Placed
        {
            public string Folder { get; set; }
            public Bookmark Link { get; set; }
        }

        /// <summary>Every bookmark in the order they're shown, with its folder.</summary>
        public static List<Placed> Flatten(Bookmarks bookmarks)
        {
            var list = new List<Placed>();
            void Walk(Bookmark folder, string path)
            {
                foreach (var b in folder.Children ?? new List<Bookmark>())
                {
                    if (b.IsFolder) Walk(b, path + "/" + b.Title);
                    else list.Add(new Placed { Folder = path, Link = b });
                }
            }
            Walk(bookmarks.Bar, bookmarks.Bar.Title);
            Walk(bookmarks.Other, bookmarks.Other.Title);
            return list;
        }

        /// <summary>--bookmarks: each bookmark with its folder.</summary>
        private static int ListBookmarks(ScriptArgs cmd)
        {
            var words = cmd.Value("search");
            var csv = Full(cmd.Value("csv"));
            var html = Full(cmd.Value("html"));
            cmd.NothingElse();
            var bookmarks = Bookmarks.Load(Path.Combine(DataFolder, "bookmarks.json"));
            var terms = Terms(words);
            var found = Flatten(bookmarks).Where(p => Matches(terms, p.Link.Title, p.Link.Url)).ToList();
            foreach (var p in found) ScriptOutput.Line($"{p.Folder}  |  {OneLine(p.Link.Title)}  |  {p.Link.Url}");
            ScriptOutput.Line(found.Count == 0 ? "No bookmarks." : Plural(found.Count, "bookmark") + ".");

            if (csv != null)
            {
                var sb = new StringBuilder("Folder,Name,Address,Added\r\n");
                foreach (var p in found)
                    sb.Append(Csv(p.Folder)).Append(',').Append(Csv(p.Link.Title)).Append(',').Append(Csv(p.Link.Url)).Append(',')
                      .Append(Day(p.Link.Added)).Append("\r\n");
                Save(csv, sb.ToString());
                ScriptOutput.Line("List saved: " + csv);
            }
            if (html != null)
            {
                Save(html, BookmarksHtml(found));
                ScriptOutput.Line("Bookmarks file saved: " + html);
            }
            return found.Count == 0 ? ScriptExit.Found : ScriptExit.Done;
        }

        /// <summary>
        /// The bookmarks as the usual bookmarks file every browser can bring in (folders kept; the bookmarks bar is
        /// marked as the toolbar).
        /// </summary>
        public static string BookmarksHtml(IEnumerable<Placed> bookmarks)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE NETSCAPE-Bookmark-file-1>\r\n<!-- This is an automatically generated file. -->\r\n")
              .Append("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\r\n<TITLE>Bookmarks</TITLE>\r\n<H1>Bookmarks</H1>\r\n<DL><p>\r\n");
            var open = new List<string>();
            foreach (var p in bookmarks)
            {
                var path = p.Folder.Split('/');
                var same = 0;
                while (same < open.Count && same < path.Length && open[same] == path[same]) same++;
                while (open.Count > same)
                {
                    open.RemoveAt(open.Count - 1);
                    sb.Append(Indent(open.Count + 1)).Append("</DL><p>\r\n");
                }
                for (var i = same; i < path.Length; i++)
                {
                    sb.Append(Indent(open.Count + 1)).Append("<DT><H3").Append(i == 0 && path[0] == "Bookmarks bar" ? " PERSONAL_TOOLBAR_FOLDER=\"true\"" : string.Empty)
                      .Append('>').Append(WebUtility.HtmlEncode(path[i])).Append("</H3>\r\n").Append(Indent(open.Count + 1)).Append("<DL><p>\r\n");
                    open.Add(path[i]);
                }
                var added = p.Link.Added > new DateTime(1970, 1, 2) ? $" ADD_DATE=\"{(long)(p.Link.Added - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds}\"" : string.Empty;
                sb.Append(Indent(open.Count + 1)).Append("<DT><A HREF=\"").Append(WebUtility.HtmlEncode(p.Link.Url)).Append('"').Append(added).Append('>')
                  .Append(WebUtility.HtmlEncode(OneLine(p.Link.Title))).Append("</A>\r\n");
            }
            while (open.Count > 0)
            {
                open.RemoveAt(open.Count - 1);
                sb.Append(Indent(open.Count + 1)).Append("</DL><p>\r\n");
            }
            return sb.Append("</DL><p>\r\n").ToString();
        }

        /// <summary>--history: the pages visited, newest first.</summary>
        private static int ListHistory(ScriptArgs cmd)
        {
            var words = cmd.Value("search");
            var after = Date(cmd, "after");
            var before = Date(cmd, "before");
            var top = cmd.Number("top", 50, 0);
            var csv = Full(cmd.Value("csv"));
            cmd.NothingElse();
            var history = History.Load(Path.Combine(DataFolder, "history.txt"));
            var found = history.Search(words, int.MaxValue)
                .Where(v => (after == null || v.LastVisit.ToLocalTime() >= after) && (before == null || v.LastVisit.ToLocalTime() < before))
                .ToList();
            var shown = top == 0 ? found : found.Take(top).ToList();
            foreach (var v in shown)
                ScriptOutput.Line($"{When(v.LastVisit)}  {Plural(v.Visits, "visit"),-10}  {OneLine(string.IsNullOrWhiteSpace(v.Title) ? v.Url : v.Title)}  |  {v.Url}");
            ScriptOutput.Line(found.Count == 0 ? "No pages."
                : shown.Count < found.Count ? $"{shown.Count} of {Plural(found.Count, "page")} (--top 0 lists them all)." : Plural(found.Count, "page") + ".");

            if (csv != null)
            {
                var sb = new StringBuilder("Last visit,Visits,Title,Address\r\n");
                foreach (var v in shown)
                    sb.Append(When(v.LastVisit)).Append(',').Append(v.Visits.ToString(CultureInfo.InvariantCulture)).Append(',')
                      .Append(Csv(v.Title)).Append(',').Append(Csv(v.Url)).Append("\r\n");
                Save(csv, sb.ToString());
                ScriptOutput.Line("List saved: " + csv);
            }
            return found.Count == 0 ? ScriptExit.Found : ScriptExit.Done;
        }

        /// <summary>--read-later: the pages kept to read later.</summary>
        private static int ListReadLater(ScriptArgs cmd)
        {
            var unread = cmd.Has("unread");
            var csv = Full(cmd.Value("csv"));
            cmd.NothingElse();
            var later = ReadLater.Load(Path.Combine(DataFolder, "ReadLater"));
            var found = later.All.Where(p => !unread || !p.Read).ToList();
            foreach (var p in found)
                ScriptOutput.Line($"{When(p.Saved)}  {(p.Read ? "read" : "new "),-4}  {OneLine(p.Title)}  |  {p.Url}");
            ScriptOutput.Line(found.Count == 0 ? (unread ? "No pages waiting to be read." : "No pages kept to read later.") : Plural(found.Count, "page") + ".");

            if (csv != null)
            {
                var sb = new StringBuilder("Saved,Read,Title,Address,Size\r\n");
                foreach (var p in found)
                    sb.Append(When(p.Saved)).Append(',').Append(p.Read ? "yes" : "no").Append(',').Append(Csv(p.Title)).Append(',')
                      .Append(Csv(p.Url)).Append(',').Append(p.Size.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
                Save(csv, sb.ToString());
                ScriptOutput.Line("List saved: " + csv);
            }
            return found.Count == 0 ? ScriptExit.Found : ScriptExit.Done;
        }

        /// <summary>--tab-sets: each saved set and its pages.</summary>
        private static int ListTabSets(ScriptArgs cmd)
        {
            cmd.NothingElse();
            var sets = TabSets.Load(Path.Combine(DataFolder, "tabsets.txt"));
            foreach (var set in sets.All)
            {
                ScriptOutput.Line($"{OneLine(set.Name)} ({Plural(set.Tabs.Count, "tab")}, saved {When(set.Saved)}):");
                foreach (var t in set.Tabs) ScriptOutput.Line($"  {OneLine(string.IsNullOrWhiteSpace(t.Title) ? t.Url : t.Title)}  |  {t.Url}");
            }
            ScriptOutput.Line(sets.All.Count == 0 ? "No tab sets." : Plural(sets.All.Count, "tab set") + ".");
            return sets.All.Count == 0 ? ScriptExit.Found : ScriptExit.Done;
        }

        /// <summary>The words to look for, in lower case.</summary>
        private static string[] Terms(string words) =>
            (words ?? string.Empty).ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>True when every word is in one of the texts.</summary>
        private static bool Matches(string[] terms, params string[] texts) =>
            terms.All(t => texts.Any(x => (x ?? string.Empty).ToLowerInvariant().Contains(t)));

        /// <summary>A day typed as yyyy-MM-dd (the start of that day on this PC), or null when not given.</summary>
        private static DateTime? Date(ScriptArgs cmd, string name)
        {
            var text = cmd.Value(name);
            if (text == null) return null;
            if (!DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                throw new ScriptUsageException($"--{name} needs a day written as yyyy-MM-dd, for example 2026-03-01.");
            return DateTime.SpecifyKind(day, DateTimeKind.Local);
        }

        /// <summary>A time kept in UTC, as this PC's time ("2026-03-01 14:05").</summary>
        private static string When(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        /// <summary>A day kept in UTC, or nothing when it isn't known.</summary>
        private static string Day(DateTime utc) => utc <= new DateTime(1970, 1, 2) ? string.Empty : utc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>A text on one line.</summary>
        private static string OneLine(string text) => (text ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

        private static string Indent(int depth) => new string(' ', depth * 4);

        private static string Plural(long n, string one, string many = null) => n + " " + (n == 1 ? one : many ?? one + "s");

        private static string Full(string path) => path == null ? null : Path.GetFullPath(path);

        /// <summary>
        /// A CSV field, quoted when it needs to be. Titles come from web pages, so one starting like a formula gets a
        /// ' in front, so a spreadsheet shows it rather than working it out.
        /// </summary>
        public static string Csv(string text)
        {
            text = text ?? string.Empty;
            if (text.Length > 0 && "=+-@\t\r".IndexOf(text[0]) >= 0) text = "'" + text;
            return text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>Saves a list (UTF-8 with a mark, so spreadsheets read the names right).</summary>
        private static void Save(string path, string text)
        {
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(path, text, new UTF8Encoding(true));
        }
    }
}
