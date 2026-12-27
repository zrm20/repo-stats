# LovePotion

Install LovePotion on each client that wants custom lines. The holder chooses the line and the game sends the finished text through normal chat. Listeners can use the original game.

## Installation and configuration

Quit R.E.P.O. and follow the [plugin setup](../../README.md#rebuild-and-install-plugins). Run `bash scripts/plugins.sh`, choose **Install/update** and select **4**. Launch once and quit to generate `BepInEx/config/repo-stats.LovePotion.cfg` in the active profile.

```ini
[LovePotion]
PhraseSource = Both

[Debug]
EnableDebugHotkeys = false
```

Save a UTF-8 JSON array in `BepInEx/config/LovePotion/phrases.json`. Create the `LovePotion` directory if needed. Restart to reload the settings and phrases.

```json
[
  "I'd carry you all the way back to the truck.",
  "{holderName} has a crush on {playerName}.",
  "My heart says {{yes}}, {playerName}!"
]
```

The game supplies the nearest eligible other player's name or `this potion` as `{playerName}`. The local holder supplies `{holderName}`. Double a brace to print it literally. The engine substitutes each token once. It skips entries with missing names, unknown tokens, unbalanced braces, blank output, control characters, angle brackets, leading slash commands or more than 120 UTF-16 code units after expansion.

- `GameOnly` skips file access and delegates every time.
- `UserOnly` picks uniformly among eligible entries. With none available the potion stays silent and retries after three seconds. Check `BepInEx/LogOutput.log` for a startup warning if the file is missing, unreadable, malformed or empty.
- `Both` defaults to a 50/50 choice between the game and the eligible pool. With an empty pool it delegates to the game.

## Debug spawn

Set `EnableDebugHotkeys = true` and restart. In a fully generated gameplay level, aim into open space and press **F11** as the host or solo player. The plugin looks up the shared love potion prefab and spawns a real valuable 1.5 units ahead of the camera. This allows testing outside the Academy. The host spawns a room object for everyone to grab. Each press adds a valuable to the run, so use a test run.

If nothing appears, check the BepInEx log for a blocked position, missing prefab or unavailable level. Guests can test their own phrases by grabbing the host's potion.

## Engine interface

Construct `new PhraseEngine(configDirectory, source)` at startup. In `UserOnly`, log a non-null `LoadDiagnostic` once. Call `Select(playerName, holderName)` once per utterance. A null result delegates to the original generator, an empty string requests the game's silent retry and any other result is the custom line.

## Build and check

Use the .NET 8 SDK or later, R.E.P.O. v0.5.4 and BepInEx. For a different Steam library, pass `-p:RepoGameDir="D:/SteamLibrary/steamapps/common/REPO"` to both commands. For a separate BepInEx profile, also pass `-p:BepInExCore="C:/path/to/BepInEx/core"`.

```sh
dotnet build other-mods/LovePotion -c Release
dotnet run --project other-mods/LovePotion/tests -c Release
```

The checks use temporary files and controlled random draws. For gameplay verification, record results in [#8](https://github.com/zrm20/repo-stats/issues/8).

- **Solo** — With debug disabled, F11 should do nothing. Enable it and try a wall, then open space outside the Academy. Grab the spawned potion with `UserOnly` and a single line using both names. Check the typed line and TTS for the holder's name and `this potion`. Repeat in English and another locale. Check the 120-character boundary, release, switching objects, the 5–15 second cooldown and ordinary chat.
- **Host** — Spawn with F11. Both clients should see the potion. Use a distinctive host line and check both clients hear it. Repeat with only the host modded.
- **Guest** — Confirm F11 cannot spawn a potion. Grab the host's potion with a distinct guest line and verify the host hears it. Repeat with only the guest modded using a naturally occurring potion.
- **Both directions** — Try different modes and locales. Check missing and broken files for vanilla fallback in Both and silence in UserOnly. Test simultaneous grabs, crouching, interrupted chat, disabled targets and the nearest of two other players within 10 units.
