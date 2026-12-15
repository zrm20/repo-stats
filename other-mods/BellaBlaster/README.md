# Bella Blaster

During a playable level, the host rolls a 10% chance each time any player's Photon Blaster finishes charging. On a successful roll, the gun spends one battery bar and enters its normal cooldown. Bella launches from the muzzle in place of the beam. If the muzzle is blocked, the blaster fires normally.

Build from the repository root with `dotnet build other-mods/BellaBlaster -c Release`. Set `-p:RepoGameDir="C:/path/to/REPO"` if Steam uses a different library. Set `-p:BepInExCore="C:/path/to/BepInEx/core"` if the game and BepInEx are in separate folders.

Copy `bin/Release/netstandard2.1/BellaBlaster.dll` into the host's active profile under `BepInEx/plugins`. The mod uses the game's built-in network messages and Bella prefab so joining players can use an unmodded game.

For a co-op test, launch once to generate `BepInEx/config/repo.othermods.bellablaster.cfg`. Set `BellaChancePercent = 100` under `[Gameplay]` and restart the host game. Have an unmodded guest fire into open space during a level. Check that both players see Bella and no beam, and that the blaster spends one battery bar. Restore the setting to `10` for normal play.
