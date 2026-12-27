# Desktop guide

Open `zh-cn.html` or `en-us.html` locally to preview edits. The two pages share
`guide.css` and `guide.js`. Building either desktop app inlines both files via
[`DesktopGuide.targets`](../../build/DesktopGuide.targets) and ships two offline
pages in `Assets/Guide`. Keep the pages together for chapter-level language switching.

Use matching article IDs and order in both editions. The table of contents uses
the section and article headings. Add common search terms to `data-keywords`.
Use `<b>` for exact UI labels from the main language pack and `<strong>` for emphasis.

Run the shared packaging, link and label checks from the repository root with
`dotnet test src/ZTMZ.PacenoteTool.Avalonia.Tests --filter DesktopGuideTest`
or `dotnet test src/ZTMZ.PacenoteTool.Tests --filter DesktopGuideTest` on Windows.
