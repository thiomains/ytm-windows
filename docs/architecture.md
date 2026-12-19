# Architecture

## Projects

| Path | Content |
|---|---|
| `src/YtmWindows.Core` | Authentication, InnerTube client, parsers, play queue, stream handling. No UI. |
| `src/YtmWindows.App` | WinUI 3 app (MVVM with CommunityToolkit) |
| `tests/YtmWindows.Core.Tests` | xUnit tests for Core, using JSON fixtures |
| `tools/FixtureDump` | Developer tool that records API responses (not part of the solution) |

## Conventions

- Parsers search the JSON recursively with `JsonNav` (`FindFirst`, `FindAll`, `Text`, `Thumbs`, ...) instead of using fixed paths. Unknown renderers are skipped.
- Every new parser gets a fixture test.
- Actions that change the account (like, subscribe, save) update the UI immediately and roll back with an error message if the request fails.

## Notes on the API

- The speed dial on the home feed is a `musicGridCarouselShelfRenderer` with `lockupViewModel` tiles. These have no subtitle.
- "Play all" on song grids is only `videoId` + `params`; `next` must be called without `playlistId`.
- Personal mixes (`RDTMAK...`) have no page of their own and are played through `next`.
- Mix playlist IDs: `RDAMVM` + video ID, `RDAMPL` + playlist ID. An artist tile's play button (`RDAO...`) is the shuffle mix, not the radio.
- Radio continuations are sent in the body of `next` together with `playlistId`.
- Search filters use `params` as in ytmusicapi. Filtered lists continue with `nextContinuationData`.
- A play is reported by calling `videostatsPlaybackUrl` and `videostatsWatchtimeUrl` from the `player` response after 10 seconds of listening.
- Fragmented DASH m4a streams carry an edit list that makes Media Foundation end playback at once. `FragmentedMp4.FixEditLists` patches the first block.

## WinUI pitfalls

- `ShelfView` inside an `ItemsRepeater` causes an endless layout loop. Use an `ItemsControl`.
- `x:Bind` does not call a function again when its argument becomes null. Bind to a bool property instead.
- `AutoSuggestBox` consumes Esc, so clearing it uses `PreviewKeyDown`.

## Test fixtures

1. Sign in with the app, then record: `dotnet run --project tools/FixtureDump -- dumps`
2. Sanitise: `python tools/FixtureDump/sanitize.py dumps tests/YtmWindows.Core.Tests/Fixtures <Fixture.json>`
3. **Review the diff before committing.** The script removes account name, tokens and your own playlists, but personalised pages (home feed, liked songs, radio) still reveal what you listen to. Replace titles, artists and IDs with neutral placeholders, as in the existing fixtures.

`dumps/` is ignored by git and must never be committed.

## Roadmap

- Queue panel: reorder, autoplay section and chips, save as playlist
- Lyrics, related tracks, now-playing view, keyboard shortcuts
- Create, edit and reorder playlists
- Library: songs, profiles, sorting, history
- Explore: new releases, charts, moods and genres
- Settings (audio quality, language and region), volume normalisation, mini player, taskbar buttons, app icon

Not planned: podcasts, comments, uploads, casting, account switching, video view.
