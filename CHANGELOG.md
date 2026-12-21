# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Setting "Play your queue before the rest of the list": songs from "Add to queue" then play right
  after the current song and the ones already queued, before the rest of the album, playlist or mix.
  Off by default, which keeps the previous order (after the list, before autoplay).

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

[Unreleased]: https://github.com/thiomains/ytm-windows/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/thiomains/ytm-windows/releases/tag/v0.1.0
