# Architecture

## Projects

| Path | Content |
|---|---|
| `src/YtmWindows.Core` | Authentication, InnerTube client, parsers, play queue, stream handling. No UI. |
| `src/YtmWindows.App` | WinUI 3 app (MVVM with CommunityToolkit) |
| `src/YtmWindows.Setup` | The windows for installing and uninstalling (WPF on the .NET Framework 4.8) around Velopack |
| `tests/YtmWindows.Core.Tests` | xUnit tests for Core, using JSON fixtures |
| `tools/FixtureDump` | Developer tool that records API responses (not part of the solution) |
| `tools/UiCheck` | Uses the app with the keyboard and reads it like a screen reader, unseen (not part of the solution) |

## Conventions

- Parsers search the JSON recursively with `JsonNav` (`FindFirst`, `FindAll`, `Text`, `Thumbs`, ...) instead of using fixed paths. Unknown renderers are skipped.
- Every new parser gets a fixture test.
- Actions that change the account (like, subscribe, save) update the UI immediately and roll back with an error message if the request fails.

## Notes on the API

- The speed dial on the home feed is a `musicGridCarouselShelfRenderer` with `lockupViewModel` tiles. These have no subtitle.
- "Play all" on song grids is only `videoId` + `params`; `next` must be called without `playlistId`.
- Personal mixes (`RDTMAK...`) have no page of their own and are played through `next`.
- Mix playlist IDs: `RDAMVM` + video ID, `RDAMPL` + playlist ID. An artist tile's play button (`RDAO...`) is the shuffle mix, not the radio.
- With expired cookies YouTube does not answer 401 but 200, with what somebody without an account gets (an empty library, no statistics URLs).
  Only `logged_in` = `0` in `responseContext.serviceTrackingParams` tells. `InnerTubeClient` then renews the sign-in like after a 401 and sends the
  request again. `GetAccountAsync` is the exception: it is there to ask who is signed in. All other endpoints say `1` for a valid session, also
  those that work without one. Changes (`like/…`, `subscription/…`, `playlist/…`) are refused with 401, so repeating them does nothing twice.
  For some accounts this happens about two hours after every sign-in or renewal. Do not take it for an empty library: the log has
  `YouTube answered browse liked_playlists as if nobody was signed in`, and for an answer without known entries `No entries for …` with its parts.
- Radio continuations are sent in the body of `next` together with `playlistId`.
- Search filters use `params` as in ytmusicapi. Filtered lists continue with `nextContinuationData`.
- A play is reported by calling `videostatsPlaybackUrl` and `videostatsWatchtimeUrl` from the `player` response after 10 seconds of listening.
- Fragmented DASH m4a streams carry an edit list that makes Media Foundation end playback at once. `FragmentedMp4.FixEditLists` patches the first block.

## Resolving streams

- `YtDlpResolver` gets the stream URL from yt-dlp. Signed in it tries up to three runs: *fast* (only the `tv_downgraded` client, no web page, `www.youtube.com`), *full* (yt-dlp's defaults on `music.youtube.com`) and *anonymous* (no cookies). Signed out there is only the last one.
- The address must be on `www.youtube.com` for the fast run: for `music.youtube.com` yt-dlp always asks the `web_music` client as well, which costs about 1.5 s and brings no better audio format.
- One yt-dlp process is started ahead and waits for the address on standard input. It ends by itself when the pipe closes. Do not kill it: a killed yt-dlp leaves its unpacked files (about 30 MB) in the temp folder.
- For the fast run it waits inside our yt-dlp plugin `ytm_windows.py` (embedded in Core, copied to `bin\plugins`, passed with `--plugin-dirs`). Before it waits, the plugin downloads the client config and the player script and turns on yt-dlp's cache for the parsed player script, which yt-dlp keeps off; parsing takes Node about 1 s, from the cache 0.2 s. The plugin uses internals of yt-dlp: if they change, it writes `yt-dlp plugin: _prepare failed` to the log and the song is resolved without preparation.
- The parsed player scripts are in `tmp\yt-dlp\<yt-dlp version>`, 5 MB each; the newest three are kept.
- The plugin also adds the loudness of the song to yt-dlp's output (`ytm_windows_lkfs`), so volume normalisation needs no request of its own. It takes `perceptualLoudnessDb`: `loudnessDb` compares with -14 LKFS for the TV client, with -7 for YouTube Music. Other runs do not have the value, then the app asks `player`.
- Without Premium (and signed out) the URL is refused with 403 until the ads would be over that YouTube's own player shows before the song, measured 3 to 4 s. yt-dlp says when (`available_at`), `StreamInfo.AvailableAt` keeps it, but YouTube is up to two seconds earlier. So `RangedHttpStream` asks again and again and only counts refusals as failures after that time, and the preloader gets the URLs of the other songs meanwhile.
- `VisibleSongPreloader` prepares the songs on screen one after the other: the URL and with it the beginning of the song. Song templates report themselves with `h:Preload.Song`, which watches the effective viewport. A song must be visible for a second, clicks come first, a song the pointer rests on for 150 ms goes next (also beyond the number of songs on screen, but not when preloading is off), and `PreloadLevels` sets how many songs on screen and per hour. yt-dlp's wiki puts YouTube's limit at about 2000 songs an hour per account. A rate limit error pauses it for an hour, three other failures in a row for ten minutes.
- `StreamHeads` keeps the first 512 KB of songs in `songs\`, one file per song and audio quality, without URL or sign-in data. Stream URLs are signed, expire after exactly six hours and are bound to the IP address, but the file behind them does not change. `StreamInfo.FileId` (`itag`, `clen` and `lmt` from the URL) says whether it is the same file. A song with a saved beginning needs no preloading.
- With a saved beginning and no valid URL, `PlaybackService` starts the player on the beginning at once; `RangedHttpStream` waits for the URL before it loads more. If the new URL leads to another file, the song starts again without the saved part.
- Preloading uses the fast run only, in a second yt-dlp process (`YtDlpWorker`, address `ytmwindows:many`) that resolves many songs (0.5 s each), runs with low priority and ends after a minute without work. The process waiting for a click stays free.
- yt-dlp needs Deno (2.3+) or Node.js (22+) to solve YouTube's JavaScript challenges. Without one, every signed-in run fails with "Requested format is not available", or "Video unavailable" for private uploads, and only the anonymous run is left. `JsRuntimes` looks in the PATH of the process, the current PATH in the registry and the usual folders, and passes the full path with `--js-runtimes`, so a fresh installation works without restarting the app.
- If the PC has no current runtime, `DenoManager` downloads Deno to `bin\deno.exe` from the official releases: the version from the address `releases/latest` forwards to (the API of GitHub has a limit per address), the sum from the `.sha256sum` next to the file, unpacked as `deno-new.exe`, started once to see whether Windows lets it, and only then moved into place. What the user has installed always comes first. The app looks for a newer Deno once a month and only while it uses its own. `DENO_DIR` points to `bin\deno-cache`, otherwise Deno would create `%LOCALAPPDATA%\deno`. Everything is inside the data folder, so uninstalling with *Delete my data as well* removes it.
- `ReleaseFile` downloads both tools. There is no limit for the whole file, only for 30 seconds without data.
- `RuntimeSetup` runs this from the start of the app on, also during the sign-in, and knows what to tell. `ShellPage.ShowRuntime` only shows its state, because a change of the design builds the page again in the middle of a download. When the window is activated it looks for a runtime the user has installed; it downloads again by itself only after a lost connection and a minute at the earliest. A wrong checksum, a full disk or a blocked file wait for *Try again*, each try costs over 40 MB. Errors of these automatic tries do not bring a closed notice back.
- A song clicked during the download waits up to 30 seconds (`MaxRuntimeWait`), then it is resolved without a runtime. When Deno arrives, `RuntimeSetup.Provided` forgets the stream addresses found until then, they are of lower quality.
- `YTM_IGNORE_RUNTIMES=1` behaves like a PC without Deno and Node.js, to test the real download. It only works together with `YTM_DATA_DIR`.
- When all runs fail, `StreamResolveException.Combine` keeps the message of the last signed-in run (the anonymous one calls every private song "Private video"), picks a `StreamProblem` that `ProblemText` puts into words, and lists all runs in `Details`, which the notice folds out (`Controls/NoticeDetails`). Details contain no paths, they are meant for bug reports. `NoSpace` means a full disk: yt-dlp unpacks itself into the temp folder of Windows for every run, so new songs fail while those with a saved URL still play.
- When Windows cannot open the sound output (`PlayerErrors`, for example without any device), `PlaybackService` stays with the song and does not skip: no other would play either. The first error only leads to another try, as with every other one, because a device may be changing at that moment.
- The other runs use plain yt-dlp without plugin and cache and wait with `-a -`.
- yt-dlp is not copied into the app on purpose: YouTube changes often, and yt-dlp updates itself daily without an app release.
- The cookie file is written right before the address is handed over and deleted when the process has ended.
- The log says how each song was resolved, e.g. `Resolved <id> in 550 ms (webm/opus, fast, warm)`: about 0.1 s for the request, 0.2 s for Node, the rest is yt-dlp itself.

## Bug reports

- *Settings → Help and about → Report a problem* (`Helpers/ReportDialog`) shows a `ProblemReport` (Core): versions, design, scaling and the end of the log.
  The user reads and copies it; the app sends nothing and does not fill in the form on GitHub, which would put it into an address.
- `LogScrubber` takes out songs, IDs, folders, names, addresses, cookies and keys. It knows how our own messages look, so only entries of the running
  version count. When you log something new that belongs to the user (a title, a name), put it into quotes: everything in quotes goes. Add a
  line to `ProblemReportTests` for a new kind of message.

## Without a connection

- `ConnectionMonitor` (Core) does nothing until somebody reports a lost connection (`Ui.ErrorText`, the start, the playing song). Then it asks a small
  address of YouTube, after 2 seconds and less and less often up to every 30, at once when Windows reports another network or the window
  is activated, and raises `Returned`. Pages with an error or still loading load again (`IReloads`), so do the account and the side bar.
- At the start the app waits eight seconds for the account at most, then it opens without. Only an answer that says so leads to the
  sign-in page.
- HttpClient reports its time limit as a cancellation, which view models ignore. `InnerTubeClient` turns it into an `HttpRequestException`.
- The stream of the playing song waits (`RangedHttpStream.WaitsForConnection`) instead of failing, as an error would end the song. MediaPlayer
  keeps saying "playing" meanwhile, so `PlaybackService.TellIfWaiting` looks whether the position moves. If YouTube answers again but the
  server of the song does not, the stream gives up after ten seconds.
- An error of the player (the address has expired or belongs to another network, as after standby) resolves the song once more and goes on at the
  same place. The player reports each error twice; the second one belongs to the old source and is ignored.
- If a song cannot be resolved without a connection, the app stays with it instead of skipping, and starts it when the connection
  is back within ten minutes.
- `YTM_DEMO_NET=<file>` plays a bad network in demo mode, see `DemoNet`: write `off`, `hang`, `403`, a number of kilobytes per second or `ok`
  into the file while the app runs. Replace `silence.wav` by a longer or finer one to have more to load.

## Signing out

The browser of the sign-in page keeps the Google account; that is what `SilentSignIn` renews the session with. Signing out therefore has two parts:
`SessionService.SignOut` deletes the session, and `BrowserSignOut` has the browser delete everything (`ClearBrowsingDataAsync` in an invisible
WebView2). The second part can fail, for example when the app is closed at once, so the wish is written to the settings first
(`ForgetBrowser`). It is made up for on the next start or before the next sign-in, and as long as it is open `SilentSignIn` does nothing.
A renewal that is under way while the user signs out is dropped. `LoginPage` closes its WebView2 when it is left, otherwise
music.youtube.com would go on in there and renew the cookies.

## Volume

- The volume slider sets `MediaPlayer.Volume`; the mixer of Windows has a volume of its own for the app, and both are multiplied.
- Windows stores the volume of the mixer by the ID of the audio session. `MediaPlayer` uses a random ID in every process, so Windows
  never finds the stored value again and starts at 100 %. `MixerVolume` (Core) keeps it in the settings instead, and `AudioSessions`
  (App) finds the sessions of the process. There is one per output device, and it appears a few milliseconds before the first sound there, so
  Windows has to tell about it (`IAudioSessionNotification`). Do not look for "a session" instead: the player already has one on the default
  device when the app starts, also if the music then plays on another. What the user changes in the mixer is noticed by the timer of the player.
- While a song plays, Windows itself takes the volume along to another output device.
- Windows can lower other sounds during a call, and the slider in the mixer goes with it. `IAudioVolumeDuckNotification` tells, and until five
  seconds after the call nothing is taken over from the mixer.

## Lyrics

- YouTube Music gives time-stamped lyrics only to its mobile apps; web cookies get a 400. `TrackPages` therefore asks
  LRCLIB first (`LrcLibClient`, no key needed) and falls back to the plain text from YouTube Music, also on errors
  and after five seconds.
- `api/get` finds most songs by artist, title and length. Otherwise `api/search` runs with a cleaned title, and only a
  result with the same title and artist counts. The length must match within about two seconds, otherwise the lines of
  a live or video version would run out of step.
- The app names itself in the `User-Agent` and with its ID from the developer portal of LRCLIB (`Lrclib-App-Id`, public, set in
  `App.xaml.cs`), which gives higher limits. An ID that LRCLIB does not know gets a 401, so the application there must stay.
  After a 429 nothing is asked for as long as `Retry-After` says, and up to 30 % longer; until then the plain text shows.
- LRCLIB answers are kept in memory for the last 20 songs only, never on disk.
- A pause of at least four seconds, also before the first line, is a line with an empty text (`LrcParser`).
- `Controls/LyricsView` shows both kinds. Everything that moves there runs in the compositor, so it stays smooth
  while the UI thread is busy: line opacity, the fade towards the edges (an expression on the scroll
  position), the scrolling itself (`ScrollAnimationStarting`) and the size of the lines.
- `YtmLyricsLook` of a design says how the line being sung stands out; the text style is `LyricsLineTextStyle`.
  - `Plain` (YouTube): it is brighter, all lines have one size.
  - `Mark` (Islands): it is larger and lies in a shape in the accent colour, `Controls/LyricsMark`. That is a layer over the
    lines with the accent as its fill and every line once more in the dark colour that goes with it, of which a
    `RectangleClip` shows only a rounded part. So the text changes its colour exactly at the edge while the clip moves on. During
    an instrumental part the shape is a small pill with a note and bars like those of a voice message (`Controls/LyricsBars`). They
    begin as dots and grow from the left; when all of them stand, the next line comes. Their heights are made up. A `RectangleClip`
    each makes them grow, driven by two numbers in the compositor: how much of the part is over, and the time. The shape used to
    be the loading indicator of Material 3 Expressive, but that looked as if something was loading. The corners of a
    `RectangleClip` cannot be animated (`StartAnimation` throws) and leave a point at both sides if they are larger than half its
    height, so the UI thread sets them while the shape changes its height.
    Towards the upper and lower edge the lines get flatter and move closer together (`Squeeze`, expressions on the scroll position).
    The transform of a line comes before the scale of its visual, so the point it is squeezed around has to go along with it.
  - `Depth` (Floating): the other lines are blurred, more so the further away they are, and all are sharp while the reader scrolls. The
    lines below follow the view one after the other (`Trail`). `Controls/LyricsDots` fill up during an instrumental part.
- `Controls/LyricsPanel` gives every line its place at rest, in the size it is sung in (`Core/LyricsRows`). Smaller lines and the
  room around the line being sung are transforms, so following the song needs no new layout, and clicks still meet the right line.
  Lines have a template without visual states or transitions (see the first pitfall below).
- While the side bar folds, the lines have the layout of the end from the first frame on, in the size and at the places they had
  before, and go from there (`BeginTurn`): the text grows with the view, the line being sung stays where it is, and a line that gets
  other rows fades over (`Cross`). Scrolling arrives some frames after the layout, so `Hold` draws the lines as if it was there already.
  In `Depth` the compositor scales the text, because XAML draws every blurred line anew for each size.
- It follows `PlaybackService.PositionSeconds` (four times a second) plus a one-shot timer that fires exactly when the
  next line starts. Lines light up 0.2 seconds early. Quick lines shorten all animations (`_glide`).
- After the user scrolls, the view is left alone for four seconds. With Windows animations off nothing moves.

## Installer and updates

- `Program.Main` replaces the Main generated by XAML (`DISABLE_XAML_GENERATED_MAIN`). `VelopackApp.Run()` must come first: the installer starts the exe with hook arguments and expects it to exit without a window.
- The download is `src/YtmWindows.Setup`: a window that carries Velopack's own Setup.exe as a resource and runs it with `--silent`. Velopack still does the installation, so updates, uninstalling and putting back the old version after a failure stay its job. The project targets the .NET Framework 4.8 because every supported Windows has it: the window adds less than 1 MB and stays one file. Its texts are in `Texts.cs`, not in resource files, which would be a second file for every language.
- **Silent means yes to everything.** Velopack's Setup.exe then replaces a folder that is not empty without asking, with everything in it. `InstallTarget` therefore only lets it into an empty folder, an existing installation, or the default folder; a folder the user picks gets a subfolder `ytm-windows`. Keep it that way, and keep its tests.
- Velopack reports no progress when it is silent. `Installer` compares the size of the files that are there with the size that `tools/pack.ps1` puts into the program. A silent installation does not start the app either; the window does that.
- Velopack always creates the desktop shortcut, the window deletes it again if the user does not want it. Updates do not bring it back: Velopack only creates shortcuts for places that the version before did not have.
- With `--silent` the window stays away. `SilentInstall` reads the arguments, which are those of Velopack's Setup.exe (`--installto`, `--log`), and refuses anything it does not know. The rest is the same as with the window: `InstallTarget` decides about the folder, an update goes to the installation that is there, and a deleted desktop shortcut stays deleted. `ExitCode` has the results; the winget manifest in `tools/winget` repeats them, so change both.
- The first start: `App.OnLaunched` sets `AppSettings.Onboarding` when there are neither settings nor a sign-in, and `OnboardingPage` asks until `MainWindow.FinishOnboarding` clears it. Existing users never have the entry. Choosing a design loads it for the whole app and builds the page again, as in the settings. The pictures in `Assets/Designs` come from `tools/Demo/design_pictures.ps1`; the installer shows the same ones. Look at the page with `YTM_DEMO_PAGE=onboarding`.
- The Velopack package ID is `ytm-windows`, so the app is installed to `%LOCALAPPDATA%\ytm-windows`. Velopack deletes that folder on uninstall; the data folder `%LOCALAPPDATA%\YtmWindows` is separate and only deleted if the user agrees in the uninstall hook. Keep the two names apart.
- Uninstalling: the same program without the app inside is in the package as `Uninstall.exe`. It copies itself to the temp folder, because its own folder is about to go, asks whether to delete the data (off by default) and runs Velopack's `Update.exe --uninstall --silent`. Velopack enters its Update.exe under "Installed apps" with every installation and every update; `UninstallEntry.Register` puts `Uninstall.exe` there again, called by the installer and by the hook after an update in `Program.Main`. `QuietUninstallString` stays with Velopack and asks nothing.
- No dialogs of Velopack or Windows: Velopack only ever runs silently. That is also why `Program.Main` turns off `SetAutoApplyOnStartup` and calls `VelopackUpdateClient.ApplyWaiting` itself for an update that was downloaded but not installed. Both programs call `SetErrorMode`, so that a program Windows cannot start gives an exception instead of a system box. SmartScreen and the folder picker belong to Windows and stay.
- `UpdateService` (Core) checks 30 seconds after start and then every six hours; `VelopackUpdateClient` reads the GitHub releases of the channel the app was installed from (`win-x64` or `win-arm64`). Developer builds and the portable zip do not update.
- Velopack ends every process from the folder it replaces. Whoever closes the app and opens it again while a waiting update is being installed
  would get nothing. So a start that has to wait leaves a note first (`StartAfterUpdate`), and the updater always runs the app when it is done, with
  `--after-exit`: `Program.Main` opens it if there is a note, and otherwise ends it again before there is a window.
- `YTM_UPDATE_SOURCE=<folder>` makes the updater read packages made by `vpk pack` from a local folder (see CONTRIBUTING.md).

### Signing (not in use yet)

The releases are not signed. This is where signing would go if the SignPath Foundation accepts the project
([policy](code-signing.md)). SignPath takes files from a workflow run (`actions/upload-artifact`, then
`signpath/github-action-submit-signing-request`), somebody approves the request by hand, and the signed files come back. So the
order in `tools/pack.ps1` has to stop twice:

1. Publish the app and build `Uninstall.exe`, as today. **Sign** `YtmWindows.exe`, `YtmWindows.dll`, `YtmWindows.Core.dll` and
   `Uninstall.exe`. This has to come before `vpk pack`: the packages contain these files, and `releases.<channel>.json` contains the
   checksums of the packages. With `-PublishDir`, the script builds `Uninstall.exe` again, which would replace the signed one.
2. `vpk pack` makes the update packages and the portable zip from the signed files, then `Build-Window` puts the window around
   Velopack's Setup.exe. **Sign** `ytm-windows-<runtime>-Setup.exe`. Nothing may be added to it afterwards.
3. `release.yml` writes `SHA256SUMS-<runtime>.txt` only now, after the last signature.

- Each stop is a request that somebody has to approve. If both architectures wait for each other and go into one request, a release
  needs two approvals instead of four. That makes separate jobs out of the one in `release.yml`: publish, sign, pack, sign, release.
  The default time limit of the action, 10 minutes, is short for an approval by hand.
- SignPath checks the product name and version of every file. Ours all have `YTM for Windows` and the version with the commit
  from `Directory.Build.props`; keep it that way.
- Some files stay unsigned, because they are Velopack's and must not be signed in our name: `Velopack.dll`, `Update.exe`, the
  small `YTM for Windows.exe` beside it that starts the app, and the Setup.exe inside of ours, which runs from the temp folder.
  Smart App Control looks at every program, so it may still block these. `vpk pack --signTemplate` would sign them, one call for each
  file; ask SignPath before that. Everything else in the package is signed by Microsoft or the .NET Foundation.
- Try it with a test certificate of SignPath and a package of another name first (see *Releases* in
  [CONTRIBUTING.md](../CONTRIBUTING.md#releases)): install, update from an unsigned version, uninstall.

### winget

`tools/winget.ps1` fills in the templates in `tools/winget` for a published release. What winget needs from the installer:

- It finds the app through the entry `ytm-windows` under "Installed apps". Velopack writes the version there with every installation and
  every update, also when the app has updated itself, so winget never offers an older version. `RequireExplicitUpgrade` keeps
  `winget upgrade --all` away from it: the installer ends the app, and the app updates itself anyway.
- `winget uninstall` runs `QuietUninstallString`, which is Velopack without a window. It keeps the data folder. The folder of the app
  disappears a few seconds after the command has ended.

## One instance, and the notification area

- `SingleInstance` (Core) holds a mutex named after the data folder, claimed in `Program.Main` after the hooks of Velopack and before a
  waiting update, which would pull the files away from the app that is running. So the installed and the portable version, which share
  their data, exclude each other, and test copies with `YTM_DATA_DIR` or `YTM_DEMO` run beside them.
- Whoever has the lock answers on a named pipe (`RunningApp`): `show` brings the window to the front (`MainWindow.BringToFront`), `quit`
  ends the app. The second process may come to the front, as the user has just started it, and hands that right on with
  `AllowSetForegroundWindow`. The app stops answering as soon as it closes; a start from then on waits for the lock, ten seconds at most,
  and starts all the same if the old process hangs.
- The programs for installing and uninstalling contain `RunningApp.cs` and send `quit` before Velopack, which would kill the process. They only
  ask the app in the folder in question. After that the app does not install an update of its own, it would get in the way.
- With `KeepInTray` closing the window hides it (`AppWindow.Closing`, cancelled), and `Tray` shows the symbol: always, not only while the window is
  hidden. Closing no longer ends the app then, so *Quit* needs a place that is always there, and a symbol that the user has pulled out of
  the overflow of Windows 11 stays there. Before the sign-in closing still ends the app.
- `MainWindow.Quit` ends the app, `Close` alone does too, but a click on the close button goes through `Closing`. `WM_ENDSESSION` (sign-out,
  shutdown, installers that use the Restart Manager) cleans up within the message, because the process may be gone right after it, and
  leaves a waiting update to the next start.
- `TrayIcon` is Shell_NotifyIcon version 4 on the main window, which exists as long as the app. It adds the symbol again on `TaskbarCreated`, after
  a restart of the Explorer, and loads it in the size of the taskbar's monitor.
- `TrayWindow` shows menu and hint. The window has no visible part; it carries a popup, which may have any corners and lets the desktop show
  through beside them. `TrayPlacement` (Core) finds the place for every edge the taskbar can be at. The looks are `Tray…Style` in `Theme.xaml` and
  the files of the designs.
- A hidden window rests: `ShellPage.Rest` stops the player bar, lyrics and queue, `HiddenChanged` the playing bars, and the preloader gets the
  level `Off`. Let new things that move or load for the eye only do the same. Everything catches up before the window is shown. Songs, media keys,
  Discord and the phone go on, and so does the silent sign-in: its browser loads in a hidden window, too. If that fails, the window has the sign-in page
  when it is opened next.
- `--tray` starts without a window if the setting is on. The restart for an update passes it on when the window was hidden.
- `YTM_DEMO_TRAY=menu|hint|hide` opens the menu or the hint, or closes the window, three seconds after the start, and turns the setting on. With
  `YTM_SNAPSHOT` their picture goes to a file of its own that ends in `-tray.png`.

## Discord presence

- `Core/Discord` speaks Discord's local pipe (`discord-ipc-0` to `-9`) itself: a handshake with the public application ID, then `SET_ACTIVITY`. Sign-in or approval is not needed for that, although Discord's RPC page reads as if it were.
- `DiscordPresenceService` (App) looks at the player twice a second. `PresencePolicy` compares the moment the song would have started with what was last sent, which covers seeking, repeating and buffering without extra events. Updates are at least 4 seconds apart; Discord documents no limit.
- Limits checked against Discord in December 2026: texts 2 to 128 UTF-16 units, image addresses 300, links 256, button labels 32. One value out of range makes Discord reject the whole activity, so `PresenceActivity` trims them.
- `DiscordIpcClient` connects only while there is something to show and retries after 0.5 seconds, doubling up to a minute.
- Demo mode never talks to Discord. `YTM_DISCORD_PIPE=<name>` uses another pipe name, to test against a server of your own (also in demo mode).

## Phone remote

- Off by default, because the app can then be seen in the network and Windows asks about that; tried with an iPhone and an Android phone. The app calls it *Cast*, after the button on the phone. With `PhoneRemote` on, the YouTube Music app on a phone lists this computer in its cast menu and controls the player. This is not Google Cast, which needs a certificate from Google, but the older way of televisions. Nothing of it is documented by YouTube, so it can break at any time. The open source project yt-cast-receiver (MIT) and its issue 11 show the current state.
- `DialServer` (Core) answers the search of the phone (SSDP, port 1900) and takes its pairing code on a small web server on a free port. It only answers private addresses and refuses requests of web pages (`Origin`, host names). It is written from the DIAL specification; the library behind yt-cast-receiver is not free for every use.
- `LoungeConnection` (Core) joins YouTube's lounge as an anonymous screen, without the cookies of the account. All commands and answers go through it, not through the home network. The screen ID and its secret are kept encrypted in `screen.bin`. Without the secret YouTube Music connects but shows nothing.
- `RemoteReceiver` (Core) turns commands into calls of `IRemotePlayer` and tells the phone what has changed. `PhoneRemoteService` (App) looks twice a second and gets title and cover for the bare IDs from `music/get_queue`.
- A new phone has to be allowed first (`KnownPhones` in the settings). `RemoteReceiver` asks `access` for the ID that YouTube names in `loungeStatus`; the account of the phone is not known. Until the user has decided in `ShellPage.PhoneBar`, commands are put off: the phone stays connected but learns nothing, and a list it came with plays once it is allowed. A command does not say which phone it is from, so nothing is carried out while a phone that is not allowed is connected as well. A screen cannot turn a phone away: YouTube lets it in, also without a new pairing. An Android phone kept its ID after a forced stop of its app (December 2026). The ID comes from the phone, so this keeps guests away, not attackers. `YTM_DEMO_NEW_PHONE=<name>` shows the question in demo mode.
- Only YouTube Music is taken (`theme=m` or `topic=music`), not the YouTube app: a screen belongs to one of the two.
- `YTM_REMOTE_LOCAL=1` stays on 127.0.0.1, so that tests do not make the firewall ask; the port is in the log. Demo mode never connects.
- The name in the cast menu is `PhoneName`, or `YTM` and the name of the computer. A new name opens a new connection, so connected phones have to choose the computer again.
- Shuffle and repeat are `setPlaylistMode` (on and off only) and `setLoopMode` (also "repeat one"), answered with `onPlaylistModeChanged` and `onLoopModeChanged`. YouTube passes `setLoopMode` on only when both sides name the capability `mlm`. The names come from YouTube's public script for televisions.
- The iPhone does not use `setPlaylistMode` for shuffle. It shuffles its list and sends all of it again (`setPlaylist`) with the playing song in front. `PhoneRemoteService` lets the song play on then, and `PlayQueue` takes the new order over as shuffled, so that turning shuffle off here brings the old one back. It does not show the repeat mode of the computer, although it gets `onLoopModeChanged` (seen in the log, December 2026).
- Ratings do not go through the lounge. While a phone is connected and a song plays, `LikeService.RefreshAsync` asks for its rating every 20 seconds.
- The volume buttons of the iPhone come as `setVolume` with a `delta` of 5 or -5. They count as one step of `PlaybackService.StepVolume`, like a notch of the mouse wheel. Those of an Android phone have a `delta` of 3 or -3 and count as they are.
- The log names every command from the phone (`From the phone: …`) and what a new phone can do, without songs and names.
- The list of the phone lives at YouTube. The app gets all of it after every change, but `PlayQueue.Follow` applies only the difference, so that songs queued on the computer, shuffle and autoplay stay. In the other direction YouTube takes no changes from a screen. It only adds a song that `nowPlaying` names and the list lacks, so the phone sees songs of the computer once they play.
- `ShellPage.ShowPhone` shows a phone in the header while one is connected, lit up for three seconds when it comes or goes. `YTM_DEMO_PHONE=<name>` shows it in demo mode.

## Demo mode

`YTM_DEMO=<folder>` runs the app without a Google account and without network access to YouTube: `DemoHandler`
answers every InnerTube request from JSON files in that folder, `DemoSessionStore` provides a fake session that
never leaves the process, and `DemoStreamResolver` plays a silent WAV file. The data folder moves to
`<folder>\data`, so your own settings and sign-in stay untouched.

Create the folder with `python tools/Demo/make_demo.py <folder>`. The script takes the test fixtures, replaces all
names with invented ones, translates the German server strings, fills short lists up and draws abstract covers.
Use it for screenshots and for UI work without an account. The pictures of the README are taken with [UiCheck](#uicheck)
(`"shot home"`) in the size the window has at the start. It covers home,
explore, charts, an album, a playlist, an artist, a search, the library playlists and saved songs, history, up next,
lyrics (plain and synced) and related songs. Pages without a demo file show up empty. `YTM_DEMO_DELAY=<ms>` holds every answer
back by that long, to look at loading placeholders and fades. `YTM_DEMO_PROBLEM=<name>` makes every song fail with that
`StreamProblem` (`NoJsRuntime`, `OldJsRuntime`, `Private`, `NoSound`, …), to look at the notices. With the first two the app also tries to
get Deno, and `YTM_DEMO_DOWNLOAD` says how that goes: a number stops at that percentage, `100` arrives after five seconds, `full`
is a full disk, `blocked` a file that Windows does not start; without it there is no connection. `YTM_DEMO_PAGE=<name>` opens a page
right after the start: `settings`, `search`, `artist`, `album`, `onboarding`, `login` or an entry of the side bar.

With `YTM_SNAPSHOT=<file.png>` as well, the app saves its window to that file every two seconds, with open menus and
dialogs (`DevSnapshot`). Nobody at the computer sees anything of it: the windows are cloaked, missing on the taskbar and in Alt+Tab, and
do not take the focus. The pictures are complete all the same, also while the display is off. `YTM_SNAPSHOT=-` only keeps the
windows out of sight: saving a picture holds up the UI thread, which would show in films of animations. `YTM_DEMO_STILL=1` behaves as if the
animation effects of Windows were off. `YTM_DEMO_WINDOWS=10` takes the symbols and fonts of Windows 10.

`tools/try-app.ps1 -App <YtmWindows.exe>` starts a copy per design this way, plays a song and fails if one ends, logs an error or stays empty. It takes
a few seconds, and the workflow `systems.yml` runs it on ARM64.

## Look

The app follows the look of music.youtube.com so that it is easy to recognise, without copying its logo or its
font. This is the default; the user can choose another design in the settings (`AppSettings.Design`).

The design values are `Ytm*` resources in `src/YtmWindows.App/Styles/Designs/`, one file per design; use them instead
of literal colours. The values below are those of `YouTube.xaml`.

| Resource | Value | Used for |
|---|---|---|
| `YtmBackground` | `#030303` | Window, side bar, pages |
| `YtmSurface` | `#212121` | Player bar, menus, dialogs |
| `YtmFill10` / `YtmFill20` | white 10 % / 20 % | Chips, hover, selected item / outlines |
| `YtmTextSecondary` | white 70 % | Subtitles, metadata |
| `YtmPrimary` | `#F1F1F1` | Primary buttons, selected chips |
| `YtmProgress` | `#FF0000` | Progress line only |
| `YtmSwitch` | `#3EA6FF` | Switches and check boxes that are on |

Fonts: Roboto for text and Outfit for headings, both in `Assets/Fonts` under the SIL Open Font License
(`YtmTextFont`, `YtmHeadingFont`). `Islands` uses Roboto Flex for both, a variable font: `FontStretch="Expanded"` in its
heading styles picks the wide cut from the same file.

Shapes: covers 8 px corner radius (4 px in rows), chips 8 px, pill buttons fully round, arrow buttons are circles.

### Designs

`Helpers/Designs.Load` puts these dictionaries into the app resources, in this order: the design file (colours, corners,
fonts, measures of the frame), a file of `Styles/Contrast` (see [Accessibility](#accessibility)), `Styles/Theme.xaml` (control styles made
from these values) and `Styles/Templates.xaml`.
Pages and styles are the same for all designs. They read their values while XAML loads, so a change in the settings
swaps the dictionaries and builds the shell again (`MainWindow.ApplyDesign`, then `ShowShell`); playback goes on.

To add a design:

1. Add a name to `AppDesign` in `Core/Settings/AppSettings.cs`.
2. Copy `Styles/Designs/YouTube.xaml` to `<Name>.xaml` and change the values. `DesignFilesTests` fails when a key is
   missing.
3. Add it to `Choices.Designs` in `Helpers/Choices.cs`, with a name and a hint in both `Resources.resw`.
4. Take its picture for the first start and the installer with `tools/Demo/design_pictures.ps1`.

If a design needs a value that is still fixed in a page, make it a key in every design file and keep the old value in
`YouTube.xaml`. Do not ask for the design in pages (`if (design == …)`). The frame (`YtmFrameBrush`, `YtmPageBrush`,
`YtmPlayerBarBrush`, …) takes any kind of brush.

Where values are not enough, a design brings its own styles and templates: a dictionary like
`Styles/Islands/IslandsStyles.xaml` or `Styles/Apple/AppleStyles.xaml`, which `Designs.Load` puts behind the shared ones, so
that it wins (`Templates.xaml` is read after it, or the shared templates would keep the styles of `Theme.xaml`). It replaces entries of `Theme.xaml` and
`Templates.xaml` by using the same key; pages only name the key (`PlayerBarStyle`, `HeadPanelStyle`,
`SidePlaylistTemplate`, …). Styles in `Theme.xaml` that are based on a replaced one keep the original, so replace those, too.
Its class derives from `TemplateHandlers`, so its templates can use the shared hover and click handlers. When you move a
setting from a page into a style, add it to every design that replaces the style: nothing warns about a missing one.

What `Islands` uses, each switched on by a value of the design file:

- `YtmColorsFromCover`: `Core/CoverPalette` makes a palette from a cover (OKLCH, so text stays readable in every
  hue), and `Helpers/LivePalette` changes the shared brushes, which recolours everything on screen. There is only this one
  palette, or two covers would fight each other. `ShellPage.FollowCover` picks the cover: the one of the open album, playlist
  or artist, and the one of the song while the player page or the miniplayer is open. Hues that look dirty as
  dark surfaces (brown, olive, swamp green) go to the light buttons, and the surfaces take another colour of the cover or
  stay almost grey. The colours in the design file, for pages without a cover, are
  `CoverPalette.From(278, 0.07, 28, 0.085)`. Use the shared brushes
  (`{StaticResource Ytm…Brush}`), not new ones made from a `Ytm…Color`: those would keep the old colour. Within such a
  design, one colour value must always mean the same role.
- `YtmConnectedButtons`: `h:Connected.Buttons` on a panel shapes its buttons as pieces of one long button, `h:Connected.Rows`
  menu entries and cards as slices of one block (see corners below).
- `YtmSeekInSong`, `YtmHeadBand`, `YtmFillPlayingRow`, `YtmHeroPicks`: progress line in the song area, album head as a band,
  coloured playing row, quick picks in a `HeroPanel` (square covers of one size and a piece of the next one, where the row goes on).
- `YtmBareCovers`: `Helpers/Fade` takes the fill behind a cover away once the picture is there (see the pitfall on round
  corners below).
- `YtmThumbData`: shape of the thumbs (`Controls/ThumbIcon`), `-` for the Windows symbols.
- `YtmPlayShape`, `YtmPauseShape`: both ends of the movement on the play button (`Controls/PlayPauseIcon`), `-` for the
  Windows symbols, which change over at once. `Core/PlayPauseShape` builds every step in between as a path of its own,
  with the upright edges of both ends on whole pixels, and `Core/Glide` knows how far it is, also when it is turned round
  on the way. A storyboard only counts the time, so nothing runs while the icon stands still. The bars stay while the
  player only loads (`PlayPauseShape.Aim`): it stops for a moment at the start of every song.
- The played part of its progress line is `Controls/WavyLine`, the wave of Material 3. Its measures come from Google's source
  code (the comment there names the two places). The compositor moves it, in steps of 0.4 px: an animation for every frame of a
  143 Hz screen took about twice the processor time.

Corners in `Islands` follow one rule, and all numbers stand in the design file. What lies close to the edge of something round
runs along it: inner radius = outer radius − distance between the two edges. The panes have 36, so an entry of the side bar 8
inside has 28, a button of the player bar 12 inside has 24, a cover 4 inside a row of 20 has 16. What stands free follows Material 3
Expressive: what you press (buttons, chips, tabs, search box) is fully round, large covers and cards have 28. A row of buttons or a
block of cards counts as one thing that was cut (`Helpers/Connected`): the ends keep the radius of the style, the cuts get 12
(`YtmCutRadius`; tall buttons a quarter of their height), and a selected or switched-on button gets its full radius on both sides.
So does the main button of a row, whose style sets `h:Connected.IsSelected`. So give a new element the radius of its
place or of its height, never a number of its own, and after a change of a padding, check what lies inside.

`Apple` ("Floating" in the settings) is close to Apple Music on the Mac: a flat side bar over the whole height, a plain dark page
with a large title, small shelf titles, and a slim player bar that floats over the content, which scrolls blurred under it.
Only albums, playlists and the player page have colours of a cover, and then the whole window has them. The blur of the bar is a plain in-app
`AcrylicBrush` in `YtmPlayerBarBrush`; there are no shaders and no imitation of Apple's glass. Windows shows the
`FallbackColor` instead when its transparency effects are off. Apple's fonts and symbols may not be used here, so the
text is set in Segoe UI Variable and the thumbs are the app's own (`YtmThumbData`). Its styles are in
`Styles/Apple/AppleStyles.xaml`. What it uses besides `YtmSeekInSong`:

- `YtmContentRowSpan` 2 lets page, side bar and queue reach under the player bar; `YtmPlayerBarColumn(Span)` puts the bar
  beside the side bar. `NowPlayingStyle` does the same for the player page, which then needs no drawer.
- `Controls/PlayerSpace` is an empty element at the end of everything that scrolls. `ShellPage.UpdatePlayerSpace` gives
  all of them the height that the player bar covers: 0 when the bar has a row of its own or is hidden. A new page needs
  one as its last element (or in the footer of its list), otherwise its end stays under the bar.
- `YtmTallSideBar`: `ShellPage.UseTallSideBar` lets side bar, page and queue begin at the upper edge of the window and moves
  the fold button into the side bar, the account to its foot and the search to the right. The header stays on top of them, so
  it is still the title bar. The picture of an artist reaches up to the edge; `ShadeHead` puts a fill behind the header once that
  page has scrolled.
- `YtmWindowWash`: `Controls/WindowWash` paints two tones of the cover (`CoverTint.Halves`) behind the whole window.
  `CoverBackdrop` hands its cover over to it instead of painting inside the page, and `ShellPage` clears it for every other
  page. On the player page it shows the blurred cover itself: `Core/CoverBlur` works out a small soft picture once per cover on
  the CPU, and stretching it costs nothing. Symbols in the colour of the app turn white on a colour (`Tinted`).
- `YtmModesByPlay`, `YtmTimesOnHover`, `YtmNextData`, `YtmPlayerBarMaxWidth`: order of the buttons, times, skip symbols and
  largest width of the player bar.
- `YtmPageHeadings`: titles on the start page and the library, and a "›" after a shelf title instead of its button "More".
- `YtmHeadBand` without `YtmBandToEdge`: cover left, text right, songs below, inside the margins of the page.
  `YtmRepeatAlbumArtist` off leaves out the artist of a song when it is the one of the album.
- `NowCoverTemplate` and `ChipLineStyle` of its own: the cover on the player page keeps clear of the bar, and the arrows for the
  chips stand next to the line, as nothing may cover its ends (the colours of the window show through the page).

Below `YtmPlayerNarrowBelow` the player bar makes its buttons smaller and leaves out the times. Covers have a radius
of 8, rows and entries of the side bar, too; what you press on its own is fully round, and so is the player bar.

Frame (`Views/ShellPage.xaml`): a 64 px header that is also the title bar (menu button, mark, back, search,
account), the side bar on the left and the player bar (`Controls/PlayerBar.xaml`) at the bottom, hidden until
something plays. The side bar is a plain button stack and a `ListView` of playlists, not a `NavigationView`;
`ShellPage.Show(tag)` opens its places and the former library entries (`liked`, `songs`, `history`, …). It folds
into a narrow strip (`YtmSideBarMiniWidth`) with the menu button (kept as `SidebarCollapsed` in the settings) and always
below a window width of `YtmNarrowWidth`. Controls in the header must be listed in `UpdateTitleBar`, or they cannot be
clicked. The progress line on top of the player bar is a `Slider` with `ProgressLineSliderStyle`.

The minimize, maximize and close buttons are our own (`Controls/CaptionButtons.xaml`, on top of every page in `MainWindow`),
registered with Windows as non-client regions: XAML gets no pointer events there, and Windows minimizes and maximizes by
itself, so only close is handled in code. Windows also empties these regions whenever the window moves; `RegionsChanged`
puts them back. The control outlives a change of the design, so it takes its look in `ApplyDesign` and not from XAML. The miniplayer
has only a close button, see [Miniplayer](#miniplayer).

Building blocks:

- Content width: put `h:PageLayout.Centered="True"` on a page's scrolling content (or its `ListView`/`GridView`).
  It centres the content at most 1480 px wide and puts the side margin into the padding, so the scroll bar stays
  at the window edge.
- Tiles and song rows (`Styles/Templates.xaml`) show their play button and menu while `TileViewModel.IsHovered`
  is set; the template's code-behind sets it on pointer enter and exit. The play button calls
  `ContextMenus.Play`, which plays songs, albums, playlists and mixes and starts an artist's shuffle.
- Track rows (album, playlist, history) number album tracks and show covers elsewhere; thumbs and menu appear on
  hover. List rows get their 10 % hover and selected fill from the `ListViewItemBackground*` overrides in the
  theme; grid items stay flat.
- The current track is marked with `Controls/PlayingBars` (three bouncing bars, standing still while paused). It
  only animates while `IsActive` is set, so long lists run no animations.
- Tabs are `RadioButton`s with `TabRadioButtonStyle` in a grid with one star column each; `Ui.UpperCaseTabs`
  writes their labels in capitals and keeps the normal text as the automation name.
- Colour wash: `Controls/CoverBackdrop` takes a cover URL (http or file), decodes it at 16×16 and lets
  `Core/CoverTint` pick a dark tone of its main colour; a new colour blends over from the one on screen
  (`FadeTime`, 300 ms by default) and is cached per URL. Used on album and playlist pages and on the home page, there
  first with the first cover of the feed, then with the entry under the pointer (`ShelfView.ItemHovered`, 1.8 s). Only in
  designs with `YtmCoverWash`: the element has `x:Load="False"`, and the pages create it when the value is set.
- Album and playlist pages switch at a content width of 1000 between one column (head above the list) and two
  (head standing on the left, list on the right, together at most 1310 wide like the web). The head is one panel
  that `TrackListPage.Place` moves between the two hosts. Actions that used to be separate buttons (artist page,
  edit, delete, sort, share) are in the ⋮ menu next to play.
- The player page slides up from the player bar; `PlaybackService.SourceTitle` names the list it plays from.
  It covers the side bar, so there the menu button takes the side bar out of its column and slides it in over the
  page (`ShellPage.OpenDrawer`); `ResetDrawer` puts it back. The saved folded state does not change.
- `Controls/NowPlayingPanel` divides the player page, and the design brings the cover with its texts as `NowCoverTemplate`:
  YouTube scales both in a `Viewbox`, Islands frames the cover with `Controls/CoverFrame`, which sets the width of the pane. In
  windows that are narrow for their height Islands puts the cover above the queue.
- The volume slider lies in the grid of the player bar, so opening it moves nothing: in YouTube a box beside the speaker
  button, in Islands a pane above the options. For that pane the bar reaches 68 px over the page, because WinUI may cut off
  what sticks out of an element after a change of scale. Closed it is only transparent, which keeps the slider reachable
  with Tab and for screen readers, and lets clicks through to the page.
- Symbols are characters of Segoe Fluent Icons. Windows 10 does not have that font and shows them from Segoe MDL2 Assets, which has the
  same characters except for a few. Of those the app uses, `E733`, `F3BF` and `F3C0` are missing there (`Ui.HasFluentIcons`, `Ui.NoGlyph`,
  `ThumbIcon`). Look a new one up in [Microsoft's list](https://learn.microsoft.com/windows/apps/design/iconography/segoe-ui-symbol-font), and look at it with
  `YTM_DEMO_WINDOWS=10`.
- Menus of rows and tiles open through `ContextMenus` (`ShowAtButton`, `Handle`). While one is open, `IsMenuOpen` of the
  view model (`HoverViewModel`) keeps the buttons of the row visible, and `h:MenuButton.IsOpen` fills the three dots with
  `MenuOpenBrush` of the design.
- Loading: `Controls/LoadingSkeleton` (kinds `Shelves`, `Tiles`, `Rows`) shows grey pulsing shapes while
  `IsActive`; pages bind it to `VM.IsLoading` instead of a `ProgressRing`. It centres itself like the page
  content; inside a list's footer set `h:PageLayout.Centered="False"`.

### Miniplayer

`MiniPlayerWindow` has no title bar to be seen: `MiniPlayer.DragArea` lies below everything and is the title bar, so Windows moves the
window from any place, and `Passthrough` takes out what can be clicked (`MiniPlayer.Clickable`; put new buttons there). XAML gets no pointer
events on the rest, so the way in comes from `InputNonClientPointerSource` as well as from XAML, and a timer that only runs while the pointer
is there notices when it has left. `MiniPlayer.ShowControls` shows buttons and time while the window has the pointer or the focus. They fade in
their place, nothing moves, and at rest they take no clicks.

Everything in it goes by the edges of the cover: title 8 below the top with the close button at its middle, buttons and time at
the bottom, and from left to right the cover, the text with the first button, and the right margin. Add nothing that needs a line
of its own. What counts is what can be seen: capitals and feet of the letters (`TextLineBounds="Tight"`), and the symbol of a
button without a fill (`YtmMiniButtonsMargin`).

### Motion

Things move to show where something comes from, where it went or that a click arrived, never only to look nice. Nothing waits for a
movement: what was clicked is there at once, a click on the way turns it round, and everything stands still after about a third of
a second. With "Animation effects" of Windows off (`Motion.IsOn`) nothing moves or fades; look at that with `YTM_DEMO_STILL=1`.

- **What changes its place** (`Helpers/Motion`) moves like a weight on a spring (`Core/Spring`), which keeps its speed when it is turned
  round. The design sets the spring: `YtmMoveStiffness`, `YtmMoveDamping`. YouTube is quick and plain. Islands takes the numbers
  of Material 3 Expressive from Google's source (`ExpressiveMotionTokens`: 380 / 0.8, small things 800 / 0.6, `Motion.Quick`).
  Floating is calm. Large things do not swing, or a gap would open at the edge of the window.
  - `SlideMove` and `Motion.Arrive` move a transform and cost nothing. Use them whenever the layout stays the same.
  - `LayoutMove` calls back before every frame, for what has to be laid out anew. Side bar and queue use it.
- **What comes and goes in its place** fades (`Helpers/Fade`): `h:Fade.Shown` instead of `Visibility` for what depends on the pointer,
  `h:Fade.Seen` if it keeps its room, `h:Fade.Loading` for content that takes the place of the skeleton, `h:Fade.Image` for pictures.
  Until a picture has loaded it is invisible, because WinUI draws it before it raises `ImageOpened`; one that is loaded already shows
  at once. `h:Fade.KeepLast` keeps the last picture below until then, `h:Fade.Late` holds back the symbol that stands in for it and
  takes it away below a finished picture, or it would shine through while the page fades.
  Rows and tiles the pointer leaves within 100 ms do not fade out, or they would draw a trail behind it (`Fade.Leave`, called by
  `HoverViewModel.IsPointerOver`). So no `BrushTransition` for a hover fill: its time is fixed.
  `h:Fade.After` waits with `h:Fade.Seen` until what was in its place is gone: the thumb of a liked song and ⋮ share one.
- **What is chosen** (`Helpers/Marks`): `h:Marks.Slides` on the mark of a tab, `h:Marks.Fill` behind a button that can be on. In Islands the
  places of the side bar open from the middle (`h:Marks.Grows`) and connected buttons turn their corners (`Helpers/Connected`).
- **Side bar and queue** (`ShellPage.MoveFrame`): the page gets its new width frame by frame, and nothing on it may jump, least of all
  in the first frame. Most of it simply follows. What has another layout at another width is an `IReflows` (`Helpers/Reflow`): it
  remembers how it looks, knows how it is going to look, and mixes the two by `Reflow.Way`.
  - Sizes and margins go from one to the other: the row of large covers (`HeroPanel`), connected chips, the side margin
    (`PageLayout.MarginNow`, which jumps at 1100 otherwise), the head of an album.
  - What changes its line fades over in place, because it would fly across everything else: chips (`WrapPanel`), tiles
    (`h:Reflow.Tiles`), the title of an album. The same goes for an album page between one column and two.
  - A new control whose layout jumps at a certain width needs an `IReflows` as well. Compare the first two frames of the movement.
  - Shelves out of sight keep their width until the end (`ShelfView.Rests`), or a frame would take longer the more shelves there are.
  - `Controls/NavEntry` takes the symbol of an entry from its place in the strip to the one in the wide side bar, as the navigation
    rail of Material does.
  - The player page beside the side bar gets narrower and wider, too. Everything there follows except for synced lyrics: to lay out all
    lines takes several frames, so they do not get every width on the way (`LyricsView.BeginTurn`, see [Lyrics](#lyrics)).
- **Rows of the queue** (`Helpers/RowMoves`): whatever changes the order, the rows start where they were and glide to their new place
  (`ListSync` changes the list, the movement comes afterwards). The one that was moved goes above the others on a fill of its own.
  When more than three pass others (shuffle), all fade in where they belong now. A row that leaves the visible part is gone at once,
  because the list does not draw it on the way out.
- **Player bar**: when it comes in, the panes above it give up their room with it (`ShellPage.PlaceBar`).
- **Pages** fade in; `YtmPageShift` lets them come from the right when they lead on and from the left on the way back. The places
  of the side bar only fade, they stand beside each other. `Theme.xaml` takes the entrance movement of Windows away from lists: it
  would run for more than half a second on top of that.
- **Player page**: `YtmPlayerPageRise` 0 slides it up over the full height. In Islands a sheet with the corners of the page lies behind its
  panes (`NowSheetStyle`). Where the colours of the window show through it (Floating) the page below makes way first, and it only rises a
  little.

## Accessibility

**Screen readers.** A button that shows a state only by its colour or symbol is a `Controls/StateButton`: it says on or off, selected, or open or
closed. The state comes from `h:Connected.IsSelected` or from a `ThumbIcon` inside. Rows are read with `ToString()` of their item, which also
says that a song is playing. Pictures beside their title have `AccessibilityView="Raw"` (`Ui.Unread` in code). What changes away from the focus
goes through `Helpers/Speech`; an `InfoBar` only speaks by itself when it opens. `AccessibilityTests` finds the usual omissions.

**Keyboard.** `Helpers/PageFocus` takes the focus along to a new page and back to the entry it came from, but not after a click with the mouse.
`ShellPage.CoverPage` takes away what lies below the player page. F6 goes through the areas (`NextArea`), notices first. Lists that can be sorted
need `RowKeys.MoveOnArrows`: WinUI moves the row on Alt+Shift+arrow by itself, but tells nobody. An overlay that closes gives the focus back to
the button it came from.

**Contrast themes.** One solution for all designs. `Styles/Contrast` stands between the design and the shared styles: `Off.xaml` has the
roles that a contrast theme has to change (edges around fills, see-through fills, shades on covers), `On.xaml` the same keys and the colours of the
design with nothing but the colours of the system. So a style must not contain a colour; if it needs one, add a key to both files, or to the design
files if the designs differ. The empty `HighContrast` dictionaries in `Theme.xaml` and the styles of the designs leave the controls of Windows with
the colours it gives them; without them XAML would take `Default`. `HighContrastAdjustment` is `None`, or XAML would lay a box behind every
text. In code ask `Contrast.IsOn` only where no key helps (picture of an artist, lyrics).

**Text size.** XAML enlarges texts by itself, `Ui.TextScale` is for what has to make room: `ShellPage.FitText`, the side bar (`Designs.Load`), the
queue, the tray menu, and the miniplayer, which grows as a whole. With another contrast theme or text size `MainWindow.FollowWindows` builds the page again, as
after a change of the design, at the same place (`ShellPlace`).

**Contrast of the designs.** Titles and the grey texts in second place have at least 4.5 : 1 (WCAG AA) on the fills of the designs and on every tone of a
cover. `CoverTint.Readable` darkens tones of a cover
until that is so, `CoverPaletteTests` and `CoverTintTests` go through all hues. `YtmTextTertiaryColor` and `YtmTextDisabledColor` are paler; do not use them
for a text that says something.

**The installer** is WPF: colours only as `DynamicResource`, so that `WindowLook` can replace them; it also enlarges the window, and `WindowLook.Say` reads
out what has changed, as the live setting alone does nothing there.

### UiCheck

`tools/UiCheck` starts a copy in demo mode on a desktop of Windows that is not on the screen. It can have the focus there and take keys while somebody works on
the computer, and the focus frame is in the pictures.

```powershell
python tools/Demo/make_demo.py artifacts/demo
dotnet build YtmWindows.slnx
dotnet run --project tools/UiCheck -- src/YtmWindows.App/bin/x64/Debug/net10.0-windows10.0.22621.0/win-x64/YtmWindows.exe artifacts/demo artifacts/check `
  --design Islands --set YTM_DEMO_PAGE=album "until Play" "names" "walk" "marks" "shot page"
```

`names` finds controls without a proper name, `walk` goes all the way round with Tab and reports dead ends and a focus nobody can see, `marks` lists headings and
landmarks, `listen` prints what the app says on its own. `Program.cs` has all steps. It returns 1 if there was a problem.

`--contrast Aquatic` (or `Desert`, `Dusk`, `NightSky`) and `--text 200` let that one process believe in a contrast theme and larger text
(`Pretend/StartupHook.cs`); the settings of the computer do not change. The step `contrast Desert` switches while the app runs. Together with
`YTM_DEMO_STILL=1`, `YTM_DEMO_WINDOWS=10` and the step `size 960x600` that covers the settings a new page has to be looked at with.

Now and then a copy ends during the start with an access violation in `CoreMessagingXP.dll`: 16 of 400 while eight run at once. That only happens on the
other desktop; on the usual one none of 200 did, read out in the same way. Run it again.

## WinUI pitfalls

- **No `OpacityTransition` (or other implicit `*Transition`) next to composition handoff visuals.** In 0.2.0
  `Fade.Toggle` took `ElementCompositionPreview.GetElementVisual` of hover overlays, and the hover state of a
  button inside them set an opacity with an `OpacityTransition`: WinUI crashed with an access violation in
  `FacadeAnimationHelper::StartSingleAnimation` after hanging for some seconds (only with a real mouse, so
  UI Automation tests did not catch it). Button states now use storyboards with a generated `VisualTransition`,
  and fades are storyboards.

- A `BrushTransition` keeps the colour a brush had when it began. If that brush changes its colour (`LivePalette`), the old one stays
  until the blend is over and then jumps. Lay two fills on top of each other and fade them (`h:Marks.Fill`, the rows of the queue).
- A `VisualTransition` also holds back the setters of the state it leads to until it is over, for example the colour of a text.
- A `TransitionCollection` in a resource dictionary fails with E_FAIL as soon as somebody goes through the dictionary; write it into the
  style. `ListView` and `GridView` have no named default style, so a style for them has no `BasedOn`; the rest still comes from Windows.
- Never wait for a lock in an event that is raised during a layout (`EffectiveViewportChanged`, `SizeChanged`): the UI thread handles
  messages while it waits, and one that leads back into XAML ends the app (0xC000027B). See `Preload.Tell`.
- A `CornerRadius` cuts every layer inside on its own. In the half covered pixels of the curve the lower layer shines through
  the upper one: a gradient or shade over a light cover leaves a bright rim. `CompositeMode`, `CacheMode` and a group opacity
  do not help. Lay nothing over or under a picture that reaches its round corners.
- The corners of a `RectangleClip` cannot be animated ("property was not found"), its edges can.
- There is no blur for text without Win2D, but shadows are blurred: a `DropShadow` with `TextBlock.GetAlphaMask()` on a visual
  that draws nothing itself is the blurred text, and `BlurRadius` can be animated (`LyricsView.MakeHaze`).
- `ShelfView` inside an `ItemsRepeater` causes an endless layout loop. Use an `ItemsControl`.
- A `ResourceDictionary` with a `Source` cannot be changed from code (0x800F1000). Values that change go into a dictionary
  of their own that is merged after it (`LivePalette.Values`).
- Never leave the app resources without a key while pages are on screen, not even for a moment: a control that looks it up
  ends the app (0xC000027B). `Designs.Load` adds the new files before it removes the old ones.
- An empty `x:String` resource cannot be read from code (E_FAIL). Use a placeholder such as `-`.
- `ListViewItem` ignores its `CornerRadius` (the resource `ListViewItemCornerRadius` counts) and does not redraw a
  `Background` that is set after it was made. See `Helpers/PlayingRow`. `GridViewItem` takes `GridViewItemCornerRadius`, for its
  focus frame, too, and cuts its content with it: keep texts out of its corners.
- Buttons with an icon have no text a screen reader could read, and neither have buttons whose content is a panel with icon
  and text. Icon buttons get their name from `Resources.resw` (`<x:Uid>.AutomationProperties.Name`; `StringFilesTests`
  fails when a tooltip has none), the others point to their text with `AutomationProperties.LabeledBy`. List rows are read
  with `ToString()` of their item.
- Everything after the dot of a text in `Resources.resw` is a property of the element with that `x:Uid`. A text
  `Design.Hint` read from code therefore breaks the page with `x:Uid="Design"`; name it `Design_Hint`.
- `x:Bind` does not call a function again when its argument becomes null: the text goes, but what `VisibleIf` has shown stays. Bind to a
  bool property instead (`HasFailed`).
- Two visual state groups that set the same property (for example the foreground on hover and when checked) fight
  each other when one state ends. Give each property to one group only.
- `Parent` of a `ScrollViewer`'s content is not reliable. To move an element between hosts, clear every host first.
- A focused list or slider handles arrow keys (also with Ctrl or Shift) and Space before any `KeyboardAccelerator`
  of the page runs. `ShellPage.Key` therefore also routes these shortcuts through `OnPreviewKeyDown`.
- A clicked button keeps the focus and takes the next Space as another click. After a click Space goes to the player instead
  (`ShellPage.IsSpaceForPlayer`), until a key has moved the focus (`FocusFrame.IsLeftByPointer`). Exceptions: text fields,
  `ToggleSwitch`, `CheckBox` and `ComboBox` keep Space after a click, as everywhere in Windows. Sliders and tabs (`RadioButton`) do not:
  Space has no effect on them after a click. While a screen reader runs, Space always stays with the focused control, because
  it can move the focus without a key that the app sees. Narrator does not set
  `SPI_GETSCREENREADER`, so `Helpers/ScreenReader` also looks for it in the registry.
- A `ListView` marks Enter as handled, so `KeyDown` in XAML never sees it. `Helpers/RowKeys` listens with
  `handledEventsToo`.
- XAML also draws the focus frame when a program sets the focus. `Helpers/FocusFrame` keeps it for the keyboard: Tab, arrow
  and page keys turn it on, a press of a mouse button turns it off. In *Islands* its colours are the
  `…FocusVisualPrimaryBrush` keys; `ListViewItem` and `GridViewItem` have keys of their own.
- A `VisualTransition` without `From` and `To` also runs when a template is applied, and until it is over WinUI holds back
  the setters of the other state groups. In the menus that was 100 ms without icons, then a jump to the full width in the
  middle of the opening animation. Name the states of the fade (`Styles/Islands/IslandsMenus.xaml`).
- A `GroupName` of radio buttons reaches over the whole window. `QueuePanel` exists twice, so its tabs have none and
  are grouped by their parent.
- `AutoSuggestBox` consumes Esc, so clearing it uses `PreviewKeyDown`.
- A `DispatcherQueueTimer` that only its own `Tick` handler refers to is garbage collected and stops. Keep it in a
  field.
- After the main window has closed, the dispatcher queue still runs timers and queued callbacks while XAML is already
  gone. One that then touches a control ends the process with 0xC000027B in `CoreMessagingXP.dll`. The `Closed` handler
  of `MainWindow` therefore stops every timer (`CleanUp`); add new ones there.
- A call on the UI thread that waits inside COM, like `MediaPlayer.Dispose`, throws mouse clicks and keys away that come in
  meanwhile, with the warning sound of Windows. `PlaybackService.Dispose` therefore closes the player on another thread.
- A collapsed element in an `Auto` column still gets the grid's `ColumnSpacing`. For optional columns (the chart
  place in song rows) set the gaps with margins instead.
- **A member called `Content` in the code of a page** hides `Page.Content`, and the XAML compiler only says `WMC9999: XamlType cannot be
  cast to DirectUIXamlType`, without a file name.
- **A `KeySpline` belongs to one key frame.** Setting the same one on another key frame throws `E_INVALIDARG`, and inside of a callback of
  XAML that ends the app. So no `static` ones in a control: the shell is built again for another design or language.
- **`GetAlphaMask` of a text** always shows the text as it is now. To keep a picture of how it was, lay out a second one.
- **An element whose content is higher than its `Height`** is laid out as high as the content and then cut off, round corners
  included. Limit the content (`MaxHeight`) as well when a height is animated.

## Test fixtures

1. Sign in with the app, then record: `dotnet run --project tools/FixtureDump -- dumps`
2. Sanitise: `python tools/FixtureDump/sanitize.py dumps tests/YtmWindows.Core.Tests/Fixtures <Fixture.json>`
3. **Review the diff before committing.** The script removes account name, tokens and your own playlists, but personalised pages (home feed, liked songs, radio) still reveal what you listen to. Replace titles, artists and IDs with neutral placeholders, as in the existing fixtures.

`dumps/` is ignored by git and must never be committed.

## Roadmap

The roadmap is in the [README](../README.md#roadmap).
