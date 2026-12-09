<p align="center">
  <img src="docs/logo-512.png" alt="KUDUBROWSE logo" width="128">
</p>

<h1 align="center">KUDUBROWSE</h1>

<p align="center">A private everyday web browser for Windows. Every site works as it does in Chrome or Edge, with ads, trackers, cookie banners and pop-ups blocked, a built-in password manager, and rooms that keep your logins apart. No account, and nothing about you is collected. Free and open source.</p>

<p align="center">
  <a href="https://github.com/azeembukhariprivate/kudubrowse/releases/latest/download/KUDUBROWSE-setup.exe"><img src="https://img.shields.io/badge/Download-KUDUBROWSE%20for%20Windows-0E8C7E?style=for-the-badge" alt="Download KUDUBROWSE for Windows"></a>
  <br>
  <sub>The installer for Windows 10 and 11, always the latest version · <a href="https://github.com/azeembukhariprivate/kudubrowse/releases/latest">portable zip and what's new</a></sub>
</p>

---

## What makes it different

- **Rooms**: keep separate logins side by side, like your personal and work email, each in its own room with its own colour. Sites in one room can't see the cookies and logins of another. Start with Personal and Work, and add as many as you like.
- **No account, nothing collected**: KUDUBROWSE sends nothing about you anywhere. Your tabs, history, bookmarks and passwords stay on your PC.
- **Ads, trackers, cookie banners and pop-ups blocked**, built in, with nothing to add. It uses the public EasyList, EasyPrivacy and EasyList Cookie List, fetched again every few days. The shield button shows what was stopped on the page, and lets a site off if it doesn't work properly.
- **Passwords filled only when you pick them**: a saved login goes into a page only after you choose it from the browser's own list next to the box, so a page can't take your passwords. They're locked to your Windows account, and showing or copying one asks for Windows Hello (or your Windows password) first. A copied password or sign-in code is kept out of Windows' clipboard history and is taken off the clipboard again after half a minute.
- **Leaked password check**: finds saved passwords that have turned up in known data leaks. Only the first 5 characters of a scrambled copy of each password are sent, never the password itself.
- **Moving from Chrome**: brings over your bookmarks and history, and your passwords from the file Chrome saves them to (the file is deleted afterwards). Chrome's own files are only read, never changed.
- **Sleeping tabs**: tabs you haven't looked at for 10 minutes rest and use almost no processor and less memory. They wake up when you click them; tabs playing sound stay awake.

## Everyday features

- **Tabs**: open, close and reopen closed tabs (Ctrl+Shift+T), switch with Ctrl+Tab or Ctrl+1 to Ctrl+9. The tabs you had open come back next time and load when you first click them, so starting stays quick.
- **Tab sets**: put a window's tabs away under a name, like "Work" or "Trip planning", and open them all again later, in the same window or a new one (Menu › Tab sets).
- **Read later**: keep a page on your PC, whole, with its pictures, and read it later even without the internet (Menu › Save for reading later; find them again in Menu › Read later).
- **Secure connections**: an address starting with http:// is opened with a secure connection (https) when the site has one. When it hasn't, you're warned before the page opens, and can go back or open it anyway. Sites on your own PC and home network are left alone.
- **Site permissions**: see what each site may use (your camera, microphone, location, notifications and the like), room by room. A site always asks you first; here you can change your answer, or forget it so the site asks again next time, one at a time or everything for a site at once. Open it from Settings, or from the shield for the site you're on ("What … may use").
- **Forget sites when closing**: the browser can forget the cookies (which signs you out), and the history if you like, of the sites you choose, or of every site, when you close it. Right-click a tab, or see Settings › When the browser closes.
- **Two-step sign-in codes**: keep a site's sign-in key with its saved password (Passwords › ⋯ › Add a sign-in code), and the browser makes the 6-digit codes that change every 30 seconds, as an authenticator app does, offering the code in the site's code box and filling it with the password.
- **Dark pages**: show websites in dark colours. Sites with a dark look of their own show it, and with "Always dark" light pages are made dark too, while pictures and videos keep their colours; any site can be left light (right-click its tab).
- **Video in a floating window**: keep watching a video in a small window that stays on top of your other windows (in the menu, or right-click a tab); close it to put the page back in its tab.
- **Find any tab**: press Ctrl+Shift+A and type a few words of a tab's title or address to find it among the tabs in every window, the ones you closed lately, your bookmarks and your history; Enter goes straight to it.
- **Tabs down the side**: the tabs can be listed down the left of the window instead of along the top (in the menu, or Settings), handy with many tabs.
- **Tab groups**: put tabs in a named, coloured group and fold it away to just its name (right-click a tab).
- **Two pages side by side** in one window, with a line between them you can drag (right-click a tab).
- **The address bar**: type an address or words to search for, with Google, Bing, DuckDuckGo, Brave Search or Startpage. It suggests pages from your bookmarks and history as you type.
- **Bookmarks** (the star, Ctrl+D) with folders and a bookmarks bar, and **history** by day, kept for 90 days. Both can be searched (Ctrl+Shift+O, Ctrl+H).
- **Reading mode** (F9): just the article as clean text, in light, sepia or dark, at the text size you like.
- **A picture of the whole page**, not just the part on screen (Ctrl+Shift+S), and **saving a page as PDF**.
- **Sites as apps**: keep a site like WhatsApp or Gmail in a window of its own, with its own button and picture on the taskbar, and a shortcut in the Start menu (and on the desktop if you like). Open the site, then Menu › Make this site an app. Links to other places open in the browser; Menu › Site apps lists them, and removing one takes its shortcuts away. To keep one on the taskbar, right-click its button there and choose Pin to taskbar.
- **The same bookmarks and passwords on your other PCs**, without an account: Settings › Your other PCs keeps an encrypted copy in a folder your PCs share (OneDrive, Google Drive, a USB stick or a NAS), locked with a sync password you choose and type on each PC. Bookmarks and passwords added, changed or removed on one PC reach the others; the browser itself sends nothing anywhere. The copy is encrypted with AES-256 and checked before it's opened, and the sync password is never kept.
- **Chrome extensions**: add dark modes, spell checkers, translators and more from the Chrome Web Store (paste the extension's address) or from a folder. Before anything is added you're told what it will be able to do, and a package whose signature doesn't match is refused. An extension's pop-up and options open in a tab. Extensions don't run in private windows.
- **Open a page on your phone**: the page's address as a QR code to point your phone's camera at (Menu › Open on your phone, or right-click a tab). The code is made on your PC; nothing is sent anywhere. Save it as a picture if you like.
- **Mute a tab**: a speaker shows on tabs playing sound; click it (or Ctrl+M) to mute that tab, which stays muted next time. Right-click a tab to always mute a noisy site.
- **Private windows** (Ctrl+Shift+N): no history is kept, and sites' cookies are forgotten when the window closes.
- **A download manager** (Ctrl+J). When a download starts, a small note under the downloads button says so; click it to see your downloads.
  - **Big files come faster**: files over 20 MB are fetched in up to six pieces at the same time when the site allows it, with your login for that site, and get the same "from the internet" mark and virus check as other downloads.
  - **Pause and carry on**, even after closing the browser or restarting the PC; **try again** when a download stops part way, from where it stopped when the site allows it. Dropped connections are tried again by themselves.
  - **The list is kept** for next time (not for private windows), with the speed and the time left while files arrive.
  - **Choose where files go**: a folder of your own, ask each time, or **sorted into folders by type** (Pictures, Music, Videos, Documents, Archives, Programs). A file already there is never replaced.
  - Files that can run programs ask before opening.
- **Clear a site's cookies and data** from the shield button, or the history and every room's site data from Settings.
- **Default browser**: can be chosen in Windows' Default apps, and links clicked in other apps open as a new tab in the browser that's already open.
- **About KUDUBROWSE** (in the menu) has everything in one place: who made it, its version and updates, and all of the above with a "Try it" button for each.
- **Updates itself**: once a day it looks for a new version, downloads it quietly, checks it against GitHub's checksum, and installs it when you close the browser; the next time you open it, it says what it was updated to. It can be switched off in Settings. (A copy run from the portable zip isn't changed; it just says when a new version is out.)
- **For scripts**: `kudubrowse --bookmarks`, `--history`, `--read-later` and `--tab-sets` list what the browser keeps, without a window, and can save your bookmarks as a file other browsers bring in (see [Command line](#command-line-for-scripts)).
- **In your language**: English, Malayalam (മലയാളം), Hindi (हिन्दी), Tamil (தமிழ்), Spanish, French, German and Arabic (with the windows mirrored for right-to-left). KUDUBROWSE starts in the same language as Windows when it has it; choose another in Settings. Web pages themselves are shown as the sites make them.
- Zoom, print, full screen (F11), and light and dark looks that follow Windows.

## Download

**[Download the installer](https://github.com/azeembukhariprivate/kudubrowse/releases/latest/download/KUDUBROWSE-setup.exe)** (`KUDUBROWSE-setup.exe`, always the latest version), or get any of these from the [Releases page](https://github.com/azeembukhariprivate/kudubrowse/releases/latest):

- `KUDUBROWSE-x.y.z-setup.exe` installs KUDUBROWSE for your Windows account (no administrator rights needed to install).
- `KUDUBROWSE-x.y.z-portable.zip` runs without installing: unzip it anywhere (a USB stick, say) and open `KUDUBROWSE.exe`. It keeps its settings and everything it saves in a `Data` folder next to it, so nothing is left on the PC. The first time, it brings along the settings and files KUDUBROWSE already has on that PC. Sign-ins to websites stay with the PC, and saved passwords are locked to your Windows account, so on another PC they're set aside, not lost (use "Your other PCs" in Settings to take them along). (Delete `KUDUBROWSE.portable` to have it use Windows' usual places instead.)

Requires Windows 10 or 11. Pages are shown by Microsoft Edge WebView2, the engine that is part of Windows 10 and 11 and is kept up to date by Windows (on older copies of Windows 10 it can be [installed for free from Microsoft](https://go.microsoft.com/fwlink/p/?LinkId=2124703); the installer tells you if it's missing). Uninstalling asks before removing your bookmarks, history, passwords and settings.

## Command line, for scripts

`KUDUBROWSE.com`, next to `KUDUBROWSE.exe`, runs commands without opening a window, prints what it finds and ends with
an exit code, so it works in batch files, PowerShell scripts and scheduled tasks. In a console, typing `kudubrowse` in
its folder finds it first (installed: `"%LOCALAPPDATA%\Programs\KUDUBROWSE\kudubrowse"`). The commands only read the
browser's own files on your PC: they change nothing, and send nothing anywhere.

```
kudubrowse --bookmarks                                 every bookmark, with its folder
kudubrowse --bookmarks --html bookmarks.html           saved as a bookmarks file other browsers can bring in
kudubrowse --history --search recipes --top 0          every page visited with "recipes" in its title or address
kudubrowse --history --after 2026-03-01 --csv h.csv    pages visited since 1 March, saved as a spreadsheet
kudubrowse --read-later --unread                       pages kept to read later and not opened yet
kudubrowse --tab-sets                                  the saved tab sets and their pages
kudubrowse --help                                      every option
```

The exit code is 0 when something was listed, 1 when there was nothing, 2 when the command line was wrong and 3 when it
couldn't be done. History is saved every half minute while the browser is open, so the newest pages can take a moment
to show. What it prints is in English, whatever language KUDUBROWSE is in, so scripts can read it.

## Privacy

KUDUBROWSE itself collects nothing and has no account. Apart from the sites you visit, it only connects to:

- the block lists' websites, every few days, to fetch new copies of the lists;
- the sites you download big files from, to fetch them in pieces (with only that site's own cookies);
- Pwned Passwords, only when you press *Check for leaks* (5 characters of each scrambled password are sent);
- the search engine you chose, when you search from the address bar;
- GitHub, once a day, to look for a newer version and download it (can be turned off in Settings).

## Build from source

You need the [.NET SDK](https://dotnet.microsoft.com/download) (8 or later). The screens are built in C# and the themes are loaded at startup, so the project builds with `dotnet` on any operating system; the app itself runs on Windows.

```
dotnet run --project tests/KUDUBROWSE.Tests -c Release
dotnet build src/KUDUBROWSE/KUDUBROWSE.csproj -c Release -o out/KUDUBROWSE
out\KUDUBROWSE\KUDUBROWSE.exe --self-test        (Windows only)
```

The tests check the address bar, saving tabs (with their rooms and groups), the ad blocker (with made-up rules and the real lists, when the build has downloaded them into `src/KUDUBROWSE/Lists`), bookmarks, history, suggestions, the download manager (against a small web server on the computer that serves files in pieces, slowly, or dropping the connection), reading Chrome's bookmarks and history (from a made-up Chrome folder in `tests/KUDUBROWSE.Tests/Fixtures`), passwords and the leak check, syncing through a folder (the encrypted copy, every changed byte caught, and merging what each PC added, changed or removed), Chrome extensions (what each may do, and packages refused for a wrong signature, a changed byte or a stranger's key), rooms, the one-running-copy hand-over, and QR codes (square for square the same as another QR maker's). `--self-test` opens the real browser with test pages it makes itself, using its own profile, and uses it: addresses, links, back and forward, pop-ups, closed tabs, zoom, blocking, history, bookmarks, bringing things from Chrome, saving and filling passwords, rooms and private windows, downloads (a big file in pieces, paused and carried on, the site's cookies, the "from the internet" mark, sorting, trying again after a restart), sleeping tabs, tab groups, side by side, reading mode, the whole-page picture and PDF, the QR code for your phone, sites as apps (their shortcuts, taskbar button and picture), syncing with another PC through a folder, adding, turning off and removing an extension, the default browser, tabs coming back and every window in both themes; it writes `self-test.log` and exits. To build the installer, install [Inno Setup 6](https://jrsoftware.org/isinfo.php) and compile `installer/KUDUBROWSE.iss`.

### Shared code

Some files (the look, dialogs, the update check, administrator helpers) are shared by the KUDU apps and come from
[kudu-common](https://github.com/azeembukhariprivate/kudu-common); each starts with a comment saying so, and `.kudu-common`
lists them. You don't need kudu-common to build this app, but change those files there, not here: the build checks that
they match.

## Publishing a new version

1. Change `<Version>` in `src/KUDUBROWSE/KUDUBROWSE.csproj` (and `MyAppVersion` in `installer/KUDUBROWSE.iss`).
2. Commit and push to `main`.
3. GitHub Actions tests and builds the app. When no release exists yet for that version, it creates the `v` tag and publishes the installer and portable zip on the Releases page. Pushes that keep the same version only build.

## License

[MIT](LICENSE) · Made by Azeem, with Claude and ♥. See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

KUDUBROWSE is not affiliated with Microsoft or Google. Edge, WebView2 and Windows are names of Microsoft Corporation; Chrome is a name of Google LLC.

The names and logos aren't part of the licence: a changed copy needs a name and logo of its own. See [TRADEMARKS.md](TRADEMARKS.md).
