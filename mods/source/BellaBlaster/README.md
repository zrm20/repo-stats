# Bella Blaster 0.3.0

During a playable level, the host rolls once when any player's Photon Blaster finishes charging. The default chance is 10%. A hit spends one battery bar, skips the beam and starts normal cooldown. Bella drops in front of the muzzle when space allows. If the muzzle is blocked, the plugin looks for nearby space, including around the holder's feet. If placement fails after retries, the shot stays suppressed and the plugin logs the failure.

## Host installation and configuration

Copy `BellaBlaster.dll` into the host's active `BepInEx/plugins` folder. The plugin uses the game's network messages and built-in Bella prefab. Guests should be able to join without installing it. The 0.2.7 host log confirmed seven drops across two players. Guest-side visuals and a fresh-profile 0.3.0 co-op test remain unverified.

Start the game and quit from the menu. BepInEx creates `BepInEx/config/repo.othermods.bellablaster.cfg` if missing. Existing settings survive upgrades, so check for any enabled test modes or a 100% chance left over from testing.

```ini
[Gameplay]
BellaChancePercent = 10

[Debug]
EnableDebugHotkeys = false
ObserveOnly = false
SuppressOnly = false
```

To adjust the odds, edit `BellaChancePercent` in the existing file and restart the game. Use a whole number from 0 to 100. At 0 all shots fire normally. At 100 every eligible shot attempts a drop. The default 10% is independent per shot. Debug controls and routine shot and placement logs are off by default. Startup messages, warnings and errors remain in `BepInEx/LogOutput.log`.

## Build and verify

From the repository root, run these commands in PowerShell.

```powershell
dotnet build mods/source/BellaBlaster -c Release
.\mods/source\BellaBlaster\Test-BellaRoll.ps1
```

The DLL is in `mods/source/BellaBlaster/bin/Release/netstandard2.1/`. Set `-p:RepoGameDir="C:/path/to/REPO"` if Steam uses a different library. Set `-p:BepInExCore="C:/path/to/BepInEx/core"` if the game and BepInEx are in separate folders.

The test compiles the plugin's roll helper and supplies every roll from 0 through 99 at each percentage. It checks the default, hit count and number of draws. Gameplay and networking require the live checks below.

## Host debug keys

No extra spawn plugin is required. Launch once and quit, then edit the active host profile's `BepInEx/config/repo.othermods.bellablaster.cfg`. Set these values in the existing section and restart.

```ini
[Debug]
EnableDebugHotkeys = true
ObserveOnly = true
```

Use a test run. These are real items and enemies. Face open space in a fully generated playable level. The controls also work in solo play.

| Key | Action |
| --- | --- |
| F6 | Spawn a Photon Blaster ahead of you and charge it to 100% after registration. Check the log for `F6 charged blaster`. |
| F7 | Spawn Bella ahead of you without firing. Compare `Bella drop target` and `Bella body after 0.6s` and confirm she moves on both screens. |
| F8 | In replacement mode, switch to 100% unless already at 100%, then switch to 10%. Check the log for the new chance. Restart to restore the configured value. |

With `ObserveOnly = true`, F6 and F7 still work, shots remain normal and F8 is ignored. Observation takes priority if both test modes are enabled. All debug settings default to false. Restart after changing modes.

## Phase 1 shot tracing

Launch once through the host's usual mod profile and quit to generate `BepInEx/config/repo.othermods.bellablaster.cfg` in that profile. Set the following value and restart the host.

```ini
[Debug]
ObserveOnly = true
```

Observation leaves shots unchanged at any configured chance. Check the same profile's `BepInEx/LogOutput.log` for `mode=ObserveOnly` and `Verified ItemGun.StateSet prefix=ObserveShot`. If either is missing, check the profile, DLL location and startup errors before testing.

In a generated level, alternate shots between the host and an unmodded guest. Expect one `ShotRequest` with `from=Buildup requested=Shooting`, `laser=True` and `qualifies=True` per completed charge. Confirm a normal beam, one bar spent and normal cooldown on both screens. Cancel a charge, try an empty gun and fire another weapon. None should produce a qualifying record.

Records capture requests before the game applies them. Battery is the pre-shot count. Gun and last grabber use Photon view IDs or local instance IDs. The last grabber is the game's attribution hint and may be stale. Unavailable values appear as `unknown`. See the [implementation ticket](IMPLEMENTATION.md) for test tracking.

## Phase 2 beam suppression

Set these values in the host's existing configuration and restart.

```ini
[Debug]
EnableDebugHotkeys = true
ObserveOnly = false
SuppressOnly = true
```

Check for `mode=SuppressOnly` and `Verified ItemGun.StateSet prefix=HandleShot`. Every eligible shot is suppressed regardless of `BellaChancePercent`. F6 remains available. F7 and F8 are disabled and the plugin skips Bella initialization.

1. Enter a level and press F6. Cancel a partial charge and check that no bar is spent.
2. Fully charge and fire. Expect no beam, beam sound, damage or Bella. Check for a normal cooldown and a single `SuppressedShot` log entry with `after=Reloading` and one fewer bar, such as `batteryBefore=5 batteryAfter=4`.
3. Fire again through the last bar. Verify the empty gun cannot fire. Confirm another weapon works normally.
4. Repeat with an unmodded guest firing. Check both screens and try two blasters simultaneously. Each gun should have its own log ID and lose exactly one bar per completed charge.

## Phase 4 combined test

Set the following values in the host profile and restart. Confirm the log shows `mode=Replacement` and `configuredChance=100%`.

```ini
[Debug]
EnableDebugHotkeys = true
ObserveOnly = false
SuppressOnly = false

[Gameplay]
BellaChancePercent = 100
```

1. Press F6 in open space. Fire once and wait for Bella to become visible and drop. Expect one Bella, no beam, one bar spent and normal cooldown.
2. Try a wall, a corner and the floor. Bella should appear on your side of obstacles. Record any missing drop, including the direction you aimed.
3. Fire the last bar and try again while empty. Check for extra enemies or unexpected ammo use. Repeat with an unmodded guest, then fire two guns simultaneously. Confirm each player sees the same enemies.

F7 creates an independent Bella, so leave it alone while counting drops. F8 changes the session chance. For normal play, set the chance to 10, disable debug hotkeys and restart.
