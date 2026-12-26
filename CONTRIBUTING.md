# Contributing

Thanks for helping with YTM for Windows. This file explains how to propose a change and what a change must meet before it is merged.

By taking part you agree to follow the [Code of Conduct](CODE_OF_CONDUCT.md). Security problems are reported privately, see [SECURITY.md](SECURITY.md).

## Language

All project text is in English: code, comments, UI strings, documentation, commit messages, issues and pull requests.

## Before you start

- Look through the existing issues first.
- For anything bigger than a small fix, open an issue and describe the idea before you write code. This saves you work if the change does not fit the project.
- Read [docs/architecture.md](docs/architecture.md). It explains the layout of the code and the pitfalls we already know.
- Out of scope: podcasts, comments, uploads, casting to other devices, account switching and a video view (see the [roadmap](README.md#roadmap)).

## Set up

You need Windows 10 (build 19041) or later, the [.NET 10 SDK](https://dotnet.microsoft.com/download) and the other requirements listed in the [README](README.md).

```powershell
dotnet build YtmWindows.slnx
dotnet test tests/YtmWindows.Core.Tests
```

## Workflow

We use [GitHub flow](https://docs.github.com/get-started/using-github/github-flow).

1. Fork the repository and create a branch from `main`. Name it `feat/…`, `fix/…`, `docs/…` or `refactor/…`.
2. Make small, focused commits.
3. Open a pull request against `main` and fill in the template.
4. Address review comments by pushing more commits. Pull requests are squash-merged, so the history stays clean.

`main` must always build and pass the tests.

## Commit messages

We follow [Conventional Commits 1.0](https://www.conventionalcommits.org/):

```
<type>(<optional scope>): <description>

<optional body>

Signed-off-by: Your Name <you@example.com>
```

- Types: `feat`, `fix`, `docs`, `test`, `refactor`, `perf`, `build`, `ci`, `chore`.
- Write the description in the imperative, lower case, without a trailing period: `fix(player): resume after the session is renewed`.
- Mark breaking changes with `!` after the type or a `BREAKING CHANGE:` footer.

## Developer Certificate of Origin

Every commit must be signed off to certify the [Developer Certificate of Origin](https://developercertificate.org/): you wrote the change or have the right to submit it under the project's MIT license. Add the line with:

```powershell
git commit -s
```

Forgot it? Fix the last commit with `git commit --amend -s --no-edit`, or all commits of a branch with `git rebase --signoff main`. A CI check rejects pull requests with unsigned commits.

The sign-off is not a cryptographic signature. Signing commits with your own key is welcome but not required.

## Code

- Follow the [.NET coding conventions](https://learn.microsoft.com/dotnet/csharp/fundamentals/coding-style/coding-conventions). The `.editorconfig` in the repository sets the formatting. Run `dotnet format` before you commit; CI runs `dotnet format --verify-no-changes`.
- Nullable reference types are on. Do not silence warnings with `!` unless you can say why it is safe.
- Put logic into `YtmWindows.Core` and keep the app project thin. Core has no UI dependency.
- Parsers use `JsonNav` instead of fixed paths and skip renderers they do not know.
- Actions that change the account (like, subscribe, save) update the UI at once and roll back with an error message when the request fails.
- Comments explain why, not what.

## Tests

- New logic needs tests in `tests/YtmWindows.Core.Tests` (xUnit, Arrange-Act-Assert).
- A new parser needs a fixture test.
- Fixtures must contain no personal data. Follow the steps in [docs/architecture.md](docs/architecture.md#test-fixtures) and review the diff before you commit.
- Never commit cookies, tokens, `session.bin`, `dumps/` or log files, and never attach them to an issue.

## Screenshots

Take screenshots for issues, pull requests and the README in demo mode (see
[docs/architecture.md](docs/architecture.md#demo-mode)), never with your own account: they would show your name,
playlists and listening history.

## User interface and accessibility

- Every interactive element and every list item needs an accessible name (`AutomationProperties.Name`) so screen readers read it properly.
- Everything must work with the keyboard alone, with visible focus.
- Use theme resources, not fixed colours, so high contrast and dark mode work.
- Aim for [WCAG 2.2](https://www.w3.org/TR/WCAG22/) AA and follow the [Windows accessibility guidance](https://learn.microsoft.com/windows/apps/design/accessibility/accessibility-overview).

## Translations

UI strings live in `src/YtmWindows.App/Strings/<language>/Resources.resw`; English (`en-US`) is the reference. To add a language, copy the English file to a new folder named after the language tag (for example `fr-FR`), translate the values (keep the `{0}` placeholders), and add the language to `Loc.Supported` in `src/YtmWindows.App/Helpers/Loc.cs`. Check every page for cut-off text.

## Dependencies

Add a package only when it is needed, and open an issue first. The license must be compatible with MIT (MIT, Apache-2.0, BSD). Do not commit binaries or copies of yt-dlp.

## Releases

Versions follow [Semantic Versioning 2.0](https://semver.org/). User-visible changes are recorded in `CHANGELOG.md` in the [Keep a Changelog](https://keepachangelog.com/) format: add an entry under `[Unreleased]` with your change.

Maintainers release like this:

1. Set `<Version>` in `Directory.Build.props`, and move the `[Unreleased]` entries in `CHANGELOG.md` to a new version section with the date.
2. Commit (`chore: release x.y.z`) and push to `main`.
3. Tag and push: `git tag -a vx.y.z -m "vx.y.z"` and `git push origin vx.y.z`.

The release workflow checks that the tag matches the version, runs the tests, builds self-contained x64 and ARM64 packages with [Velopack](https://velopack.io/) (installer, portable zip, full and delta update packages, one channel per architecture) and publishes a GitHub release with the changelog section as notes. Installed apps pick the new version up from there.

`tools/pack.ps1` builds the packages; the release workflow runs the same script. To try the installer, install the [`vpk`](https://docs.velopack.io/) tool and give the package another name, so that it does not replace the app you use. Set `YTM_DATA_DIR` to an empty folder before you start the installer, then the test copy also has settings of its own and begins with the first start:

```powershell
./tools/pack.ps1 -Version 0.0.1 -PackId ytm-windows-test -PackTitle "YTM Test"
```

For the update path, pack an older and a newer version into one folder (`-Output`) and start the installed app with `YTM_UPDATE_SOURCE` set to that folder.

## Pull request checklist

- [ ] The build and tests pass (`dotnet build`, `dotnet test`).
- [ ] `dotnet format --verify-no-changes` is clean.
- [ ] Commits follow Conventional Commits and carry a sign-off.
- [ ] New logic has tests, and fixtures contain no personal data.
- [ ] New UI has accessible names and works with the keyboard.
- [ ] Documentation and the roadmap are updated where needed.
