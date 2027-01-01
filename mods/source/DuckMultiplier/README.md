# Duck Multiplier 0.2.0

Throw a charged rubber duck in a playable level. Each heavy impact that triggers the weapon's quack creates one more duck if there is room. Copies can multiply on their own bounces. Light squeaks and idle hops leave the count alone.

The limit applies to each original and its copies together. At the default of 12, one original can produce up to 11 additional live ducks. Destroying a duck frees a slot. The count resets on each new level. A surviving duck starts its own group there.

A copy uses the game's regular item prefab. It inherits the source's remaining battery rounded down to a whole percentage after the bounce. If that bounce spends the last charge, the copy starts empty. The plugin tries several nearby positions and skips the spawn if all are blocked.

## Install and configure

Install on the solo player or multiplayer host. The host creates the copies using the game's room objects. Guest compatibility still needs a live check.

Quit the game and run `bash scripts/plugins.sh` from the repository root. Select **1** for install/update, then **3** for DuckMultiplier. For a manual install, copy `DuckMultiplier.dll` into the active BepInEx plugins folder.

Launch the game once, then quit and edit `BepInEx/config/repo.othermods.duckmultiplier.cfg` in the active profile.

```ini
[Gameplay]
MaxDucks = 12
```

Use a positive whole number and restart the game. Set it to 1 to disable multiplication. With 3, a single original can add two copies.

## Debug hotkeys

The hotkeys default to off. For solo or host testing, set the following in the same config file and restart the game.

```ini
[Debug]
EnableDebugHotkeys = true
```

Enter a fully generated playable level and face open space. Each press creates a real rubber duck with a full battery. Leave at least 1.5 metres clear in front of you.

| Key | Action |
| --- | --- |
| F9 | Drop a duck ahead of you for pickup and a manual throw. |
| F10 | Launch a duck along your aim. Aim at a wall several metres away to test the first bounce. |

For a quick cap check, set `MaxDucks = 3` and press F10 once. Look for `Duck ready. Battery=100%, launched=True` in `BepInEx/LogOutput.log`. The first two successful multiplications should log `Group size=2/3` and `Group size=3/3`. Each new keypress starts a separate group. Set `EnableDebugHotkeys = false` and restart to turn off the keys and extra logging.

## Build and check

Run these commands from the repository root in PowerShell.

```powershell
dotnet build mods/source/DuckMultiplier -c Release
.\mods/source\DuckMultiplier\Test-DuckGroups.ps1
```

The DLL is in `mods/source/DuckMultiplier/bin/Release/netstandard2.1/`. Use `-p:RepoGameDir="C:/path/to/REPO"` and `-p:BepInExCore="C:/path/to/BepInEx/core"` for a different installation. The cap checks exercise the same group accounting used by the plugin.

## Gameplay verification

- **Solo** — Check `BepInEx/LogOutput.log` for `Patched ItemRubberDuck.Quack`. Start with a charged duck in an open room. Throw it at a wall and check that each heavy bounce adds one moving copy. Follow a copy through its next bounce. Repeat at limits 1, 3 and 12. Check two originals, a tight corner, an empty battery and idle hops. Destroy one duck at the limit and check that the next bounce fills the slot.
- **Item registration** — Pick up the original and a copy separately. Check battery, inventory slots and persistence after a save and reload. In the next level, check that each surviving duck can start its own group.
- **Host** — With an unmodded guest, alternate throws, then throw two ducks together. Check that each group respects the host's setting and both players can pick up the copies.
- **Guest** — Compare visible counts, trajectories, damage and battery with the host. Check for duplicate or missing ducks after simultaneous bounces.
