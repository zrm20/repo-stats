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

**B** opens Breakdown and **P** opens Player Profile. Both views use **C/R/L** for Career, Run, and Round. Press **S** to pick a run or round in its corresponding scope. To choose a round from another run, pick the run first in Run scope.

In Breakdown, **T** picks a crew. Use **Up/Down** to select a player and **Enter** to open their profile in the current scope. In Player Profile, use **Left/Right** to switch players and **Up/Down** to scroll history. **Esc** returns to Breakdown and restores the scope and selection when you entered from the table. **U** refreshes and **Q** quits.

The viewer opens SQLite read-only. A crew is the exact set of player IDs recorded over a run. Player totals cover rounds where that player was recorded. Team totals cover every round in the selected scope, including valuable loss without player attribution. Sample mode also shows combat. The tracer currently persists valuable-loss events.

## Develop and package

With Node.js 24 and npm available, run these commands from this directory.

```sh
npm ci
npm start -- --sample
```

To build a release locally, use an official Node.js 24 distribution on your target platform and run `./package-release.ps1 -OutputDirectory dist` in PowerShell. The **Viewer** GitHub Actions workflow builds and smoke-tests both platforms, uploads the archives as build artifacts, and publishes them to GitHub Releases on `viewer-v*` tags.
