// Syncing bookmarks and passwords through a folder the PCs share (Core/FolderSync.cs). The keys made from the sync
// password and the data at the last sync are kept encrypted for the Windows user (DPAPI), never the password itself.
// A sync runs soon after the browser starts, a little after bookmarks or passwords change, when the copy in the folder
// changes (another PC synced), every five minutes, and when the browser closes with changes not yet synced.
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Kudubrowse.Controls;
using Kudubrowse.Core;
using Kudubrowse.Core.Library;
using Kudubrowse.Core.Passwords;

namespace Kudubrowse.Views
{
    public static class Syncing
    {
        /// <summary>Extra bytes mixed into the encryption of the kept keys and the last sync's data.</summary>
        private static readonly byte[] KeyEntropy = Encoding.UTF8.GetBytes(SyncFile.KeysEntropy);
        private static readonly byte[] LastEntropy = Encoding.UTF8.GetBytes(SyncFile.LastEntropy);

        /// <summary>One sync at a time.</summary>
        private static readonly SemaphoreSlim OneAtATime = new SemaphoreSlim(1, 1);
        /// <summary>A sync every five minutes.</summary>
        private static DispatcherTimer _every;
        /// <summary>A sync a little after a change.</summary>
        private static DispatcherTimer _soon;
        /// <summary>Notices when the copy in the folder changes.</summary>
        private static FileSystemWatcher _watcher;
        /// <summary>The bookmarks and vault watched for changes.</summary>
        private static Bookmarks _bookmarks;
        private static Vault _vault;
        /// <summary>True while synced data is put in (those changes aren't this PC's own).</summary>
        private static bool _applying;
        /// <summary>Counts this PC's changes, so a change made during a sync isn't written over.</summary>
        private static int _changes;

        /// <summary>The state changed (synced, a problem, turned on or off).</summary>
        public static event Action Changed;
        /// <summary>Why the last sync couldn't be done (None when it was).</summary>
        public static SyncProblem Problem { get; private set; }
        /// <summary>True when this PC has changes not yet synced.</summary>
        public static bool Pending { get; private set; }
        /// <summary>For the self-test: how many syncs finished.</summary>
        public static int Runs { get; private set; }

        private static string KeyFile => Path.Combine(BrowserLibrary.Folder, "sync-keys.dat");
        private static string LastFile => Path.Combine(BrowserLibrary.Folder, "sync-last.dat");

        /// <summary>True when syncing is set up on this PC.</summary>
        public static bool IsOn => !string.IsNullOrEmpty(Settings.SyncFolder) && File.Exists(KeyFile);

        /// <summary>The folder synced through.</summary>
        public static string Folder => Settings.SyncFolder;

        /// <summary>When the last sync finished (local time), or null.</summary>
        public static DateTime? LastSynced =>
            DateTime.TryParse(Settings.SyncLast, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime() : (DateTime?)null;

        /// <summary>Starts syncing in the background, when it's set up.</summary>
        public static void Start()
        {
            if (!IsOn) return;
            Watch();
            if (_every == null)
            {
                _every = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
                _every.Tick += (s, e) => _ = Sync();
                _soon = new DispatcherTimer();
                _soon.Tick += (s, e) =>
                {
                    _soon.Stop();
                    _ = Sync();
                };
            }
            _every.Start();
            WatchFolder();
            Soon(TimeSpan.FromSeconds(8));
        }

        /// <summary>Stops the timers and the folder watch (the setting is kept).</summary>
        private static void Halt()
        {
            _every?.Stop();
            _soon?.Stop();
            _watcher?.Dispose();
            _watcher = null;
        }

        /// <summary>Watches the bookmarks and passwords now in use for changes.</summary>
        private static void Watch()
        {
            if (_bookmarks != BrowserLibrary.Bookmarks)
            {
                if (_bookmarks != null) _bookmarks.Changed -= OnLocalChange;
                _bookmarks = BrowserLibrary.Bookmarks;
                _bookmarks.Changed += OnLocalChange;
            }
            if (_vault != PasswordStore.Vault)
            {
                if (_vault != null) _vault.Changed -= OnLocalChange;
                _vault = PasswordStore.Vault;
                _vault.Changed += OnLocalChange;
            }
        }

        /// <summary>A sync soon after the copy changes in the folder (another PC synced).</summary>
        private static void WatchFolder()
        {
            _watcher?.Dispose();
            _watcher = null;
            try
            {
                var w = new FileSystemWatcher(Folder, SyncFile.CopyPattern) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
                FileSystemEventHandler changed = (s, e) => Application.Current?.Dispatcher.BeginInvoke(new Action(() => Soon(TimeSpan.FromSeconds(5))));
                w.Changed += changed;
                w.Created += changed;
                w.Renamed += (s, e) => changed(s, e);
                w.EnableRaisingEvents = true;
                _watcher = w;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
            {
                // The folder can't be watched (it may be gone for now): the five-minute sync still runs.
            }
        }

        /// <summary>Bookmarks or passwords changed here: synced a little later (several changes together).</summary>
        private static void OnLocalChange()
        {
            if (_applying || !IsOn) return;
            _changes++;
            Pending = true;
            Soon(TimeSpan.FromSeconds(15));
        }

        /// <summary>A sync after this long (unless one is due sooner).</summary>
        private static void Soon(TimeSpan after)
        {
            if (_soon == null) return;
            if (_soon.IsEnabled && _soon.Interval <= after) return;
            _soon.Stop();
            _soon.Interval = after;
            _soon.Start();
        }

        /// <summary>Syncs now (waiting for a sync already going). Null when syncing isn't on.</summary>
        public static async Task<SyncOutcome> Sync()
        {
            if (!IsOn) return null;
            await OneAtATime.WaitAsync();
            try
            {
                var key = LoadKeys();
                if (key == null || !IsOn) return null;
                Watch();
                var folder = Folder;
                var changesBefore = _changes;
                var mine = new SyncData { Bar = _bookmarks.Bar, Other = _bookmarks.Other, Logins = _vault.Logins.ToList(), Never = _vault.NeverSaveOrigins.ToList() }.Copy();
                var last = LoadLast();
                var outcome = await Task.Run(() => FolderSync.Run(folder, key, mine, last));
                Runs++;
                Problem = outcome.Problem;
                if (outcome.Problem == SyncProblem.None)
                {
                    if (_changes != changesBefore)
                    {
                        // Changed here while syncing: not put in now (it would be lost); the next sync merges it.
                        Soon(TimeSpan.FromSeconds(2));
                    }
                    else
                    {
                        if (outcome.ChangesHere) Apply(outcome.Data);
                        SaveLast(outcome.Data);
                        Settings.SyncLast = DateTime.UtcNow.ToString("o");
                        Pending = false;
                    }
                }
                Changed?.Invoke();
                return outcome;
            }
            finally
            {
                OneAtATime.Release();
            }
        }

        /// <summary>Puts the synced bookmarks and passwords in place of these.</summary>
        private static void Apply(SyncData d)
        {
            _applying = true;
            try
            {
                if (!SyncData.Same(new SyncData { Bar = d.Bar, Other = d.Other }, new SyncData { Bar = _bookmarks.Bar, Other = _bookmarks.Other }))
                    _bookmarks.ReplaceAll(d.Bar, d.Other);
                if (!SyncData.Same(new SyncData { Logins = d.Logins, Never = d.Never }, new SyncData { Logins = _vault.Logins.ToList(), Never = _vault.NeverSaveOrigins.ToList() }))
                    _vault.ReplaceAll(d.Logins, d.Never);
            }
            finally
            {
                _applying = false;
            }
        }

        /// <summary>When the browser closes: changes not yet synced are synced (for ten seconds at most).</summary>
        public static async Task Closing()
        {
            if (!IsOn || !Pending) return;
            Halt();
            await Task.WhenAny(Sync(), Task.Delay(TimeSpan.FromSeconds(10)));
        }

        // ================================================================ setting up

        /// <summary>A sync copy's header in a folder: its salt and rounds, null when there's no copy, or a problem.</summary>
        public static (byte[] Salt, int Rounds)? CopyIn(string folder, out bool unreadable)
        {
            unreadable = false;
            var path = Path.Combine(folder ?? string.Empty, SyncFile.FileName);
            if (string.IsNullOrEmpty(folder) || !File.Exists(path)) return null;
            try
            {
                var header = SyncFile.Header(File.ReadAllBytes(path));
                unreadable = header == null;
                return header;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                unreadable = true;
                return null;
            }
        }

        /// <summary>
        /// Turns syncing on through a folder with a sync password: the copy there is opened with it (or a new one is made),
        /// then the first sync merges, removing nothing. Null when done, else what's wrong, in plain words.
        /// </summary>
        public static async Task<string> TurnOn(string folder, string password)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return Lang.T("Choose a folder that's there.");
            if (IsInside(folder, BrowserLibrary.Folder)) return Lang.T("Choose a folder outside KUDUBROWSE's own.");
            var header = CopyIn(folder, out var unreadable);
            if (unreadable) return Lang.T("The sync copy in this folder can't be read. It may still be coming down from the internet: try again in a minute.");
            SyncKey key;
            if (header != null)
            {
                key = await Task.Run(() => SyncKey.Make(password, header.Value.Salt, header.Value.Rounds));
                byte[] bytes;
                try { bytes = File.ReadAllBytes(Path.Combine(folder, SyncFile.FileName)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return Lang.T("The sync copy in this folder can't be read. It may still be coming down from the internet: try again in a minute.");
                }
                if (await Task.Run(() => SyncFile.Open(bytes, key, out _)) == null)
                    return Lang.T("That isn't the sync password this copy was locked with. Type the one you chose on your other PC.");
            }
            else
            {
                key = await Task.Run(() => SyncKey.Make(password));
            }
            Halt();
            SaveKeys(key);
            DeleteFile(LastFile);
            Settings.SyncFolder = folder;
            Settings.SyncLast = string.Empty;
            Start();
            var outcome = await Sync();
            if (outcome == null || outcome.Problem != SyncProblem.None) return ProblemText(outcome?.Problem ?? SyncProblem.NoFolder);
            return null;
        }

        /// <summary>Turns syncing off on this PC (the copy in the folder stays for the other PCs).</summary>
        public static void TurnOff()
        {
            Halt();
            Settings.SyncFolder = string.Empty;
            Settings.SyncLast = string.Empty;
            DeleteFile(KeyFile);
            DeleteFile(LastFile);
            Problem = SyncProblem.None;
            Pending = false;
            Changed?.Invoke();
        }

        /// <summary>What a problem means, in plain words.</summary>
        public static string ProblemText(SyncProblem p)
        {
            switch (p)
            {
                case SyncProblem.OtherPassword:
                    return Lang.T("The copy in the sync folder was locked with another sync password, so it's left as it is. Set up syncing again with that password.");
                case SyncProblem.Damaged:
                    return Lang.T("The copy in the sync folder can't be read: it isn't whole. It's left as it is; syncing tries again later.");
                case SyncProblem.NoFolder:
                    return Lang.T("The sync folder can't be reached right now. Syncing tries again later.");
                default:
                    return null;
            }
        }

        /// <summary>A folder a cloud drive keeps, to suggest (OneDrive first), or null.</summary>
        public static string SuggestedFolder()
        {
            foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            {
                var path = Environment.GetEnvironmentVariable(name);
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) return path;
            }
            var google = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), SyncFile.GoogleDriveFolder);
            return Directory.Exists(google) ? google : null;
        }

        private static bool IsInside(string folder, string parent)
        {
            try
            {
                var f = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
                var p = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
                return f.StartsWith(p, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return false;
            }
        }

        // ================================================================ kept for the Windows user

        private static SyncKey LoadKeys()
        {
            var bytes = ReadProtected(KeyFile, KeyEntropy);
            var key = SyncKey.FromBytes(bytes);
            if (bytes != null) Array.Clear(bytes, 0, bytes.Length);
            return key;
        }

        private static void SaveKeys(SyncKey key)
        {
            var bytes = key.ToBytes();
            WriteProtected(KeyFile, bytes, KeyEntropy);
            Array.Clear(bytes, 0, bytes.Length);
        }

        private static SyncData LoadLast()
        {
            var bytes = ReadProtected(LastFile, LastEntropy);
            if (bytes == null) return null;
            try { return SyncData.FromBytes(bytes); }
            catch (Exception ex) when (ex is System.Runtime.Serialization.SerializationException || ex is InvalidCastException) { return null; }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        private static void SaveLast(SyncData d)
        {
            var bytes = d.ToBytes();
            WriteProtected(LastFile, bytes, LastEntropy);
            Array.Clear(bytes, 0, bytes.Length);
        }

        private static byte[] ReadProtected(string file, byte[] entropy)
        {
            try { return File.Exists(file) ? ProtectedData.Unprotect(File.ReadAllBytes(file), entropy, DataProtectionScope.CurrentUser) : null; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException) { return null; }
        }

        private static void WriteProtected(string file, byte[] plain, byte[] entropy)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var temp = file + ".new";
                File.WriteAllBytes(temp, ProtectedData.Protect(plain, entropy, DataProtectionScope.CurrentUser));
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException) { }
        }

        private static void DeleteFile(string file)
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }

    /// <summary>Setting up syncing: the shared folder and the sync password.</summary>
    public sealed class SyncWindow : Window
    {
        private static SyncWindow _open;
        /// <summary>The folder chosen.</summary>
        public string Folder { get; private set; }
        /// <summary>The sync password, and the same again for a new copy.</summary>
        public PasswordBox Password { get; } = new PasswordBox { MinHeight = 32, FontSize = 13.5 };
        public PasswordBox Again { get; } = new PasswordBox { MinHeight = 32, FontSize = 13.5 };
        /// <summary>True when the folder has a copy already (joining: the password once).</summary>
        public bool Joining { get; private set; }
        /// <summary>What went wrong, shown under the boxes.</summary>
        public TextBlock Error { get; } = Ui.Subtle(string.Empty, 12.5);

        private readonly TextBlock _folderText = Ui.Text(string.Empty, 12.5, wrap: true);
        private readonly TextBlock _about = Ui.Subtle(string.Empty, 12.5);
        private readonly StackPanel _againPanel = new StackPanel();
        private readonly Button _start;

        /// <summary>Shows the window (bringing it forward when it's open).</summary>
        public static SyncWindow Show(Window owner)
        {
            if (_open == null || !_open.IsLoaded)
            {
                _open = new SyncWindow(owner);
                _open.Show();
            }
            _open.Activate();
            return _open;
        }

        /// <summary>Makes the window.</summary>
        public SyncWindow(Window owner)
        {
            Width = 500;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            Dialogs.Prepare(this, "Sync with your other PCs · " + AppInfo.Name, owner);
            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            root.Children.Add(Ui.Heading("Same bookmarks and passwords on your other PCs", 18));
            root.Children.Add(Ui.Subtle("An encrypted copy is kept in a folder your PCs share, such as OneDrive or Google Drive. Each PC that uses the same folder and sync password gets the same bookmarks and passwords. There's no account, and the browser sends nothing anywhere: the folder's own app carries the copy.", 12.5).Margin(0, 4, 0, 14));

            root.Children.Add(Ui.Text("Shared folder", 12.5).Margin(0, 0, 0, 4));
            var choose = Ui.Small(Ui.Button("Choose...", "IconFolder", "SecondaryButton"));
            choose.Click += (s, e) =>
            {
                var picked = Dialogs.PickFolder(this, "Which folder do your PCs share?", Folder ?? Syncing.SuggestedFolder());
                if (picked != null) UseFolder(picked);
            };
            var folderRow = Ui.Columns(Ui.Star(), Ui.Auto);
            folderRow.Children.Add(_folderText.At(0, 0));
            folderRow.Children.Add(choose.Margin(10, 0, 0, 0).At(0, 1));
            _folderText.VerticalAlignment = VerticalAlignment.Center;
            root.Children.Add(folderRow);
            root.Children.Add(_about.Margin(0, 8, 0, 12));

            root.Children.Add(Ui.Text("Sync password", 12.5).Margin(0, 0, 0, 4));
            root.Children.Add(Password);
            _againPanel.Children.Add(Ui.Text("The same again", 12.5).Margin(0, 10, 0, 4));
            _againPanel.Children.Add(Again);
            root.Children.Add(_againPanel);
            root.Children.Add(Ui.Subtle("It's not your Windows password, and it's never kept: type the same one on each PC. If it's forgotten the copy can't be opened, but what's on each PC stays. A few words together, like \"orange kite river 42\", are easy to remember and hard to guess.", 12).Margin(0, 8, 0, 0));
            Error.Foreground = (System.Windows.Media.Brush)FindResource("BadText");
            Error.Margin = new Thickness(0, 10, 0, 0);
            Error.Visibility = Visibility.Collapsed;
            root.Children.Add(Error);

            var buttons = Ui.Row();
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Margin = new Thickness(0, 18, 0, 0);
            var cancel = Ui.Button("Cancel");
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.Click += (s, e) => Close();
            _start = Ui.Button("Start syncing", "IconSync", "PrimaryButton");
            _start.IsDefault = true;
            _start.Click += async (s, e) =>
            {
                var problem = await StartSyncing(askFirst: true);
                if (problem == null) Close();
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(_start);
            root.Children.Add(buttons);
            Content = root;
            UseFolder(Syncing.Folder.Length > 0 ? Syncing.Folder : Syncing.SuggestedFolder());
            Loaded += (s, e) => Password.Focus();
        }

        /// <summary>Uses a folder: a copy already there means joining (the password once), else a new one (twice).</summary>
        public void UseFolder(string folder)
        {
            Folder = folder;
            _folderText.Text = string.IsNullOrEmpty(folder) ? Lang.T("No folder chosen yet.") : folder;
            Syncing.CopyIn(folder, out var unreadable);
            Joining = !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, SyncFile.FileName));
            _about.Text = string.IsNullOrEmpty(folder) ? Lang.T("Choose the folder your PCs share.")
                : unreadable ? Lang.T("A sync copy is here but can't be read yet. It may still be coming down from the internet.")
                : Joining ? Lang.T("A sync copy from another PC is here. Type the sync password you chose there; your bookmarks and passwords are added to it.")
                : Lang.T("No sync copy here yet: one is made with what this PC has. Choose a sync password; you'll type it on each PC.");
            _againPanel.Visibility = Joining ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>Checks what was typed and starts syncing. Null when done, else what's wrong (also shown).</summary>
        public async Task<string> StartSyncing(bool askFirst)
        {
            string problem = null;
            var password = Password.Password;
            if (string.IsNullOrEmpty(Folder)) problem = Lang.T("Choose the folder your PCs share.");
            else if (password.Length < SyncKey.ShortestPassword) problem = Lang.T("Use at least {0} letters for the sync password.", SyncKey.ShortestPassword);
            else if (!Joining && PasswordTools.IsWeak(password)) problem = Lang.T("That sync password is easy to guess. Try a few words together, with a number.");
            else if (!Joining && password != Again.Password) problem = Lang.T("The two sync passwords aren't the same.");
            if (problem == null && askFirst && !await Verify.Ask(this, Lang.T("Copy your saved passwords, encrypted, into the sync folder")))
                problem = Lang.T("Syncing wasn't started.");
            if (problem == null)
            {
                _start.IsEnabled = false;
                Cursor = System.Windows.Input.Cursors.Wait;
                try { problem = await Syncing.TurnOn(Folder, password); }
                finally
                {
                    Cursor = null;
                    _start.IsEnabled = true;
                }
            }
            Error.Text = problem ?? string.Empty;
            Error.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
            return problem;
        }
    }

    /// <summary>The Settings part for syncing: set up, or the folder, the last sync, Sync now and Stop syncing.</summary>
    public static class SyncSettings
    {
        /// <summary>Makes the part; it keeps itself up to date while the window is open.</summary>
        public static FrameworkElement Make(Window owner)
        {
            var panel = new StackPanel();
            void Fill()
            {
                panel.Children.Clear();
                if (!Syncing.IsOn)
                {
                    panel.Children.Add(Ui.Subtle(Lang.T("Keep an encrypted copy in a folder your PCs share, such as OneDrive or Google Drive, and the same bookmarks and passwords are on each of them. No account needed."), 12.5));
                    var setUp = Ui.Small(Ui.Button(Lang.T("Set up syncing..."), "IconSync", "SecondaryButton"));
                    setUp.HorizontalAlignment = HorizontalAlignment.Left;
                    setUp.Margin = new Thickness(0, 8, 0, 0);
                    setUp.Click += (s, e) => SyncWindow.Show(owner);
                    panel.Children.Add(setUp);
                    return;
                }
                panel.Children.Add(Ui.Text(Lang.T("Syncing through {0}", Syncing.Folder), 12.5, wrap: true));
                var last = Syncing.LastSynced;
                var problem = Syncing.ProblemText(Syncing.Problem);
                var status = Ui.Subtle(problem ?? (last == null ? Lang.T("Not synced yet.") : Lang.T("Last synced {0}.", last.Value.ToString("g"))), 12);
                if (problem != null) status.Foreground = (System.Windows.Media.Brush)owner.FindResource("WarnText");
                panel.Children.Add(status.Margin(0, 2, 0, 0));
                var row = Ui.Row();
                row.Margin = new Thickness(0, 8, 0, 0);
                var now = Ui.Small(Ui.Button(Lang.T("Sync now"), "IconSync", "SecondaryButton"));
                now.Click += async (s, e) =>
                {
                    now.IsEnabled = false;
                    await Syncing.Sync();
                    now.IsEnabled = true;
                };
                var again = Ui.Small(Ui.Button(Lang.T("Change..."), "IconFolder", "SecondaryButton"));
                again.Margin = new Thickness(8, 0, 0, 0);
                again.Click += (s, e) => SyncWindow.Show(owner);
                var stop = Ui.Small(Ui.Button(Lang.T("Stop syncing"), "IconClose", "SecondaryButton"));
                stop.Margin = new Thickness(8, 0, 0, 0);
                stop.Click += (s, e) =>
                {
                    if (Dialogs.Confirm(owner, Lang.T("Stop syncing on this PC? Its bookmarks and passwords stay, and so does the copy in the folder for your other PCs.")))
                        Syncing.TurnOff();
                };
                row.Children.Add(now);
                row.Children.Add(again);
                row.Children.Add(stop);
                panel.Children.Add(row);
            }
            Action changed = () => panel.Dispatcher.BeginInvoke(new Action(Fill));
            Syncing.Changed += changed;
            owner.Closed += (s, e) => Syncing.Changed -= changed;
            Fill();
            return panel;
        }
    }
}
