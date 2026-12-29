# YTM for Windows

An unofficial, native Windows client for YouTube Music, built with WinUI 3 and .NET.

<p align="center">
  <img src="docs/images/home.png" alt="Home page with mood chips, speed dial and playlists from the library" width="820">
</p>

> This project is not affiliated with, endorsed by, or sponsored by Google or YouTube.
> "YouTube" and "YouTube Music" are trademarks of Google LLC, "Discord" is a trademark of Discord Inc. The app talks to
> undocumented internal APIs, which can change or break at any time, and using it may
> violate the YouTube Terms of Service. Use it at your own risk.

The user interface is available in English and German. Content (shelf titles, charts) follows
the language and region of Windows, or the ones you choose in the settings.

## Features

- Home feed with mood chips, quick picks and personal mixes
- Search with suggestions, history, filters and spelling corrections
- Artist pages, albums, playlists, and a library with songs, subscriptions and history
- Explore: new releases, charts and moods and genres
- Queue with reordering, shuffle, repeat, autoplay and "start mix", saved as a playlist if you like
- Synced lyrics that follow the song (plain text where there are none), related tracks and a now-playing view
- Create, edit and reorder playlists; likes, subscriptions, saving albums and playlists
- Context menus, and pasting `music.youtube.com` links into the search box
- Three designs to choose from, see [Look](#look)
- Works with the keyboard alone, with contrast themes and with larger text, see [Accessibility](#accessibility)
- Keeps playing in the notification area when you close the window, if you turn it on
- Songs start quickly: those on the screen are prepared ahead, and the beginnings of songs are kept on disk
- Waits when the connection is lost, and goes on at the same place
- Mini player, taskbar buttons, media keys, volume normalisation and audio quality settings
- Reports playback to your YouTube history, so recommendations keep learning
- Shows the playing song on your Discord profile, if you turn it on
- The YouTube Music app on your phone as a remote control, if you turn it on (a test, tried with an iPhone and an Android phone)
- Installer with automatic updates; nothing else has to be installed by hand

See [CHANGELOG.md](CHANGELOG.md) for what changed in each release.

<table>
  <tr>
    <td><img src="docs/images/album.png" alt="Album page while a song is playing"></td>
    <td><img src="docs/images/now-playing.png" alt="Now playing view with large cover and lyrics"></td>
  </tr>
  <tr>
    <td align="center">Album page</td>
    <td align="center">Now playing with lyrics</td>
  </tr>
</table>

The screenshots show the app's demo mode: every name, cover and lyric in them is made up.

## Look

The app has three designs. It asks on the first start, and you can switch at any time under **Settings → Appearance → Design**.

*YouTube Music*, the default, follows the dark look of the website, built with native WinUI controls:

- A near-black window with a side bar that collapses to icons, a search field in the title bar and
  the player bar at the bottom with a thin red progress line
- Album, playlist and home pages tinted with a colour wash taken from the cover
- Tiles that show play and menu buttons on hover, song rows with thumbs and a menu, and moving bars
  on the song that is playing
- A now-playing page that slides up from the player bar, with up next, lyrics and related songs
- Lyrics that glide from line to line
- Grey placeholders while a page loads, soft fades instead of sliding pages

The other two:

- *Islands*: rounded panes, large buttons and colours taken from the cover of the album, playlist or artist you look at
- *Floating*: close to Apple Music, with large titles, a slim floating player bar, and albums that colour the whole window

<table>
  <tr>
    <td><img src="docs/images/islands.png" alt="Album page in the design Islands"></td>
    <td><img src="docs/images/floating.png" alt="Album page in the design Floating"></td>
  </tr>
  <tr>
    <td align="center">Islands</td>
    <td align="center">Floating</td>
  </tr>
</table>

The fonts Roboto, Outfit and Roboto Flex come with the app, all under the SIL Open Font License (see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)). The app uses its own logo mark and no YouTube logos or brand fonts.

## Accessibility

- **Keyboard:** every page, menu and dialog can be used without a mouse, and the focus is always to be seen. F6 goes from area to area, F1 lists
  all shortcuts.
- **Screen readers:** buttons, rows and places of the page have names, states such as *liked* or *repeat one* are said, and the next song and notices
  are read out.
- **Contrast themes** of Windows apply to all three designs and to the installer, at once.
- **Text size** of Windows: every page is checked at 200 %, the most used ones also at the largest step, 225 %.
- With the **animation effects** of Windows off, nothing moves.

Developers check this with a [tool](docs/architecture.md#uicheck) that presses keys and reads names and states like a screen reader, with an imitated contrast theme
and text size. As far as we know, nobody who depends on a screen reader has tried the app yet. If something is in your way, please
[open an issue](https://github.com/thiomains/ytm-windows/issues).

## Install

Download `ytm-windows-win-x64-Setup.exe` (or `win-arm64` for ARM devices) from the
[latest release](https://github.com/thiomains/ytm-windows/releases/latest) and run it. It installs
for your user only, without administrator rights, and adds shortcuts to the Start menu and the desktop.
Under **Options** you can choose another folder or leave out the desktop shortcut. The download contains
the .NET runtime and the Windows App SDK, and the app fetches the rest by itself (see [Requirements](#requirements)).

On the first start you pick a design and a few settings, then you sign in.

<p align="center">
  <img src="docs/images/setup.png" alt="Installer with a preview of the app" width="720">
</p>

The installed app keeps itself up to date: it looks for a new release in the background and
installs it when you restart or quit the app. You can turn this off or check by hand under
**Settings → Updates**.

For scripts, `ytm-windows-win-x64-Setup.exe --silent` installs without a window, and `--installto <folder>` chooses
the folder. It takes a new or empty folder or the one with the app in it; without `--installto` it updates the app where it is.
The exit code is 0 if everything went well, 5 if the folder cannot be written to, 87 for a wrong argument, 112 if the disk is full,
145 if the folder holds other files, and 1 for anything else. `--log <file>` says more.

Prefer no installer? `ytm-windows-win-x64-Portable.zip` runs from any folder, but does not update
itself.

### Closing the window

Closing the window ends the app. If the music should play on, turn on **Settings → Startup and window → Keep playing in the
notification area when closed**. A symbol beside the clock then opens the window with a click, and a right click shows a menu
with the song, the miniplayer and **Quit**.

The app runs only once: starting it again brings the window that is already there to the front.

### Windows SmartScreen warning

The installer is not code-signed yet, so Windows will most likely stop it the first time with
**"Windows protected your PC"**. That does not mean that Windows has found something: it does not know the file and cannot say
who made it. You can check that your download is the file from the release page. This shows its checksum:

```powershell
Get-FileHash .\ytm-windows-win-x64-Setup.exe
```

Compare it with the line for this file in `SHA256SUMS-win-x64.txt` on the
[release page](https://github.com/thiomains/ytm-windows/releases/latest); upper and lower case do not matter. If it differs, delete
the file and download it again. The same checksum means that the file has not changed on the way, no more than that: whether you
trust the project is up to you. The source code and the
[workflow that builds the releases](.github/workflows/release.yml) are public.

If you want to go on, click **More info**, check that the app is `ytm-windows-win-x64-Setup.exe`
and click **Run anyway**. This happens only once: updates install without a warning. With the portable
zip the warning appears when you first start `YtmWindows.exe`.

On some PCs with Windows 11, [Smart App Control](https://support.microsoft.com/windows/smart-app-control-frequently-asked-questions-285ea03d-fa88-4d56-882e-6698afdb7003)
is on. It can block unsigned apps completely, without **Run anyway** and without an exception for a single app. The app does not
run on such a PC for now. We do not recommend turning off the protection of your PC for it.

### Code signing policy

Signed releases are on the [roadmap](#roadmap). The [code signing policy](docs/code-signing.md) says what will be signed, by whom
and who approves it.

### Uninstall

Use **Settings → Apps → Installed apps** in Windows. A check box lets you delete your data in
`%LOCALAPPDATA%\YtmWindows` (sign-in, settings, yt-dlp, Deno) as well; by default it is kept.

## Requirements

- Windows 11, or Windows 10 version 2004 (build 19041) or later, x64 or ARM64. Not all of it has been tried, see [below](#what-has-been-tried)
- [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) for signing in. Windows 11 has it, most PCs with Windows 10 as well;
  if it is missing, the sign-in page links to it
- A Google account
- About 400 MB of free disk space: 230 MB for the app and 150 MB for the tools below. The beginnings of songs take up to 1 GB more; you can set less

[yt-dlp](https://github.com/yt-dlp/yt-dlp) is not part of this repository. The app downloads it
from the official GitHub releases on first use, verifies its SHA-256 checksum and updates it daily.

yt-dlp needs a JavaScript runtime for YouTube. If you have [Deno](https://deno.com/) 2.3 or later or
[Node.js](https://nodejs.org/) 22 or later, the app uses that. Otherwise it downloads Deno (over 40 MB)
from its official GitHub releases on the first start, verifies the checksum as well and looks for a newer version
once a month. You do not have to install anything yourself.

### What has been tried

| | State |
|---|---|
| Windows 11, x64 | The app is made on it and used every day |
| Windows 11, ARM64 | Only by a script on a server: install, start in all three designs, run yt-dlp and Deno, uninstall. Nobody has heard music from it on a real device yet |
| Windows 10 | **Not tried yet.** The code avoids what Windows 10 lacks, such as some symbols |
| Account with Premium | Used every day |
| Account without Premium | Only tried without an account, where YouTube makes the app wait for the ads as well (a few seconds before a song starts) |
| Phone as remote control | iPhone, Android |

If something does not work on your system, or if it does and is not in this table, please [open an issue](https://github.com/thiomains/ytm-windows/issues).

## Build and run

Building needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build YtmWindows.slnx
```

```powershell
.\src\YtmWindows.App\bin\x64\Debug\net10.0-windows10.0.22621.0\win-x64\YtmWindows.exe
```

Run the tests:

```powershell
dotnet test tests/YtmWindows.Core.Tests
```

## Signing in and local data

[PRIVACY.md](PRIVACY.md) lists what the app sends, where, and how to turn it off.

You sign in with Google in an embedded WebView2 window, or paste a cookie header.
Everything stays on your computer in `%LOCALAPPDATA%\YtmWindows`:

| Item | Content |
|---|---|
| `session.bin` | Session cookies, encrypted with Windows DPAPI |
| `WebView2\` | Browser profile used for signing in |
| `bin\` | yt-dlp, the app's small plugin for it and, if the PC has no JavaScript runtime, Deno |
| `settings.json` | Your settings |
| `screen.bin` | The ID under which phones find the app, encrypted with Windows DPAPI (only with phone control on) |
| `streams.json` | Cached stream URLs (no cookies) |
| `songs\` | The first seconds of songs, so that they start at once (up to 1 GB, adjustable) |
| `log.txt` | Log file |
| `dumps\` | Raw API responses, only if `YTM_DUMP=1` is set |

If you turn on **Settings → Playback → Show the playing song on Discord** (off by default), the app passes the
title, artist, album, cover address and song link of what is playing to the Discord app on your computer.
Discord then shows them to the people who can see your activity. Nothing else is sent, and you do not sign in
to Discord.

If you turn on **Settings → Playback → Control with your phone (test)** (off by default), the YouTube Music app on a
phone in the same network lists your computer in its cast menu and controls the playback. While it is on, everyone in
your network can ask to do that, and the app asks you once for every new phone. What it calls itself and its ID are kept
in `settings.json`. A blocked phone can still connect, but nothing it does has an effect; as long as it stays connected, the
other phones cannot control anything either. The app signs in to YouTube as a television, without your account; the commands, the playing
song and the name in the cast menu go through YouTube's servers. That name is *YTM* and the name of your computer until
you type in another one below the switch. YouTube does not document this, so it can stop working at any time. The
ordinary YouTube app cannot connect.

Synced lyrics come from [LRCLIB](https://lrclib.net), a free community database. While the lyrics tab is
open, the app sends it the artist, title and length of the current song, and nothing about you or your
account. As LRCLIB asks, it also names itself with its version, its ID there (the same for everyone) and a link to
this project. You can turn synced lyrics off under **Settings → Playback → Synced lyrics**.

For a bug report, use *Settings → Help and about → Report a problem*: it shows the versions and the end of the log without personal data.
Never attach a cookie header, raw dumps or `log.txt` itself to an issue: they give access to, or describe, your account.

## Roadmap

- [ ] Try the app on Windows 10 and on a real ARM64 device
- [ ] Publish on winget
- [ ] Signed installer and app, so that SmartScreen no longer warns
- [ ] More languages (translations are welcome, see [CONTRIBUTING.md](CONTRIBUTING.md#translations))

What is already there is under [Features](#features), and what came with which version in the [changelog](CHANGELOG.md).

Not planned: podcasts, comments, uploads, casting to other devices, account switching and a video view.

Have an idea? [Open an issue](https://github.com/thiomains/ytm-windows/issues) and describe it.

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) first. It covers the workflow,
commit messages (Conventional Commits with a DCO sign-off) and the code rules.
See [docs/architecture.md](docs/architecture.md) for how the code is organised and how to
create test fixtures without committing personal data. Report security problems as described in
[SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE)
