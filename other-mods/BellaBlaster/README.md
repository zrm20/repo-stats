# Bella Blaster

This BepInEx plugin rolls a 10% chance when a Photon Blaster beam starts during a playable level. On a successful roll, Bella spawns just past the muzzle with a forward kick. The spawn is skipped if the muzzle is obstructed.

Build from the repository root with `dotnet build other-mods/BellaBlaster -c Release`. Set `-p:RepoGameDir="C:/path/to/REPO"` if Steam uses a different library. Set `-p:BepInExCore="C:/path/to/BepInEx/core"` if the game and BepInEx are in separate folders.

Copy `bin/Release/netstandard2.1/BellaBlaster.dll` into the active profile's `BepInEx/plugins` folder. In co-op, install the DLL on every client so each client initializes the extra enemy. The host makes the roll.
