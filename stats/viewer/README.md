# R.E.P.O. Stats web viewer

Extract the Windows x64 ZIP or Linux x64 tarball from GitHub Releases. Keep the launcher, `app`, and `runtime` together. The launcher starts a local HTTP server and opens your browser. Keep its terminal open while using the viewer and press Ctrl+C to stop it.

On Windows, the launcher opens the recorder database at `%LOCALAPPDATA%\RepoStats\stats.db` by default.

```powershell
.\repo-stats-viewer.cmd
.\repo-stats-viewer.cmd --db "C:\path with spaces\stats.db"
```

On Linux, pass the path to a copied or mounted recorder database.

```sh
./repo-stats-viewer --db '/path/to/stats.db'
```

Use `--no-open` to print the URL without launching a browser. The server picks an available loopback port by default. Specify `--port PORT` to reuse a particular URL.

Player profiles cover all rounds where that Steam ID was recorded. They count valuable losses across solo and multiplayer runs when the recorder identified the player as the last grabber. Crew profiles group runs by the exact set of Steam IDs registered across each run. Crews show recorded enemy deaths, player deaths by cause, round participation, and observed valuable loss. The recorder stores combat events at round level and valuable loss as observed damage. The Weapons used table shows recorded shots, landed melee hits, and enemy damage by weapon for player and crew profiles, runs, and rounds. Item breakdowns and confirmed break counts are unavailable. Use **Refresh** to reload the recorder database, which the viewer opens read-only.

## Develop and package

From this directory, with Node.js 24 and npm installed:

```sh
npm ci
npm run build
npm start -- --db /path/to/stats.db
```

Windows developers can omit `--db` to use the default recorder path. Rebuild after editing the React app and reload the page.

To build a release locally, use an official Node.js 24 distribution on the target platform and run `./package-release.ps1 -OutputDirectory dist-release` in PowerShell. The **Viewer** GitHub Actions workflow packages and smoke-tests both platforms, then publishes the archives on `viewer-v*` tags.
