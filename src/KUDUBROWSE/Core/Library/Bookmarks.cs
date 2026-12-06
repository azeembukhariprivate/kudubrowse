// Bookmarks (bookmarks.json): the bookmarks bar and other bookmarks, folders, adding, moving and removing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Kudubrowse.Core.Library
{
    /// <summary>A bookmark (with a web address) or a folder (with children).</summary>
    [DataContract]
    public sealed class Bookmark
    {
        [DataMember(Name = "title", Order = 1)] public string Title { get; set; }
        [DataMember(Name = "url", Order = 2, EmitDefaultValue = false)] public string Url { get; set; }
        [DataMember(Name = "added", Order = 3, EmitDefaultValue = false)] public DateTime Added { get; set; }
        [DataMember(Name = "children", Order = 4, EmitDefaultValue = false)] public List<Bookmark> Children { get; set; }

        /// <summary>True for a folder.</summary>
        public bool IsFolder => Url == null;

        /// <summary>A new folder.</summary>
        public static Bookmark Folder(string title) => new Bookmark { Title = title, Children = new List<Bookmark>() };
        /// <summary>A new bookmark.</summary>
        public static Bookmark Link(string title, string url) => new Bookmark { Title = string.IsNullOrWhiteSpace(title) ? url : title.Trim(), Url = url, Added = DateTime.UtcNow };

        /// <summary>Every bookmark in this folder and the folders inside it.</summary>
        public IEnumerable<Bookmark> AllLinks() =>
            IsFolder ? (Children ?? new List<Bookmark>()).SelectMany(c => c.IsFolder ? c.AllLinks() : new[] { c }) : new[] { this };
    }

    /// <summary>The bookmarks: the bookmarks bar and "Other bookmarks", kept in %LocalAppData%\KUDUBROWSE\bookmarks.json.</summary>
    public sealed class Bookmarks
    {
        [DataContract]
        private sealed class Stored
        {
            [DataMember(Name = "bar", Order = 1)] public Bookmark Bar { get; set; }
            [DataMember(Name = "other", Order = 2)] public Bookmark Other { get; set; }
        }

        /// <summary>The bookmarks bar.</summary>
        public Bookmark Bar { get; private set; } = Bookmark.Folder("Bookmarks bar");
        /// <summary>Other bookmarks.</summary>
        public Bookmark Other { get; private set; } = Bookmark.Folder("Other bookmarks");
        /// <summary>Where they're kept.</summary>
        public string File { get; }

        /// <summary>Something was added, removed or renamed.</summary>
        public event Action Changed;

        /// <summary>Empty bookmarks kept in this file.</summary>
        public Bookmarks(string file)
        {
            File = file;
        }

        /// <summary>Reads bookmarks (empty ones when the file isn't there or can't be read).</summary>
        public static Bookmarks Load(string file)
        {
            var b = new Bookmarks(file);
            try
            {
                if (System.IO.File.Exists(file))
                {
                    using (var stream = System.IO.File.OpenRead(file))
                    {
                        var stored = (Stored)new DataContractJsonSerializer(typeof(Stored)).ReadObject(stream);
                        if (stored?.Bar?.Children != null) b.Bar = stored.Bar;
                        if (stored?.Other?.Children != null) b.Other = stored.Other;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is SerializationException || ex is UnauthorizedAccessException || ex is InvalidCastException)
            {
                // A damaged file: keep a copy for safety and start empty.
                try { System.IO.File.Copy(file, file + ".damaged", true); }
                catch (Exception copy) when (copy is IOException || copy is UnauthorizedAccessException) { }
            }
            return b;
        }

        /// <summary>Keeps the bookmarks (to a new file first, then put in place).</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File));
                var temp = File + ".new";
                using (var stream = System.IO.File.Create(temp))
                    new DataContractJsonSerializer(typeof(Stored)).WriteObject(stream, new Stored { Bar = Bar, Other = Other });
                if (System.IO.File.Exists(File)) System.IO.File.Replace(temp, File, null);
                else System.IO.File.Move(temp, File);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Best-effort; tried again at the next change.
            }
        }

        /// <summary>Notes a change and tells the windows.</summary>
        private void Touch()
        {
            Save();
            Changed?.Invoke();
        }

        /// <summary>Puts in the bookmarks synced from other PCs (Core/FolderSync.cs) in place of these.</summary>
        public void ReplaceAll(Bookmark bar, Bookmark other)
        {
            if (bar?.Children == null || other?.Children == null) return;
            Bar = bar;
            Other = other;
            Touch();
        }

        /// <summary>Every bookmark (not folders).</summary>
        public IEnumerable<Bookmark> AllLinks() => Bar.AllLinks().Concat(Other.AllLinks());

        /// <summary>The bookmark of this address, or null.</summary>
        public Bookmark Find(string url) => string.IsNullOrEmpty(url) ? null : AllLinks().FirstOrDefault(b => SameUrl(b.Url, url));

        /// <summary>True when the address is bookmarked.</summary>
        public bool Contains(string url) => Find(url) != null;

        /// <summary>Adds a bookmark (to the bar unless a folder is given).</summary>
        public Bookmark Add(string title, string url, Bookmark folder = null)
        {
            var existing = Find(url);
            if (existing != null) return existing;
            var b = Bookmark.Link(title, url);
            (folder ?? Bar).Children.Add(b);
            Touch();
            return b;
        }

        /// <summary>Adds a folder.</summary>
        public Bookmark AddFolder(string title, Bookmark parent = null)
        {
            var f = Bookmark.Folder(title);
            (parent ?? Other).Children.Add(f);
            Touch();
            return f;
        }

        /// <summary>Removes a bookmark or folder.</summary>
        public bool Remove(Bookmark item)
        {
            var parent = ParentOf(item);
            if (parent == null) return false;
            parent.Children.Remove(item);
            Touch();
            return true;
        }

        /// <summary>Renames a bookmark or folder.</summary>
        public void Rename(Bookmark item, string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return;
            item.Title = title.Trim();
            Touch();
        }

        /// <summary>Moves a bookmark or folder into another folder.</summary>
        public void Move(Bookmark item, Bookmark folder)
        {
            var parent = ParentOf(item);
            if (parent == null || parent == folder || item == folder) return;
            parent.Children.Remove(item);
            folder.Children.Add(item);
            Touch();
        }

        /// <summary>The folder a bookmark is in.</summary>
        public Bookmark ParentOf(Bookmark item) => ParentOf(item, Bar) ?? ParentOf(item, Other);

        /// <summary>The folder a bookmark is in, looking below this folder.</summary>
        private static Bookmark ParentOf(Bookmark item, Bookmark folder)
        {
            if (folder.Children == null) return null;
            if (folder.Children.Contains(item)) return folder;
            foreach (var f in folder.Children.Where(c => c.IsFolder))
            {
                var p = ParentOf(item, f);
                if (p != null) return p;
            }
            return null;
        }

        /// <summary>Adds imported bookmarks (from Chrome), leaving out addresses already bookmarked. Returns how many were added.</summary>
        public int Merge(IEnumerable<Bookmark> items, Bookmark into)
        {
            var known = new HashSet<string>(AllLinks().Select(b => Normal(b.Url)));
            var added = 0;
            void Copy(IEnumerable<Bookmark> from, Bookmark to)
            {
                foreach (var item in from)
                {
                    if (item.IsFolder)
                    {
                        var f = to.Children.FirstOrDefault(c => c.IsFolder && c.Title == item.Title) ?? Bookmark.Folder(item.Title);
                        if (!to.Children.Contains(f)) to.Children.Add(f);
                        Copy(item.Children ?? new List<Bookmark>(), f);
                        if (f.Children.Count == 0) to.Children.Remove(f);
                    }
                    else if (Session.IsSafeToReopen(item.Url) && known.Add(Normal(item.Url)))
                    {
                        to.Children.Add(new Bookmark { Title = item.Title, Url = item.Url, Added = item.Added == default ? DateTime.UtcNow : item.Added });
                        added++;
                    }
                }
            }
            Copy(items, into);
            if (added > 0) Touch();
            return added;
        }

        /// <summary>True when two addresses are the same page (a trailing / doesn't count).</summary>
        public static bool SameUrl(string a, string b) => Normal(a) == Normal(b);

        /// <summary>An address made plain for comparing.</summary>
        private static string Normal(string url) => (url ?? string.Empty).TrimEnd('/').ToLowerInvariant();
    }
}
