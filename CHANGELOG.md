# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Synced lyrics: the current line lights up and stays in view, a click on a line jumps there. The text glides from
  line to line in front of a soft light in the colours of the cover, and a small bar beside the line shows how long
  it lasts. The lyrics come from [LRCLIB](https://lrclib.net), a free community database, which receives the artist,
  title and length of the song when the lyrics tab is open. Without a match the plain text from YouTube Music shows
  as before. You can turn this off under **Settings → Playback → Synced lyrics**.

### Changed

- The panel on the player page (up next, lyrics, related) grows with the window, so lyrics are larger on big screens.

### Fixed

- Choosing a tab on the player page no longer clears the chosen tab of the queue panel, and the other way round.
- The label of the first tab is no longer cut off in the narrow queue panel in German.

## [0.2.2] - 2026-12-21

### Changed

- The volume slider opens in a small box around the speaker button, so the buttons next to it no longer jump aside.
- Thumbs up and down are filled when they are on (Windows 11; on Windows 10 they stay a white outline).
- On the player page the menu button shows the side bar on top of the page. Before, it folded the hidden side
  bar underneath and only the search box moved.
- Clearer icons for opening the mini player (picture in picture) and going back to the app (arrows outwards).

### Fixed

- Ctrl+Up/Down (volume), Ctrl+Left/Right (previous, next), Shift+Left/Right (seek) and Ctrl+Space also work after
  clicking a tile, a song row or a slider. Before, the focused list moved its selection instead.

## [0.2.1] - 2026-12-21

### Fixed

- The app no longer hangs and closes when the pointer moves over buttons after opening the player page
  (or over hover buttons in lists): button hover effects and fades no longer use a WinUI animation that crashed.

## [0.2.0] - 2026-12-21

### Added

- Setting "Play your queue before the rest of the list": songs from "Add to queue" then play right
  after the current song and the ones already queued, before the rest of the album, playlist or mix.
  Off by default, which keeps the previous order (after the list, before autoplay).
- Loading placeholders: pages show grey, pulsing shapes while they load instead of a spinning ring.
- Demo mode: `YTM_DEMO_DELAY=<ms>` holds every answer back to look at loading states.

### Changed

- New look modelled on the YouTube Music website: near-black window without Mica, Roboto and
  Outfit fonts, white primary buttons and pills, YouTube blue switches.
- The player bar moved to the bottom of the window, with a red progress line, a time tool tip and
  a volume slider that opens on hover.
- Own side bar that collapses to icons, search field and account in the title bar, and one library
  page with chips for playlists, songs, albums, artists and subscriptions.
- Tiles show play and menu buttons on hover; song rows show thumbs and a menu on hover and moving
  bars on the song that is playing.
- Album and playlist pages in two columns on wide windows, with a colour wash from the cover; the
  home page has the wash too and no title.
- Artist pages with a large header picture, Explore with entry tiles and chart places with trends,
  search results with a top result card, and history grouped by day.
- The now-playing page slides up from the player bar and shows where the queue was started from.
- Settings, sign-in page, dialogs, menus, notices and the mini player in the same dark style.
- Content is centred with a maximum width on wide windows; scroll bars are grey.
- Pages fade in instead of sliding, covers fade in once loaded and hover effects blend in.

## [0.1.0] - 2026-12-21

First public release.

### Added

- Sign in with Google in an embedded WebView2 window, or with a cookie header; the session is
  stored encrypted with Windows DPAPI and renewed silently when it expires.
- Home feed with mood chips, quick picks and personal mixes; pin to and remove from the speed dial,
  "Not interested" with undo.
- Search with suggestions, history, filters, spelling corrections, and `music.youtube.com` links
  pasted into the search box.
- Artist pages, albums, playlists, context menus, likes, subscriptions, and saving albums and playlists.
- Playback through yt-dlp (downloaded from the official releases, checksum verified, updated daily)
  with shuffle, repeat, autoplay, "start mix" and playback reporting to your YouTube history.
- Queue panel with reordering, autoplay section and chips, and saving the queue as a playlist.
- Lyrics, related tracks, a now-playing view and keyboard shortcuts (F1 lists them).
- Create, edit, reorder and delete playlists, and add or remove songs.
- Library with songs, playlists, albums, artists, subscriptions and history, each with sorting.
- Explore with new releases, charts by country, and moods and genres.
- Settings for audio quality, content language and region, start page, volume normalisation,
  playback reporting and prefetching.
- Mini player, taskbar thumbnail buttons and an app icon.
- User interface in English and German, switchable in the settings.
- Installer for x64 and ARM64 that installs per user without administrator rights, and a portable zip.
- Automatic updates from GitHub releases, installed on restart or when the app closes; can be turned
  off in the settings.

[Unreleased]: https://github.com/thiomains/ytm-windows/compare/v0.2.2...HEAD
[0.2.2]: https://github.com/thiomains/ytm-windows/compare/v0.2.1...v0.2.2
[0.2.1]: https://github.com/thiomains/ytm-windows/compare/v0.2.0...v0.2.1
[0.2.0]: https://github.com/thiomains/ytm-windows/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/thiomains/ytm-windows/releases/tag/v0.1.0
