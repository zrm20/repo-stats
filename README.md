# R.E.P.O. Statistics Mod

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

## Future possibilities

- Web-based statistics dashboard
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

For a first run, host with one unmodded guest. Have both players hit an enemy and take damage, then break a valuable and finish a level. Make a note of who did each action and compare that sequence with the host log.

### Build from source

Use the .NET 8 SDK or newer on macOS, Windows, or Linux. Create a `refs` folder at the project root with these compile-time references.

| Copy from | Files |
| --- | --- |
| Host's `BepInEx/core` directory | `BepInEx.dll`, `0Harmony.dll` |
| Windows game's `REPO_Data/Managed` directory | `UnityEngine.dll`, `UnityEngine.CoreModule.dll` |

You can copy these references from the PC to the Mac once and reuse them. The tracer finds game methods at runtime, so compilation does not require `Assembly-CSharp.dll`.

```sh
dotnet build src/RepoStats.Tracer -c Release
```

If the machine is offline, add `-p:NuGetAudit=false`. This project uses local DLL references and has no NuGet package dependencies.

The build writes `src/RepoStats.Tracer/bin/Release/netstandard2.1/RepoStats.Tracer.dll`. Install that DLL on the host.
