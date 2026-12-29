# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.9.1] - 2026-12-29

### Added

- A new phone has to be allowed before it can control the playback. A declined one is ignored and does not ask again. Phones that were used
  before have to be allowed once.
- *Settings → Cast*, a section of its own for what was called *Control with your phone (test)*: the name of the PC and a table of the phones,
  with who is connected and who is allowed.
- Contrast themes of Windows: all three designs take the colours of the theme, without those of a cover, and follow a change at once.
  The installer does so as well.
- Everything can be reached with the keyboard. F6 goes from area to area, Alt+Shift+↑/↓ moves a song in the queue and in your
  playlists, Del removes it, Esc closes the queue and the miniplayer. F1 lists all shortcuts.
- Screen readers say what a button shows only by its colour (liked, shuffle, repeat, selected, open), which song is playing and which is
  not available, and read out the next song, notices and what a shortcut has done. Titles are headings.
- The larger text of Windows (up to 225 %) no longer cuts off the search box, tabs, labels and buttons. The miniplayer and the installer grow as
  a whole.

### Changed

- Behind albums (*YouTube*, *Floating*) and on the player page of *Floating*, yellow, green and turquoise covers give a darker colour, so that
  grey texts can be read. The picture of an artist fades out a little earlier.
- The app is registered at LRCLIB, where the synced lyrics come from, and sends its ID there (the same for everyone). When LRCLIB has too many
  requests, the app waits for as long as it asks for and shows the plain text until then.

### Fixed

- After a click Space pauses and resumes the music, also after coming back from another program. Before, it pressed again what was clicked last,
  for example started the playlist from the beginning. A button that was reached with the keyboard still takes Space, and so do switches and
  lists to choose from. With a screen reader Space always presses what has the focus.
- After opening an album or an artist with the keyboard, the focus is on the new page and no longer at the other end of the window; on the way
  back it returns to the entry. The page below the open player page no longer takes the focus.
- Moving a song in the queue with the keyboard changed only the list and not what plays next. Del removes the song with the focus
  instead of the one that was selected before.
- In a small window with the queue open, all buttons of an album are there. Before, the last ones were cut off.
- Without speakers or headphones the app says that Windows cannot play sound, instead of blaming YouTube, and stays with the song instead of
  skipping three. Play goes on at the same place once a device is there.
- Going back to the design *Islands* while a song is playing no longer crashes the app.
- Folding the side bar with the lyrics open on the player page is smooth. Before, it stuttered, and the lines flickered and jumped.
- In *Islands* no square corners come along any more when the player page opens or closes.
- While the page of an artist loads, its placeholder has the shape of that page instead of a list of songs.
- A virus scanner that still looks at yt-dlp or Deno right after the download no longer makes the whole download fail. The app waits
  for it for a moment.
- Some time after the start playlists and the library could be empty and songs were missing in the YouTube history. YouTube had ended the
  sign-in without an error, and the app only noticed at the next start. It now renews the sign-in at once.
- When the playlists of the side bar cannot be loaded, it says so and offers to try again instead of staying empty.

## [0.9.0] - 2026-12-27

### Added

- Nothing has to be installed by hand any more: if the PC has neither a current Deno nor Node.js, which yt-dlp needs for YouTube,
  the app downloads Deno on the first start, checks it and keeps it up to date. A notice shows the progress, and a song clicked
  meanwhile waits for it, up to half a minute. If the download fails, the notice says why and offers to try again; back online,
  the app does so by itself. A Deno or Node.js of your own is still preferred.
- The music can play on after the window is closed: *Settings → Startup and window → Keep playing in the notification area when
  closed*, off by default. A symbol beside the clock names the song. A click opens the window, a right click a menu with the song,
  the miniplayer and *Quit*. The first time, a hint shows where the app has gone. While the window is hidden, the app needs less
  than a third of the processor time.
- *Settings → Help and about → Report a problem* shows what a bug report needs: the versions and the end of the log, without names,
  folders, songs and addresses. It can be read and changed before it is copied. The app sends nothing.
- [PRIVACY.md](https://github.com/thiomains/ytm-windows/blob/main/PRIVACY.md) lists what the app sends, where, and how to turn it off. The installer links to it.

### Changed

- The app runs only once. Starting it again brings its window to the front, also when it is minimized or only the miniplayer is
  open. Before, a second copy started and both wrote the same settings.
- Installing and uninstalling ask a running app to end, so that it can save the volume, instead of just stopping it.
- ARM64 PCs get the native version of yt-dlp.
- In *Islands* the small pill in the lyrics shows how long an instrumental part goes on: behind the note, dots grow to bars one after
  the other, as in a voice message. When all of them stand, the next line begins.
- The installer with `--silent`, for scripts and package managers, returns an exit code that says what went wrong (see the README) and
  writes the reason to the log.

### Fixed

- `--silent --installto <folder>` no longer deletes other files that are in that folder; it refuses to install there. Without
  `--installto`, an update goes to the folder the app is in instead of installing a second copy, and a desktop shortcut you have
  deleted stays deleted.
- A lost connection no longer ends the music. The song waits and goes on at the same place, also when the network has changed meanwhile.
  Before, the app skipped up to three songs and stopped. A notice says that the connection is missing.
- When the connection is back, the open page, the side bar and the account load by themselves. The button *Try again* no longer stays on top
  of the page that has loaded.
- On a very slow connection the app no longer shows the sign-in page although you are signed in, and pages say that there is no
  connection instead of staying empty.
- The volume set for the app in the volume mixer of Windows was back at 100 % after every start. It is now kept, also for other output
  devices. What Windows lowers during a call is not taken for a change of yours.
- *Sign out* also makes the sign-in browser forget your Google account, at once or, if the app is closed right after it, on the next start.
  Before, the next *Sign in* could get in without a password. A silent renewal that is just under way no longer signs in again either.
- After signing in, YouTube Music no longer stays open unseen in the sign-in browser, which took memory until the app was closed.
- Without Premium, YouTube releases a song only after the time its own player would show ads. The app now asks until then, however long it takes;
  before, it gave up after about four seconds, and with longer ads it skipped the song.
- After moving the window to a monitor with another scale, the search and the buttons in the title bar take clicks where they are, and the
  smallest size of the window fits that monitor. On small screens with a high scale the window no longer has to be larger than the screen.
- The app also opens while there is no taskbar, for example right after the Explorer has crashed. Before, it stayed invisible.
- On Windows 10 a liked or disliked song has a filled thumb again in *YouTube*, and *Not interested* a symbol instead of an empty box.
- If WebView2 is missing, which can happen on a new Windows 10, the sign-in page says so and links to Microsoft's download.
  After installing it, signing in works without starting the app again.
- Opening the app right after closing it no longer comes to nothing while an update is being installed. It opens as soon as the update
  is done.
- The first download of yt-dlp no longer breaks off after 30 seconds on slow connections. It only gives up when no data arrives for
  that long.

## [0.8.0] - 2026-12-26

### Added

- The YouTube Music app on a phone can control the playback, over its cast menu. This is a test and off by default; turn it on
  under *Settings → Playback → Control with your phone (test)*. While it is on, everyone in the same network can control the app.
  Shuffle, repeat and changes to the queue work from the phone as well, a thumbs up on the phone shows up here after a moment, and
  a phone in the title bar lights up when one connects or leaves. Tried with an iPhone so far.

### Changed

- *Play your queue before the rest of the list* is on for new installations, as in the YouTube Music app on phones. Settings that
  are already saved stay as they are.
- Songs that change their place in the queue glide there, and the others make room. After shuffle the new order fades in.
- In *Islands* a small pill with a note stands in the lyrics during an instrumental part. The large shape that kept turning there
  looked as if something was loading.
- The volume slider follows the ear: quiet volumes no longer crowd into its lowest few percent. The volume stays as loud as it was,
  only the slider stands further to the right. The mouse wheel and Ctrl+Up/Down change it in steps of 5 instead of 10.

### Fixed

- When a long playlist was created without some of its songs, the message contained a German sentence in every language.
- Rows and covers no longer leave a trail behind a fast mouse. Those it only rushes past are back at once; the others still fade.
- The thumb of a liked song no longer jumps when the pointer comes to its row or leaves it. It fades out and in again in its place.
- Closing the app no longer plays the warning sound of Windows.

## [0.7.1] - 2026-12-26

### Added

- The miniplayer has a thumbs down. As in the player bar, it also skips the song.

### Changed

- The miniplayer is calmer: at rest it shows only cover, title, artist and progress. Buttons and time fade in while the pointer is
  over it or its window has the focus, and take clicks at once.
- In *Islands* the miniplayer has the colour of the cover, like the head of an album page.
- The miniplayer has lost its title bar and is smaller for it. It moves by any place that is not a button. The button that led back
  to the app is gone; closing does the same.

### Fixed

- When new songs do not play because the disk is full, the app says so instead of blaming YouTube. The details name the free space.
- *Islands* goes back to the colours of the open page when the miniplayer is closed with Alt+F4 or from the taskbar.

## [0.7.0] - 2026-12-24

### Added

- The side bar folds and unfolds in one movement, and the queue comes in from the edge of the window. The player bar rises when the
  first song starts. The page goes along: covers, chips and margins change their size bit by bit and never jump.
- The mark of what is chosen moves along: the line below the tabs in *YouTube Music*, the field in *Floating*, and in *Islands* the
  place in the side bar opens from the middle, with the movements of Material 3.
- In *Islands* and *Floating*, pages that lead on come from the right and the way back leads to the left.
- A thumbs up answers the click with a small jump, and messages come in from the edge of the window.
- Lyrics have a look of their own in two designs. In *Islands* the line being sung lies in a shape that travels to the next line and
  turns into the loading indicator of Material 3 during an instrumental part. In *Floating* the other lines are blurred, more so the
  further away they are, and three dots fill up until the singing goes on.

### Changed

- Pages stand still about twice as fast: lists no longer rise for more than half a second after the page has appeared.
- The player page has its cover at once and keeps the queue while it closes. In *Floating* it no longer shows through the page below.
- Between two songs the last cover stays until the next one has loaded.
- Buttons on covers and in rows fade out as well, now also in the history and on artist pages.
- If the animation effects are turned off in Windows, the app does without all of its movements, too.
- Long lines of the lyrics break into rows of about the same length.

### Fixed

- The app could close by itself while songs came into view, for example when the queue opened.
- *Floating*: the buttons beside the speaker covered the volume slider and took its clicks.
- The arrows of a shelf no longer look switched off, and a cover that is cut off no longer keeps its title, after the window got
  another size while a different page was open.
- *Islands*: the playing song in the queue follows the colours of the cover at the same time as everything else.

## [0.6.1] - 2026-12-24

### Fixed

- After an update, the window opens in front again instead of behind the other windows.

## [0.6.0] - 2026-12-24

### Added

- The installer has a window of its own. It shows the app in its three designs, lets you choose the folder and whether you
  want a shortcut on the desktop, and shows how far it is. If the app is already installed, it offers to update or repair it.
- On the first start the app asks which design you like and changes to it at once, followed by the language, the audio
  quality, synced lyrics and Discord. This also works with the portable zip. If you already use the app, you are not asked.
- Uninstalling has a window in the look of the app, too, with a check box for deleting your data as well.

### Changed

- *Floating* is reworked and much closer to Apple Music. The side bar is flat, reaches over the whole height and has the account
  at its foot; the pages are plain dark grey with a large title, small shelf titles and larger covers. The player bar is a slim
  pill with plain symbols, shuffle and repeat beside the play buttons and the times under the mouse. Albums and playlists have
  the cover next to the title and the songs below over the whole width, and colour the whole window. The player page shows
  the blurred cover behind everything and larger lyrics.
- In the designs *Islands* and *Floating*, the triangle of the play button turns into the pause bars and back instead of
  switching over at once, in the player bar and in the miniplayer. With the animation effects of Windows off, it still
  switches at once.
- *Islands* is rounder, closer to the current apps of Google: buttons, chips, tabs and the search box are fully round, and
  covers, cards and panes have larger corners.
- The wave of the progress line in *Islands* follows Material 3: it moves slowly while a song plays, lies down when it is
  paused, and keeps more distance to the names above it. A small handle marks the position and grows under the mouse.
- The covers of the speed dial in *Islands* are square and all of the same size now, so nothing of them is cut off. Only the
  last one is narrower, on the side where the row goes on.
- *Islands* takes its colours from the album, playlist or artist you look at. Only the player page and the miniplayer have
  those of the playing song, and pages without a cover have the colours of the design.
- Text fields and buttons in the dialogs of *Islands* are higher.
- The minimize, maximize and close buttons sit on one line with the account picture and light up as circles, like the
  other buttons in the header. The snap layouts of Windows 11 still open on the maximize button.
- **Restart now** installs an update without the system window that used to show up in between.

### Fixed

- The cover in the player bar was blurred in *Islands*, and pictures of videos were in every design. They are also cut from the
  middle now instead of the left.
- Covers no longer flash up for a moment before they fade in.
- While a page loads, its first placeholder no longer lies behind the chips on the home page and in the search, or behind the
  title of the history.
- Uninstalling silently, for example with a script, no longer stops at a question.
- The title of the sign-in page was cut off in the *Islands* design. It also calls the app by its name now, YTM for Windows.

## [0.5.0] - 2026-12-23

### Added

- *Settings > Appearance > Design* has a third look: *Floating* is close to Apple Music. Side bar and player bar float over
  the colours of the cover, and the content scrolls blurred under the player bar.

## [0.4.0] - 2026-12-23

### Added

- On the home page the colour at the top slowly changes to match the cover under the mouse pointer.
- *Settings > Appearance > Design* switches between the YouTube Music look (default) and *Islands*, a design with rounded
  areas and large buttons that takes its colours from the cover of the playing song, down to menus, dialogs and scroll
  bars. The change applies right away.
- The button with the three dots stays visible and highlighted while its menu is open, also when the menu was opened with
  a right click, so you can see which song it belongs to.

### Fixed

- Headings in the history can no longer be clicked or selected as if they were songs.
- Screen readers read out a name for every button that only shows an icon, for lists, and for the songs in the queue.
- Enter plays the selected song in the history, in playlists and on album pages.
- The frame around the focused control only shows while you use the keyboard and goes with the next click.
- Some entries of the right-click menus were German in the English app, for example "Mix starten".

## [0.3.3] - 2026-12-22

### Fixed

- With *Normalize volume* on, the end of a loud song jumped to the full volume for a moment when another song was started.
- The volume slider was cut off on some screens, for example after moving the window to a second monitor with another scale.

## [0.3.2] - 2026-12-22

### Added

- The app checks whether Deno or Node.js is installed and recent enough. If not, a notice says what does not work without
  it and how to get it. After the installation the app finds it by itself, without a restart.

### Changed

- When a song cannot be played, the message says why in plain words, for example that the song is private or that YouTube
  is blocking requests. The technical text is behind **Details**, with a button to copy it for a bug report.

### Fixed

- Your own uploads that could not be played were reported as "Private video", which hid the real reason.

## [0.3.1] - 2026-12-22

### Removed

- The red bar beside the current line of synced lyrics. The white line alone shows where the song is.

## [0.3.0] - 2026-12-22

### Added

- Songs you can see are loaded ahead on every page, not just the first three on the home page, and start at once
  (0.1 to 0.2 seconds). The song under the mouse pointer comes first. *Preload visible songs* in the settings sets how
  much: off, low, medium (default) or high. It replaces the switch for the home page; if that was off, it stays off.
  When YouTube asks for fewer requests, preloading pauses for an hour.
- The first 512 KB of loaded and played songs (about 14 seconds) stay on disk. Such a song starts at once even days
  later, while its new stream address is still being fetched. They use up to 1 GB, adjustable from 256 MB to 5 GB.
- Scrolling the mouse wheel over the volume slider or the speaker button changes the volume, in the same steps as
  Ctrl+Up/Down.
- Show the playing song on your Discord profile, with artist, album, cover, a time bar and a link to YouTube Music.
  Off by default; turn it on under Settings → Playback.
- Synced lyrics: the current line lights up and stays in view, a click on a line jumps there. The text glides from
  line to line, and a small red bar beside the line shows how long it lasts. The lyrics come from
  [LRCLIB](https://lrclib.net), a free community database, which receives the artist, title and length of the song
  when the lyrics tab is open. Without a match the plain text from YouTube Music shows as before. You can turn this
  off under **Settings → Playback → Synced lyrics**.

### Changed

- The loudness for volume normalisation comes with the stream address, which saves one request per song.
- Songs that are not prepared yet start in less than a second instead of 5 to 6 (signed in): the app asks YouTube only
  for what it needs, and a waiting yt-dlp process has loaded everything else before the click. If the short way
  fails, the previous one takes over. The waiting process uses about 60 MB of memory.
- The first piece of a song is smaller, so playback starts sooner on slow connections.
- The panel on the player page (up next, lyrics, related) grows with the window, so lyrics are larger on big screens.

### Fixed

- Temporary cookie files that stayed behind when the app was closed while a song was loading are deleted at the next
  start.
- The start view setting shows *Home* instead of the internal name *Home.Text*.
- The app no longer crashes now and then while it is being closed during playback.
- A volume change made right before closing the app is saved.
- Choosing a tab on the player page no longer clears the chosen tab of the queue panel, and the other way round.
- The label of the first tab is no longer cut off in the narrow queue panel in German.

## [0.2.3] - 2026-12-22

### Fixed

- One click on the play icon of a song in albums, playlists and the history plays it. Before, only a double click did.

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

[Unreleased]: https://github.com/thiomains/ytm-windows/compare/v0.9.1...HEAD
[0.9.1]: https://github.com/thiomains/ytm-windows/compare/v0.9.0...v0.9.1
[0.9.0]: https://github.com/thiomains/ytm-windows/compare/v0.8.0...v0.9.0
[0.8.0]: https://github.com/thiomains/ytm-windows/compare/v0.7.1...v0.8.0
[0.7.1]: https://github.com/thiomains/ytm-windows/compare/v0.7.0...v0.7.1
[0.7.0]: https://github.com/thiomains/ytm-windows/compare/v0.6.1...v0.7.0
[0.6.1]: https://github.com/thiomains/ytm-windows/compare/v0.6.0...v0.6.1
[0.6.0]: https://github.com/thiomains/ytm-windows/compare/v0.5.0...v0.6.0
[0.5.0]: https://github.com/thiomains/ytm-windows/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/thiomains/ytm-windows/compare/v0.3.3...v0.4.0
[0.3.3]: https://github.com/thiomains/ytm-windows/compare/v0.3.2...v0.3.3
[0.3.2]: https://github.com/thiomains/ytm-windows/compare/v0.3.1...v0.3.2
[0.3.1]: https://github.com/thiomains/ytm-windows/compare/v0.3.0...v0.3.1
[0.3.0]: https://github.com/thiomains/ytm-windows/compare/v0.2.3...v0.3.0
[0.2.3]: https://github.com/thiomains/ytm-windows/compare/v0.2.2...v0.2.3
[0.2.2]: https://github.com/thiomains/ytm-windows/compare/v0.2.1...v0.2.2
[0.2.1]: https://github.com/thiomains/ytm-windows/compare/v0.2.0...v0.2.1
[0.2.0]: https://github.com/thiomains/ytm-windows/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/thiomains/ytm-windows/releases/tag/v0.1.0
