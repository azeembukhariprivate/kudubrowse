# KUDUBROWSE

A private everyday web browser for Windows, built on Microsoft's WebView2 (Edge's engine): tabs, ad and tracker
blocking, passwords, importing from Chrome, rooms with separate logins.
Part of the KUDU family of free, open-source (MIT) Windows apps by Azeem Bukhari.

## Working with Azeem (the owner)

- **Branches:** work on `main` and push to `main`. Ask before creating any other branch.
- **New features:** first say what you understood, and ask your doubts and suggestions, one question at a time.
  Only start building when Azeem says "build".
- **Step by step:** Azeem asked for this app to be built one step at a time, stopping after each step to report,
  to keep the work small. Don't run ahead to the next step without being asked.
- **Look:** keep the app's current look. No redesigns unless asked.
- **About window credit:** "Made by Azeem, with Claude and ♥" (the heart in the accent colour). Keep it.
- **Commits:** author `Azeem Bukhari <12558389+azeembukhariprivate@users.noreply.github.com>`. Clear messages that say
  what changed and why. Don't put AI model names or versions in commits, code or docs.
- **Words:** the app's text, README and release notes use plain everyday words, not technical jargon.
- **Before pushing:** build and run the tests locally, and re-read the diff. After pushing, watch the GitHub Actions
  build until it's green; fix failures, never skip or disable a test to get green.

## The plan (agreed with Azeem)

1. Done (0.1): window, tabs, address bar with search engines, back/forward, new-window links as tabs, closed tabs,
   tabs restored next time (loaded when clicked), zoom, print, full screen, settings, about.
2. Done (0.2): ad and tracker blocking. `Core/Blocking/FilterEngine.cs` + `NetworkRule.cs` read the lists (rules it
   can't follow exactly are left out); `Views/Blocker.cs` checks every request (WebResourceRequested) and hides page
   parts (general CSS added at document creation, site rules at DOMContentLoaded). Lists come with the app (the build
   downloads them; not in git) and are fetched again every 4 days into `%LocalAppData%\KUDUBROWSE\Lists`.
   Pop-ups not started by a click are blocked; the shield button allows a site (its registrable domain).
3a. Done (0.3): bookmarks (`Core/Library/Bookmarks.cs`, bookmarks.json), history (`History.cs`, history.txt, 90 days),
   address-bar suggestions (`Suggestions.cs`), Chrome import (`ChromeImport.cs`: Bookmarks JSON; History via our own
   read-only `SqliteReader.cs`; tests use `tests/KUDUBROWSE.Tests/Fixtures/ChromeUserData`, made by
   `tools/make-chrome-fixture.py`), default-browser registration (`Core/ShellIntegration.cs`, HKCU only; Windows makes the
   person choose), welcome window. Open tabs from Chrome were left out (Chrome's session files aren't documented).
3b. Done (0.4): passwords. `Core/Passwords/Vault.cs` (one file, passwords.dat, encrypted with DPAPI for the user via
   `Views/PasswordStore.cs`; logins matched by exact origin, then same registrable domain and scheme),
   `PasswordTools.cs` (generator, weak check, Pwned Passwords k-anonymity, CSV import). `Views/PasswordScript.cs` runs in
   top-level pages: reports focused login boxes and sent logins; it's only sent a login after the person picks one in
   the browser's own WPF list (never automatic fill). `Verify` asks Windows Hello (UserConsentVerifier interop), else
   the Windows password (CredUI + LogonUser), then not again for a minute.
4a. Done (0.5): rooms (`Core/Rooms.cs`, rooms.txt; each room is a WebView2 profile, `ProfileName` = room id; tabs remember
   their room in the session file; pop-ups open in the opener's room), private windows (InPrivate; not saved, no
   history), downloads (`Views/Downloads.cs`, our own list instead of the engine's), sleeping tabs (TrySuspendAsync after
   10 minutes hidden), clearing a site's or all data (`BrowserRooms.ClearData` uses a hidden controller per room), one
   running copy (`Core/SingleInstance.cs`: a mutex and a named pipe per user; the second start hands its arguments over).
4b. Done (0.6): tab groups (`TabGroup` in `Views/MainWindow.Extras.cs`; saved as a 4th session column "name|colour"),
   side-by-side pages (`_pages` gets 3 columns and a GridSplitter; clicking into a half makes it current), reading mode
   (`Assets/Readability.js` 0.6.0, Apache-2.0, embedded; `Views/ReadingScript.cs` shows it in a closed shadow root over
   the page and strips anything that could run), whole-page screenshot (DevTools `Page.captureScreenshot`) and PDF
   (`PrintToPdfAsync`), "What KUDUBROWSE can do" (now part of About, `Views/AboutWindow.cs`), installer checks
   (WebView2 present; uninstalling asks before removing the person's data; CI installs and uninstalls).
   Released as 1.0.0 (README with the download button, docs/logo*.png from docs/logo.svg).
1.1: download manager. `Core/FastDownloader.cs` (the browser's own downloader: up to 6 pieces for files of 20 MB+, If-Range
   so a changed file starts again, retries, manual redirects asking `Cookies(uri)` for each address so cookies never go to
   another site), `Core/DownloadList.cs` (downloads.json; private windows' never saved), `Core/DownloadRules.cs` (sorting by
   type, safe and unique names, pieces). `Views/Downloads.cs` decides at DownloadStarting: big + site allows parts + same
   size -> cancel the engine's and fetch it ourselves; otherwise the engine (pause/resume via its operation). Own downloads
   get the mark and virus check through `Views/AttachmentServices.cs` (IAttachmentExecute, else Zone.Identifier).
   Cookies come from an open tab in the download's room or `BrowserRooms.Hidden`. Tests use `Views/TestServer.cs`.
1.2: a note under the downloads button when a download starts (`MainWindow.Notes.cs`, `Downloads.Started`); About
   KUDUBROWSE is one window (`AboutWindow.cs`: credit, licence, updates, features with "Try it"); updating by itself
   (`Core/AutoUpdate.cs` reads the latest release and takes only "KUDUBROWSE-x.y.z-setup.exe" from the app's own
   Releases page with GitHub's sha256 digest; `Views/Updater.cs` checks 20 s after start and daily, downloads to
   %LocalAppData%\KUDUBROWSE\Update, and after the last window closes runs the installer /VERYSILENT (installed copies
   only, found through the Inno uninstall key); the next start shows "Updated to ..."; Settings.CheckForUpdates switches
   it off).
1.3: muting tabs (`BrowserTab` speaker button, `SetMuted` -> CoreWebView2.IsMuted, Ctrl+M, kept as a 5th session column
   "muted"; "Always mute <site>" in the tab menu, `Settings.MutedSites`, applied at SourceChanged; the self-test turns
   off the autoplay rule with `Web.ExtraArguments` to play a test tone); tabs down the side (`Settings.TabsOnSide`,
   `MainWindow.PlaceTabs`: the same tab headers move into `_side`, a scrolling list left of the pages; row 0 hides).
1.4: find any tab (`Views/TabFinder.cs`, Ctrl+Shift+A, the menu and the tab menu: a borderless window over the browser
   listing the tabs of every window of the same kind (private with private) and the recently closed ones, filtered and
   ranked by `Core/TabSearch.cs`; Enter goes to the tab and brings its window forward, or reopens a closed one and
   takes it off `ClosedTabs` with `Take`). 1.4.1: once something is typed, a few bookmarks and pages from history too
   (history not in private windows), opened in a new tab.
1.5: video in a floating window (`Views/MainWindow.Video.cs`: `FloatVideo` marks the biggest (playing) video with
   `data-kudu-float` and adds a style showing only it, filling the page; the tab's WebView2 moves into a Topmost
   `FloatingVideo` tool window (Layout and sleeping skip floating tabs); the tab shows a "Bring it back" note; closing the
   small window puts the page back and removes the style; closing the tab or the browser window closes it).
1.6: dark pages (`Settings.DarkPages`: Off / WhenSiteHasIt / Always; `Core/DarkPages.cs`). Not off: the profile's
   PreferredColorScheme is Dark, so sites with their own dark look show it. Always: a document-created script (re-added
   on `DarkPages.Changed`, and run on the page shown now) inverts light pages (`invert(0.9) hue-rotate(180deg)` on html,
   pictures and videos inverted back), leaves pages whose own background is already dark, and skips sites on
   `Settings.LightSites` (tab menu "Don't darken <site>"). Menu "Dark pages" toggles Always/Off; Settings has all three.
1.7: two-step sign-in codes (`Core/Passwords/SignInCodes.cs`: RFC 6238 codes from a setup key or otpauth:// link,
   tested with the RFC's own examples; `Login.CodeKey`, kept in the encrypted vault, set with `Vault.SetCodeKey` from the
   passwords window after `Verify`). `PasswordScript` notices code boxes (autocomplete one-time-code, or otp/2fa-like
   names; one box or a box per digit) and posts "codefield"; `OnCodeField` lists this site's logins with a key and sends
   only the code ("fillcode") after one is picked. Filling a login also fills a code box on the same form.
1.7.1: copied passwords and sign-in codes don't linger (`Views/SecretClipboard.cs`: marked to stay out of Windows'
   clipboard history and the shared clipboard, cleared after 30 seconds or when the browser closes, unless something else
   was copied since).
1.8: other languages (the shared `Lang`/`LangUi` from kudu-common put each window into the chosen language as it's shown;
   texts built in code, such as the save-password bar, the passwords summary and the history count, are whole sentences
   through `Lang.T`). Web pages, search engine names and the block-list names stay as they are. Texts are in
   `src/KUDUBROWSE/Lang/<code>.txt`, made and checked with kudu-common's `tools/lang.py`; when adding or changing a text,
   add it to every language file (`tools/lang.py check ../kudubrowse`).
1.9: tab sets (`Core/TabSets.cs`, tabsets.txt: a "set" line, then the tabs as the session file writes them, `Session.Line`/
   `Parse`; `Views/MainWindow.TabSets.cs`: menu, save/put away, `AddSavedTabs` keeps rooms, groups and muting, and the
   `TabSetsWindow`), read later (`Core/ReadLater.cs`: whole pages as MHTML from DevTools `Page.captureSnapshot` in
   `ReadLater\`, list.txt; `Views/MainWindow.ReadLater.cs`; the library window's third tab), secure connections
   (`Core/SecureConnections.cs` decides; `Views/BrowserTab.Secure.cs` cancels an http navigation, tries https for 6 s,
   and shows a WPF warning in the page's place (`Layout`) with Go back / Open it anyway; local and allowed sites are
   left alone), clear when closing (`Core/ForgetOnClose.cs`, `Views/Forgetting.cs`: when the last window closes, every
   room's cookies and site data and/or history for the listed sites or all, through hidden controllers; `ForgetPending`
   finishes it at the next start if closing was cut short). None of these in private windows.
1.10: German and Tamil (the shared `Lang`, `de.txt` and `ta.txt`; Tamil is in the self-test's language steps).
1.11: site permissions (`Core/SitePermissions.cs`: kinds in everyday words and order, sites shown without their scheme,
   grouped by site, one site picked out with its other names (`Group(..., onlySite)`); `Views/SitePermissionsWindow.cs`:
   room chips, each room's answers read from its hidden page's profile (`GetNonDefaultPermissionSettingsAsync`) and
   changed or forgotten with `SetPermissionStateAsync` (Allow/Deny/Default); its rows are added after the window is shown,
   so their texts call `Lang.T`). Opened from Settings and from the shield ("What {site} may use", not in private windows).
1.12: open on your phone (`Core/QrCode.cs`: the app's own QR maker: UTF-8 bytes, level M, the smallest of the 40 sizes,
   the mask with the lowest penalty; tested square for square against python-qrcode (every size and mask matched; three
   kept as SHA-256); `AddressFor`: http/https only; `IsLocalAddress`: the "same Wi-Fi" note. `Views/PhoneCodeWindow.cs`:
   the code drawn dark on white whatever the theme, copy the address, save it as a PNG (10 pixels a square); from the
   menu, the tab menu and About). Nothing is sent: the phone reads the address from the screen.
1.13: sites as apps (`Core/SiteApps.cs`: apps.txt (id "app-N", name, address, room, shortcuts, where the window was),
   `SuggestName` from the page's title, `FreeShortcutPath` never replaces a file; `Core/IconFile.cs`: .ico with PNG
   pictures). `Views/SiteAppsWindow.cs`: `SiteAppsUi` (the picture from the page's favicon via `GetFaviconAsync`, else its
   first letter; shortcuts in the Start menu's "KUDUBROWSE apps" folder and on the desktop; `--remove-apps` from the
   uninstaller takes away only shortcuts that still start an app), `SiteAppMakeWindow`, `SiteAppsWindow`.
   `Views/SiteAppShell.cs`: IShellLink and the taskbar id (AppUserModelID "KUDUBROWSE.App.app-N" with relaunch command,
   name and picture) on the shortcut and the window. `Views/MainWindow.Apps.cs`: a `MainWindow` with `App` set (`--app id`,
   also handed over to the running copy): no tab strip, a read-only address, its own menu; `NewTab` and pop-ups go to
   `ForBrowsing()`; never in the saved tabs or closed tabs; `_sessionLoaded` keeps last time's tabs from being saved over
   when the browser was started as an app (its first browser window brings them back).
1.14: the same bookmarks and passwords on other PCs (`Core/FolderSync.cs`: one copy, "KUDUBROWSE sync.kbsync", in a folder
   the PCs share; `SyncKey`: PBKDF2-SHA256 (600,000 rounds, kept in the header; fewer than 100,000 refused) gives an
   AES-256 key and an HMAC-SHA256 key; `SyncFile.Open` checks every byte before decrypting; `SyncMerge`: three-way with
   the data at the last sync (bookmarks keyed by address or folder path, logins by site and user name, both changed:
   the later `Changed`; nothing removed when joining); `FolderSync.Run` also merges and removes the copies a cloud drive
   makes when two PCs write at once, and never writes over a copy it can't open). `Views/Syncing.cs`: the keys and the
   last sync's data kept with DPAPI (sync-keys.dat, sync-last.dat), never the sync password; syncs at start, 15 s after
   a change, when the copy changes (FileSystemWatcher), every 5 minutes and at closing; a change made during a sync is
   merged by the next one. `SyncWindow` sets it up (asks Windows first); Settings › Your other PCs.
1.15: Chrome extensions (`Core/Extensions.cs`: `ExtensionManifest` (names from `_locales`, pop-up and options pages,
   what it may do in plain sentences, `Powers`); `Crx.Unpack` checks a CRX3 package: its id must be the one asked for
   and come from the key that signed it (RSA SHA-256), CRX2 refused; `ExtensionFiles.Unzip` never writes outside its
   folder; `AddKey` puts the store key into manifest.json so it keeps its id; `ExtensionList`: extensions.txt).
   `Views/ExtensionsUi.cs`: the engine runs with `AreBrowserExtensionsEnabled`; each add is asked first
   (`ExtensionAskWindow`) and copied into `Extensions\<key>-<8 hex>`; `Prepare` brings each room's profile in step once
   per session (`InStep`: adds, turns on/off, and removes only ids it noted in extensions-removed.txt, as the engine has extensions
   of its own); never in private windows. No toolbar buttons: pop-up and
   options open as chrome-extension:// pages in a tab. Store downloads come from Google's update address only when the
   person adds one. Menu › Extensions, Settings and About.

1.16: commands for scripts (`Core/Commands.cs`: `--bookmarks` (`Flatten`: each with its folder path; `--search`, `--csv`,
   `--html`: `BookmarksHtml`, the usual Netscape bookmarks file), `--history` (`--search`, `--after`/`--before`
   yyyy-MM-dd, `--top`, `--csv`), `--read-later` (`--unread`, `--csv`), `--tab-sets`; read from `DataFolder` (the tests
   use their own), never changed, nothing sent; CSV fields that look like formulas get a ' first (titles come from web
   pages). Exit 0 listed, 1 none, 2 wrong command line, 3 couldn't. Built on the shared `ScriptArgs`/`ScriptOutput`
   (kudu-common's `Core/Scripting.cs`); `Program.Main` runs it first (no window, nothing handed to a running copy).
   `cli/` is kudu-common's console helper, built in the workflow as `KUDUBROWSE.com` and tried from PowerShell and a
   batch file. Output stays in English.

Versions below 1.0 are built and tested by CI but never released (see "Is this a new version?" in the workflow).

## How the app is built

- .NET Framework 4.8 WPF app. The screens are built in C# (no XAML compiler); the themes (`Themes/Light.xaml`,
  `Dark.xaml`, `Styles.xaml`) are XAML loaded at startup as embedded resources, using resource keys such as `Accent`,
  `Text`, `SurfaceBg`. Use the helpers in `Controls/Ui.cs` and existing keys rather than hard-coded colours.
- Pages are WebView2 controls (`Views/BrowserTab.cs`), one per tab, made the first time a tab is shown. All tabs share
  one engine and profile (`Views/Web.cs`, `%LocalAppData%\KUDUBROWSE\Profiles\Default`).
- Logic that doesn't need Windows lives in `Core/` (address bar, session) and is tested by `tests/KUDUBROWSE.Tests`
  (a .NET 8 console program).
- `KUDUBROWSE.exe --self-test` drives the real browser on Windows with test pages it makes itself, using its own
  profile and session file (GitHub Actions runs it, keeping screenshots as a build download). Add a self-test step
  for new screens and features.
- Settings live in `HKEY_CURRENT_USER\Software\KUDUBROWSE`; a portable copy (1.17: `KUDUBROWSE.portable` next to the
  exe, put in the portable zip by the workflow) keeps them in `Data\settings.txt` and its files in `Data\` (shared
  `Core/Portable.cs`: `SettingsStore`, `Portable.Place`; its first start brings this PC's settings and files, leaving
  out `AppInfo.PortableLeaveOut`: the web pages' own data (sign-ins to sites, which stay with the PC), the block lists
  and updates, which are fetched again). The Inno Setup installer (`installer/KUDUBROWSE.iss`) installs per user,
  without administrator rights.
- The browser itself collects nothing. Never add anything that sends data about the user.

```
dotnet run --project tests/KUDUBROWSE.Tests -c Release
dotnet build src/KUDUBROWSE/KUDUBROWSE.csproj -c Release -o out/KUDUBROWSE
out\KUDUBROWSE\KUDUBROWSE.exe --self-test        (Windows only)
```

## Shared code (kudu-common)

The files listed in `.kudu-common` (the look and controls in `Controls/`, `Core/Admin.cs`, `AppInfo.cs`, `Args.cs`,
`ThemeManager.cs`, `Unelevated.cs`, `UpdateChecker.cs`, `Views/Dialogs.cs`, `Views/Screenshots.cs`, ...) are copied from
[kudu-common](https://github.com/azeembukhariprivate/kudu-common) and start with a comment saying so.
**Don't edit them here**: change them in kudu-common, then run `python sync.py ../kudubrowse` there and commit both
repos. The build fails when a copy differs from kudu-common. App-specific details go in `Core/AppDetails.cs`.

## Releasing

1. Raise `<Version>` in `src/KUDUBROWSE/KUDUBROWSE.csproj` (and `MyAppVersion` in `installer/KUDUBROWSE.iss`).
2. Commit and push to `main`.
3. GitHub Actions (`.github/workflows/build.yml`, Windows) tests and builds the app. When no release exists yet for that
   version it creates the `v` tag and publishes the installer and portable zip on the Releases page, plus a copy named
   `KUDUBROWSE-setup.exe`.
