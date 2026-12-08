# Run journal

Download and extract the release archive for Windows x64 or Linux x64. Each archive includes Node.js, SQLite support through Node, and the viewer's npm dependencies. Keep the launcher, `app`, and `runtime` together. Linux builds use the official glibc-based Node runtime.

On Windows, start the viewer from PowerShell in the extracted folder. By default it opens `%LOCALAPPDATA%\RepoStats\stats.db`.

```powershell
.\repo-stats-viewer.cmd
.\repo-stats-viewer.cmd --db "C:\path with spaces\stats.db"
.\repo-stats-viewer.cmd --sample
```

On Linux, pass the path to a copied or mounted database.

```sh
./repo-stats-viewer --db '/path/to/stats.db'
./repo-stats-viewer --sample
```

Use **Tab** and **Up/Down** to navigate, **Enter** to drill down or toggle the recorded round roster, and **Esc** to go back. **P/T** switch players and crews, **C/R/L** switch scopes, **U** refreshes, and **Q** quits. Use **Page Up/Page Down** to scroll an expanded roster.

The viewer opens SQLite read-only. A crew is the exact set of player IDs recorded over a run. Player views include rounds where that player was recorded. Observed valuable loss is a crew metric. Sample mode also shows combat totals and player combat breakdowns. The tracer currently persists valuable-loss events.

## Develop and package

With Node.js 24 and npm available, run these commands from this directory.

```sh
npm ci
npm start -- --sample
```

To build a release locally, use an official Node.js 24 distribution on your target platform and run `./package-release.ps1 -OutputDirectory dist` in PowerShell. The **Viewer** GitHub Actions workflow builds and smoke-tests both platforms, uploads the archives as build artifacts, and publishes them to GitHub Releases on `viewer-v*` tags.
