# Mod manager

The terminal builds source projects before calling the manager. A packaged client can use the same .NET 8 assembly through a project reference or invoke the CLI. The target must be an existing plugins directory. Pass the directory containing `catalog.json` as the catalog root.

```bash
dotnet build tools/mod-manager -c Release
manager=tools/mod-manager/bin/Release/net8.0/ModManager.dll
dotnet "$manager" plan host "$plugins" mods RepoStats.Tracer EnemyOrbMerge
dotnet "$manager" install host "$plugins" mods RepoStats.Tracer EnemyOrbMerge
dotnet "$manager" remove host "$plugins" mods RepoStats.Tracer
dotnet "$manager" install everyone "$plugins" mods
dotnet "$manager" install client "$plugins" "$bundle"
dotnet "$manager" remove client "$plugins" "$bundle"
```

`plan` prints the relative paths and old and new SHA-256 hashes for an install or update. It reads the target without writing. `install` and `remove` return zero on success. A failure returns a nonzero exit code and a diagnostic on stderr.

`host` accepts individual host-only IDs. `everyone` syncs all everyone entries from a checkout. `client` syncs a packaged catalog into the same everyone set. Both group operations take no IDs. A sync removes stale group members, including all members if the set is empty. Removal reads ownership from the target even if the original package is gone.

## Local API

```csharp
using RepoStats.Mods;

var manager = new Manager(plugins, bundle, Selection.Client);
IReadOnlyList<Change> changes = manager.Plan(remove: false);
manager.Apply(remove: false);
manager.Apply(remove: true);
```

Use `Selection.Host` with IDs after the removal flag or `Selection.Everyone` with a checkout catalog root. Each change exposes `Path`, `Before` and `After`. A null hash means the file is absent. Apply checks the current inputs again under a per-target lock. Handle validation, JSON and filesystem exceptions before reporting success.

## Packages and dependencies

- Source projects produce `bin/Release/netstandard2.1/<id>.dll` beside the project. The manager installs that DLL at the plugins root.
- A prebuilt entry uses `prebuilt/<author>-<id>-<version>`. The manifest must match the ID, version and dependency list. Include `<id>.dll` at the package root. Additional DLLs retain their relative paths under `plugins/<id>/`. The manager skips the root manifest, icon, README and changelog. It rejects other files, links, unsafe paths and duplicate DLL names.
- Add a supplied dependency as a prebuilt entry with `"dependencyOnly": true` to keep it out of the menu and group selection. Its path must match the requested package identifier. Mark dependencies used by the everyone set as `everyone`. For example, use ID `UnlimitedOrbs` with path `prebuilt/TheRavenNest-UnlimitedOrbs-1.0.3` and the manifest's own dependencies.
- A previously managed dependency must match the requested identity and recorded hashes. For an external dependency, the manager checks `plugins/<author>-<id>-<version>/manifest.json` and the adjacent `<id>.dll`. This layout supports packages with an empty dependency list. External files stay outside the ledger.
- BepInEx is a prerequisite. The manager checks sibling `core/BepInEx.dll` and `core/0Harmony.dll`. For a pinned pack it also checks the sibling `manifest.json` for the exact pack version. For a manual installation without that manifest, supply the original pack under `prebuilt/<package identifier>/` with its manifest and `BepInExPack/BepInEx/core/` files for hash comparison. Loader setup is separate from plugin management.

## Packaged clients

Include only everyone entries and their required packages. Replace each compiled source entry with a `dll` entry and include the payload. Every entry needs a `hashes` object keyed by destination-relative DLL paths with SHA-256 hex values. For prebuilt packages use keys such as `Example/Example.dll`. Keep the manifest and dependency pins with the payload. The manager rejects host-only entries and source projects in client mode.

```json
[
  {
    "id": "Shared",
    "kind": "dll",
    "path": "payload/Shared.dll",
    "requirement": "everyone",
    "dependencies": ["BepInEx-BepInExPack"],
    "hashes": {
      "Shared.dll": "<SHA-256 of payload/Shared.dll>"
    }
  }
]
```

## Ownership and recovery

Each destination keeps `.repo-stats/installed.json` with the selected roots, their dependency closures and file hashes. A file stays until its last owner is removed. Keep the ledger with the destination. The manager stages and checks all new files before replacing any originals. If interrupted, retry install or removal to roll back a pending transaction before rechecking the request.

Older menu installs and manually copied DLLs have no ownership record. Move conflicting DLLs outside the plugins tree before the first managed install. For a modified managed DLL, save the edit separately and restore the recorded version before retrying. Settings, stats, external dependencies and unrelated plugins stay in place.

Run `./tools/mod-manager/Test-ModManager.ps1` in PowerShell to exercise a temporary client target, recovery, retry and ownership conflicts.
