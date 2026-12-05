# AepSharp

C# parser for Adobe After Effects .aep project files. Port of [boltframe/aftereffects-aep-parser](https://github.com/boltframe/aftereffects-aep-parser).

## Build & Test

- Build: `dotnet build`
- Test: `dotnet test`
- Format: `dotnet format --no-restore`

## Versions and releases

- A pull request does not change `<Version>` in `src/AepSharp/AepSharp.csproj`. It adds its notes to
  `## [Unreleased]` in `CHANGELOG.md`, marking a break **Breaking:** and a changed reading in the upgrade table.
- A release is chosen, not automatic: one pull request sets `<Version>`, renames Unreleased to that version with
  the date, and adds its link; after it merges, pushing the tag `v<Version>` publishes the package
  (`.github/workflows/release.yml`).
- Release when a consumer needs a change, not after every merge: a fix to something PrixRender reads today is
  released as soon as practical, while feature work collects under Unreleased.
- A feature still being built stays `internal` (the tests see internals) until it is complete, and becomes public in
  the release that finishes it. So main can always be released, and a fix never waits for a feature.

## Architecture

- `src/AepSharp/Rifx/` — internal RIFX (big-endian RIFF) binary reader
- `src/AepSharp/` — public AEP model classes and parsing logic
- `test/AepSharp.Tests/data/` — .aep test fixtures from the Go repo
