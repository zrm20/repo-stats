# LovePotion

The phrase engine reads `LovePotion/phrases.json` once relative to the active BepInEx config directory. Save a UTF-8 JSON array and restart to reload it.

```json
[
  "I'd carry you all the way back to the truck.",
  "{holderName} has a crush on {playerName}.",
  "My heart says {{yes}}, {playerName}!"
]
```

The game supplies the nearest eligible other player's name or `this potion` as `{playerName}`. The local holder supplies `{holderName}`. Double a brace to print it literally. The engine substitutes each token once. It skips entries with missing names, unknown tokens, unbalanced braces, blank output, control characters, angle brackets, leading slash commands or more than 120 UTF-16 code units after expansion.

## Engine interface

Construct `new PhraseEngine(configDirectory, source)` at startup. In `UserOnly`, log a non-null `LoadDiagnostic` once. Call `Select(playerName, holderName)` once per utterance. A null result delegates to the original generator, an empty string requests the game's silent retry and any other result is the custom line.

- `GameOnly` skips file access and delegates every time.
- `UserOnly` picks uniformly among eligible entries or requests silence.
- `Both` defaults to a 50/50 choice between the game and the eligible pool. With an empty pool it delegates to the game.

## Build and check

Use the .NET 8 SDK or later and R.E.P.O. v0.5.4. The engine uses the game's Newtonsoft.Json assembly. For a different Steam library, pass `-p:RepoGameDir="D:/SteamLibrary/steamapps/common/REPO"` to both commands.

```sh
dotnet build other-mods/LovePotion -c Release
dotnet run --project other-mods/LovePotion/tests -c Release
```

The checks use temporary files and controlled random draws. Game integration is tracked in [#8](https://github.com/zrm20/repo-stats/issues/8).
