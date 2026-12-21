# YTM for Windows

An unofficial, native Windows client for YouTube Music, built with WinUI 3 and .NET.

> This project is not affiliated with, endorsed by, or sponsored by Google or YouTube.
> "YouTube" and "YouTube Music" are trademarks of Google LLC. The app talks to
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
- Lyrics, related tracks and a now-playing view
- Create, edit and reorder playlists; likes, subscriptions, saving albums and playlists
- Context menus, keyboard shortcuts (F1), and pasting `music.youtube.com` links into the search box
- Mini player, taskbar buttons, volume normalisation and audio quality settings
- Reports playback to your YouTube history, so recommendations keep learning

See [CHANGELOG.md](CHANGELOG.md) for what changed in each release, and
[docs/architecture.md](docs/architecture.md#roadmap) for ideas that come next.

## Install

1. Download `YtmWindows-<version>-win-x64.zip` (or `win-arm64`) from the
   [latest release](https://github.com/thiomains/ytm-windows/releases/latest).
2. Extract it to a folder of your choice and run `YtmWindows.exe`.

The app is not signed, so Windows SmartScreen may warn you on first start
("More info" → "Run anyway"). The download contains the .NET runtime and the Windows App SDK;
you only need the runtime requirements below. To remove the app, delete its folder and
`%LOCALAPPDATA%\YtmWindows`.

## Requirements

- Windows 10 version 2004 (build 19041) or later, x64 or ARM64
- [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (preinstalled on current Windows) for signing in
- [Deno](https://deno.com/) or [Node.js](https://nodejs.org/) on `PATH`, which yt-dlp needs for YouTube
- A Google account

[yt-dlp](https://github.com/yt-dlp/yt-dlp) is not part of this repository. The app downloads it
from the official GitHub releases on first use, verifies its SHA-256 checksum and updates it daily.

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

You sign in with Google in an embedded WebView2 window, or paste a cookie header.
Everything stays on your computer in `%LOCALAPPDATA%\YtmWindows`:

| Item | Content |
|---|---|
| `session.bin` | Session cookies, encrypted with Windows DPAPI |
| `WebView2\` | Browser profile used for signing in |
| `bin\` | yt-dlp |
| `settings.json` | Your settings |
| `streams.json` | Cached stream URLs (no cookies) |
| `log.txt` | Log file |
| `dumps\` | Raw API responses, only if `YTM_DUMP=1` is set |

Never attach a cookie header or raw dumps to an issue: they give access to, or describe, your account.

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) first. It covers the workflow,
commit messages (Conventional Commits with a DCO sign-off) and the code rules.
See [docs/architecture.md](docs/architecture.md) for how the code is organised and how to
create test fixtures without committing personal data. Report security problems as described in
[SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE)
