# Privacy

YTM for Windows has no server of its own, no telemetry and no advertising. The developer receives nothing from the app. It does
talk to the services below, because it plays music from them or downloads what it needs. Like every server, they see your IP address.

This page describes the current state of `main`. The installer itself connects to nothing.

## What the app sends, and where

| Where | What | When | How to turn it off |
|---|---|---|---|
| Google and YouTube | Your sign-in, searches, what you open and play, likes and changes to playlists, language and region, with the cookies of your account | While you use the app | Not possible: this is what the app is for |
| YouTube | That you have played a song and for how long, for your history and recommendations | After 10 seconds of a song | *Settings → Playback → Report played songs to YouTube* (on by default) |
| YouTube | Requests for songs that are on the screen, so that they start at once | While you look at a list | *Settings → Playback → Preload visible songs → Off* |
| [LRCLIB](https://lrclib.net), a free lyrics database | Artist, title and length of the song, the name and version of the app, its ID at LRCLIB (the same for everyone) and a link to this project. Nothing about you or your account | While the lyrics are open | *Synced lyrics* on the first start, or later under *Settings → Playback* (on by default) |
| GitHub | Requests for new versions of the app, [yt-dlp](https://github.com/yt-dlp/yt-dlp) and, if the PC has no JavaScript runtime, [Deno](https://github.com/denoland/deno). Nothing about you or your account | App: 30 seconds after the start and every six hours. yt-dlp: once a day. Deno: once a month | The app: *Settings → Updates → Update automatically* (on by default; the portable version never looks). Without the other two no song plays |
| Discord, through the Discord app on your PC | Title, artist, album, cover address and link of the song. People who can see your activity on Discord see them | While a song plays | Off by default: *Settings → Playback → Show the playing song on Discord* |
| Your own network and YouTube | The name in the cast menu (*YTM* and the name of your computer, or one of your choice), the playing song and the commands of the phone. Everyone in your network can see the name; a new phone can control the playback once you have allowed it | While it is on | Off by default: *Settings → Cast → Receive Cast from your phone* |

yt-dlp and Deno run on your computer. yt-dlp gets the cookies of your account in a temporary file that is deleted afterwards, and
uses them for YouTube only.

You sign in with [WebView2](https://learn.microsoft.com/microsoft-edge/webview2/concepts/data-privacy), the browser component of
Windows. It is made by Microsoft and may send diagnostic data to Microsoft, depending on your Windows settings.

The privacy policies of these services: [Google](https://policies.google.com/privacy),
[GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement),
[Discord](https://discord.com/privacy), [Microsoft](https://privacy.microsoft.com/privacystatement).

## What stays on your computer

Sign-in, settings, cache and log are in `%LOCALAPPDATA%\YtmWindows`; the [README](README.md#signing-in-and-local-data) lists every
file. The session is encrypted with Windows DPAPI, so other Windows accounts cannot read it.

*Settings → Help and about → Report a problem* shows a report without names, folders, songs and addresses. The app never sends it:
you read it, copy it and decide where it goes.

## Deleting your data

- *Sign out* deletes the session of the app and everything the browser used for signing in has stored, including your Google account.
  If you close the app right after it, the browser part follows on the next start.
- When you uninstall the app under *Settings → Apps → Installed apps*, a check box deletes everything in
  `%LOCALAPPDATA%\YtmWindows`. If you uninstall without a window, for example with winget, the folder stays and you can delete it yourself.
- What Google has stored about your account is under [myactivity.google.com](https://myactivity.google.com/).

Questions about privacy: [open an issue](https://github.com/thiomains/ytm-windows/issues), or write to the address in
[SECURITY.md](SECURITY.md) if it should not be public.
