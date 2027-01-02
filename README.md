# R.E.P.O. Statistics Mod

Track all work in [GitHub Issues](https://github.com/zrm20/repo-stats/issues).
See [Contributing](CONTRIBUTING.md) to report a bug, propose a mod or pick up work.
Agents start with [AGENTS.md](AGENTS.md).

## Repository layout

- [Recorder](mods/source/RepoStats.Tracer) contains the Windows BepInEx plugin that captures gameplay and writes statistics to SQLite.
- [Viewer](stats/viewer) contains the React web app and local server that reads the database and displays statistics.
- [Database](stats/database) contains the SQLite schema and migrations. The recorder embeds these files in its DLL, and the viewer release smoke test uses them to create its test database.
- [Source mods](mods/source) includes the recorder and gameplay plugins such as [BellaBlaster](mods/source/BellaBlaster) and [DuckMultiplier](mods/source/DuckMultiplier).
- [Prebuilt packages](mods/prebuilt) contains third-party mods with their original manifests and assets. The [catalog](mods/catalog.json) lists both kinds.

## Mod catalog

`mods/catalog.json` is an ordered array. Each entry describes one mod.

| Field | Contract |
| --- | --- |
| `id` | Stable, case-insensitively unique name. Start with an ASCII letter or digit and use only ASCII letters, digits, dots, underscores and hyphens. |
| `kind` | `source` for a .NET project or `prebuilt` for an intact package. |
| `path` | Relative to `mods/` with forward slashes. Use `source/<id>/<id>.csproj` or `prebuilt/<package-directory>`. |
| `requirement` | `host-only` for the host or `everyone` for the host and every guest. |
| `dependencies` | Array of Thunderstore package identifiers. Copy prebuilt dependencies verbatim from the manifest. Source projects declare the BepInEx pack without a version pin. Use an empty array when there are no dependencies. |

To add a source mod, append its entry and build a single `<id>.dll` for `netstandard2.1`. The menu uses catalog order. It passes `RepoGameDir` and `BepInExCore` to each build, along with `TracerReferences` and `TracerUnityReferences` for the recorder. See the [mod manager](tools/mod-manager/README.md) for package layouts and dependencies.

## Rebuild and install plugins

Use Git Bash on Windows or Bash on Linux. The scripts require Perl with `JSON::PP` (included in Git for Windows) and GNU coreutils. The menu builds the manager with the .NET 8 SDK or newer and runs it on .NET 8. Source builds require local REPO and BepInEx references. On Linux, point to the Windows game files in your Steam library.

```bash
bash scripts/init.sh
bash scripts/plugins.sh
```

Run init once from the repository root. Enter the game directory containing `REPO_Data/Managed` without quotes. On Windows, use a path like `D:/SteamLibrary/steamapps/common/REPO`. Init offers the old `PATH_TO_REPO.txt` value if present. Press Enter for the game's `BepInEx/plugins` directory or enter your mod manager's active profile plugins directory.

Init saves `gameDir` and `pluginsDir` in the ignored `repo-stats.local.json`. Edit that file to change paths. The scripts use BepInEx assemblies from the profile's sibling `core` directory when present and otherwise use the game's `BepInEx/core`.

Quit the game before installing or uninstalling. Run `bash scripts/plugins.sh` each time you want to manage mods. For **Install/update** or **Uninstall**, enter `1` for RepoStats.Tracer, `2` for BellaBlaster or `3` for DuckMultiplier. Choose `4` for EnemyOrbMerge. Combine host selections with spaces, such as `1 4`. Choose `e` by itself to manage the entire everyone set. The current catalog contains only host mods.

**Build only** lists source mods individually in catalog order, including everyone mods. It skips prebuilt packages such as EnemyOrbMerge and omits the `e` option. Press Enter on an empty prompt to cancel.

- **Install/update** builds selected source mods in Release, checks prebuilt packages and resolves dependencies before changing the target. EnemyOrbMerge needs BepInExPack 5.4.2304 and UnlimitedOrbs 1.0.3.
- **Uninstall** removes tracked files for the selection and keeps dependencies still in use. It preserves the statistics database, SQLite sidecar files, settings and other plugins.
- **Build only** produces Release DLLs under each project's `bin/Release/netstandard2.1` directory.

Existing DLLs from the previous menu are unmanaged. Move them outside the plugins directory before installing with the new manager. Keep the per-directory `.repo-stats/installed.json` ledger for later updates and removal.

## Windows client installer

See the [client installer guide](tools/client-installer/README.md) for local builds, manual sharing, Steam setup and terminal use. The build requires an everyone mod and a local versioned BepInEx pack.

## Product vision

Build a passive statistics collection mod for R.E.P.O. that records multiplayer gameplay and provides meaningful short-term and lifetime statistics without altering gameplay.

## Core statistics

### Individual player statistics
- Damage dealt to enemies
- Damage received
- Enemies killed
- Kills by enemy type
- Player deaths
- Deaths by enemy type

### Team statistics
- Total monetary value lost through item damage
- Total damage dealt
- Total kills and deaths
- Levels completed

Individual monetary damage attribution is optional and should only be implemented if it can be reliably determined.

## Reporting scopes

- **Level:** Statistics for an individual level.
- **Run:** Cumulative statistics across consecutive levels.
- **Lifetime:** Historical statistics across multiple runs.
- **Crew:** Potential support for separate multiplayer groups.

## Technical requirements

- No modifications to gameplay.
- Host-only installation is acceptable.
- Identify players using persistent identifiers.
- Persist statistics across game restarts.
- Store raw events and derive aggregate statistics.
- Prevent duplicate event collection.
- Avoid inaccurate player attribution.
- Support development and compilation on macOS.
- Support installation and integration testing on Windows.
- Distribute builds through GitHub Releases.

## MVP

A C# plugin using BepInEx and Harmony that captures gameplay events and persists them locally in a structured format.

## Initial technical investigation

- Identify available game methods and network events.
- Determine host versus client visibility.
- Validate damage and kill attribution.
- Identify player death causes.
- Detect monetary value changes on damaged valuables.
- Understand player identity and run lifecycle.
- Evaluate existing libraries and mods for reusable functionality.

## Stats viewer

The [web viewer](stats/viewer/README.md) opens player and crew profiles in your browser using the local recorder database. Download and extract the Windows x64 ZIP or Linux x64 tarball from GitHub Releases. Both include the Node runtime and the built web app.

On Windows, run `./repo-stats-viewer.cmd` from the extracted folder to open the local tracer database. On Linux, run `./repo-stats-viewer --db /path/to/stats.db` with a copied or mounted tracer database.

### Publish a Linux tester update

The [first tester prerelease](https://github.com/zrm20/repo-stats/releases/tag/tester-v0.1.0) was assembled manually and verified on Linux with Proton. Use a new `tester-v*` tag for each update. These tags require a manual release upload. The `viewer-v*` workflow publishes viewer archives only.

1. Start with a clean checkout of the commit you intend to tag. Build the tracer with the .NET SDK and the four DLLs in `refs/` listed under [Build from source](#build-from-source). Run `dotnet build mods/source/RepoStats.Tracer -c Release` to produce `mods/source/RepoStats.Tracer/bin/Release/netstandard2.1/RepoStats.Tracer.dll`. The references are local build inputs.
2. On Linux x64 with official Node.js 24 and PowerShell, run the commands below from the repository root. The package script bundles Node and the built viewer. The smoke test exercises the packaged launcher with a test database.

   ```sh
   pwsh -File stats/viewer/package-release.ps1 -OutputDirectory dist/tester-build
   node stats/viewer/smoke-release.mjs dist/tester-build/repo-stats-viewer-linux-x64/repo-stats-viewer
   ```

3. Rename the staged viewer directory to `repo-stats-tester-<version>-linux-x64`, where `<version>` includes the leading `v`. Copy `RepoStats.Tracer.dll` and the previous release's `INSTALL.txt` into that directory beside `repo-stats-viewer`. Update the instructions if the install steps changed. Keep the launcher and `runtime/node` executable. Archive just that directory as a `.tar.gz` with the same name. Check the archive for the launcher, `app/`, `runtime/`, DLL, and instructions. Include only these files and directories so local databases and build references stay out of the release.
4. Push the tag for the commit used to build both components. Publish a GitHub prerelease with the bundle attached, and confirm it appears under **Assets**. For example, from the repository root with GitHub CLI authenticated:

   ```sh
   git tag -a tester-v0.1.1 -m "Linux tester v0.1.1"
   git push origin refs/tags/tester-v0.1.1
   gh release create tester-v0.1.1 --verify-tag --prerelease --generate-notes \
     dist/tester-build/repo-stats-tester-v0.1.1-linux-x64.tar.gz
   ```

To update, extract the asset, quit the game, and replace the existing tracer DLL in the active BepInEx profile. Launch the viewer from the new bundle with `--db` pointing to the existing database in the game's Proton prefix. Verify a newly hosted round appears in the viewer when testing recorder changes.

## Future possibilities

- Player leaderboards
- Historical run comparisons
- Shared persistence across hosts
- In-game scoreboards
- Personal records and achievements

## Non-goals for MVP

- Custom gameplay mechanics
- In-game UI
- Remote backend infrastructure
- Mandatory installation by every player
- Individual monetary damage attribution

## Gameplay tracer

Install the tracer only on the Windows host. It records the callbacks the host sees, including player identity, health changes, deaths and revives, enemy damage and death, valuable damage and destruction, and level and run transitions. It leaves overlapping callbacks visible so you can compare what one action triggers.

### Install and follow the log

1. Install [BepInExPack for R.E.P.O.](https://thunderstore.io/c/repo/p/BepInEx/BepInExPack/) on the host.
2. Copy `RepoStats.Tracer.dll` into that installation's `BepInEx/plugins` directory. If you launch through a mod manager, use the active profile's `BepInEx/plugins` directory.
3. Launch the game with BepInEx. From the directory containing that `BepInEx` folder, run one of these commands.

**PowerShell**

```powershell
Get-Content -LiteralPath .\BepInEx\RepoStats.Tracer.log -Tail 100 -Wait
```

**Bash or Zsh**

```sh
tail -n 100 -F ./BepInEx/RepoStats.Tracer.log
```

Bash and Zsh can follow the file wherever it is accessible, including a mounted Windows folder. Press Ctrl+C to stop following it. The plugin appends to the file and creates a new session ID on every launch. The file contains display names and Steam IDs when the host has them.

Look for `hook=tracer.ready` and its installed count. `hook.missing` means the method name was absent on that build. `hook.failed` means the patch could not be installed. Gameplay lines show the callback name, entry timestamp, arguments, and any available state before and after the call. `session` and `seq` identify individual lines. A damage argument describes what the callback received, and a health or value change shows what the tracer observed on the object. One gameplay action can produce several lines.

On a modded Windows host, the recorder saves successful `ItemGun` shots, firearm damage, and landed melee hits during playable rounds. Shots are counted per discharge, including misses. Enemy damage is the health removed by an identified weapon, capped at the enemy's remaining health. A melee hit counts once per enemy whose health decreases. The recorder uses the game's shooter ID for projectile damage when available and the weapon's last grabber for shots. Events without a resolved player appear in crew totals.

For a weapon check, have the host and an unmodded guest each fire a hit, a miss, and a dry fire, then land a melee hit and swing at empty space. Compare the viewer's **Weapons used** totals with those actions. The host log still includes `ItemGun.ShootRPC`, `ItemGun.ShootBulletRPC`, `HurtCollider.EnemyHurt`, and `EnemyHealth.Hurt` for diagnosis. Existing databases upgrade automatically. Weapon totals start when the updated tracer records a round.

For a first run, host with one unmodded guest. Have both players hit an enemy and take damage, then break a valuable and finish a level. Make a note of who did each action and compare that sequence with the host log.

### Build from source

Use the .NET 8 SDK or newer on macOS, Windows, or Linux. Create a `refs` folder at the project root with these compile-time references.

| Copy from | Files |
| --- | --- |
| Host's `BepInEx/core` directory | `BepInEx.dll`, `0Harmony.dll` |
| Windows game's `REPO_Data/Managed` directory | `UnityEngine.dll`, `UnityEngine.CoreModule.dll` |

You can copy these references from the PC to the Mac once and reuse them. The tracer finds game methods at runtime, so compilation does not require `Assembly-CSharp.dll`.

```sh
dotnet build mods/source/RepoStats.Tracer -c Release
```

If the machine is offline, add `-p:NuGetAudit=false`. This project uses local DLL references and has no NuGet package dependencies.

The build writes `mods/source/RepoStats.Tracer/bin/Release/netstandard2.1/RepoStats.Tracer.dll`. Install that DLL on the host.

### SQLite persistence on Windows

When the tracer observes entry into a playable level, it creates
`%LOCALAPPDATA%\RepoStats\stats.db` on the recording host. The plugin uses Windows'
built-in SQLite library. Install the tracer DLL as described above.

The database stores runs, rounds, Steam player identities, observed player registration
per round, valuable-loss events, enemy deaths, and player deaths. A valuable's last grabber is stored as evidence.
The actor field stays empty until responsibility can be established. The totals represent
observed `BreakRPC` loss amounts. Destruction accounting, enemy combat, and multiplayer
roster coverage still need gameplay validation.

Open the database in a SQLite reader to inspect the saved recaps. For example:

```sql
SELECT level, round_number, outcome, value_loss_events, observed_value_loss
FROM round_value_recaps
ORDER BY started_at DESC;
```

`round_enemy_recaps` reports player kills and enemy deaths by round and enemy type.
When the player's death callback supplies no resolvable enemy, the recorder credits
the most recent enemy that reduced that player's health within the previous five
seconds. The enemy name stays blank when there is no qualifying hit.
The tracer records these counts from observed death state changes in new rounds.

```sql
SELECT round_id, enemy_name, player_kills, enemy_deaths
FROM round_enemy_recaps
ORDER BY round_id, enemy_name;
```

A normal exit marks any active run and round as interrupted. After an abrupt exit, their
saved data remains available, with the end time and outcome unset. The database is local
to the recording host. Existing tracer logs remain available for diagnostics.

`players.last_color` shows the most recent body color recorded during play.
`round_players.character_color` shows the last body color observed in that round.
Both use `#RRGGBB`. Existing databases add these columns on the next playable round,
and older records leave them blank.

### Recover a round from the tracer log

With Node.js 22.13 or newer, find the playable round's `LevelGenerator.Start` line
in `RepoStats.Tracer.log`. Pass its `session` and `seq` values to preview the import.

```powershell
node mods/source/RepoStats.Tracer/backfill-round.mjs <tracer-log> <session> <seq>
```

Add `--apply` to back up and update `%LOCALAPPDATA%\RepoStats\stats.db`.
Use `--db <path>` to select another existing database. The script requires a
logged transition out of the level and skips rounds already in the database.
It imports one round as a standalone run using the logged roster, combat
deaths, and observed value-loss events.
