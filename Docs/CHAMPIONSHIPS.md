# Championship browser (WPF and Avalonia)

Both desktop shells expose **赛事 / Championships** using `Core/Championships`.
The UI is read-only: no registration credentials, result uploads, or automatic scoring.

## Navigation

Championship → edition → phase/season → division. Each edition defines its own
phases and divisions; there are no hardcoded 2026/three-division assumptions.
Tabs show published standings, round results with selected-driver stage times,
the phase calendar, and reference documents. Search and a locally saved EA ID
provide filtering and a star marker. Sorting is disabled to preserve official
rank order. Null times/points show an em dash; zero remains zero. Imported source
warnings (duplicate IDs, inconsistent totals, unclassified rows) remain visible.
Dates are displayed as published, without inventing daily closing times.

## Fetching and cache

The public Gitee commit endpoint resolves `ztmz/ztmz_championship/master` to a SHA.
All JSON and image URLs use that SHA, preventing mixed revisions while publishing.
The reader validates document kind/version, required arrays, result values,
stage counts and repository-relative paths before atomically caching files.
Assets require SHA-256 verification. Downloads have timeouts and size limits.
Failed refreshes can reopen the previous validated catalog; offline pages are
available only if they were previously downloaded at that revision.

The cache and preferences are under LocalApplicationData/ZTMZClub/championships.
Refresh checks the latest revision; already cached immutable files are reused.
Selecting another phase/edition cancels obsolete requests. Reference links open
in the system browser and may require connectivity even when tables are cached.

## Artwork

The optional edition `cover` has repository-relative `path`, `sha256`, `alt`, and
`topHeightFraction` (0.01–1, default 1, retained as repository metadata). Both native
front ends display the complete image with its original proportions in the information
tab. The page header uses the same layout as the other application pages.
An unavailable image leaves the information text and reference links usable.
Original documents are linked only from the reviewed references manifest.

## Verification

- `dotnet build src/ZTMZ.PacenoteTool.WpfGUI/ZTMZ.PacenoteTool.WpfGUI.csproj`
- `dotnet build src/ZTMZ.PacenoteTool.Avalonia/ZTMZ.PacenoteTool.Avalonia.csproj`
- `dotnet test src/ZTMZ.PacenoteTool.Portable.Tests/ZTMZ.PacenoteTool.Portable.Tests.csproj --filter FullyQualifiedName~ChampionshipTests`
- `dotnet test src/ZTMZ.PacenoteTool.Avalonia.Tests/ZTMZ.PacenoteTool.Avalonia.Tests.csproj --filter FullyQualifiedName~ChampionshipViewTest`

The portable tests cover path traversal, unsupported/HTML responses, malformed
stage arrays, null/long-duration formatting, pinned URLs, offline cache, and a
failed newer catalog preserving the last valid snapshot. The native test creates
the Avalonia page and visits all four sections without network access.

## Championship gallery

Both desktops open on a wrapping card gallery. Each catalog championship may provide
`description`, `years`, and `cover` (`path`, `sha256`, `alt`). Covers use the same pinned,
checksum-verified cache as edition artwork; missing or invalid images show a text fallback.
Click a card to open its detail view. Back retains the current filters. Years remain inside
the series. The current artwork credits 迅游加速器 and EPZ explicitly for the 2026 season.
