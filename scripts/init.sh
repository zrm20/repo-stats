#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."
config=repo-stats.local.json

if [[ -e $config ]]; then
    echo "$config already exists. Edit it directly to change paths."
    exit 0
fi

default_game=
if [[ -f PATH_TO_REPO.txt ]]; then
    default_game=$(head -n 1 PATH_TO_REPO.txt)
    default_game=${default_game%$'\r'}
fi
read -r -p "REPO game directory${default_game:+ [$default_game]}: " game
game=${game:-$default_game}
if [[ ! -d $game/REPO_Data/Managed ]]; then
    echo "Expected a REPO game directory containing REPO_Data/Managed." >&2
    exit 1
fi
game=$(cd -- "$game" && pwd -P)
default_plugins=$game/BepInEx/plugins
read -r -p "BepInEx plugins directory [$default_plugins]: " plugins
plugins=${plugins:-$default_plugins}
if [[ ! -d $plugins ]]; then
    echo "Missing plugins directory: $plugins" >&2
    exit 1
fi
plugins=$(cd -- "$plugins" && pwd -P)
if command -v cygpath >/dev/null; then
    game=$(cygpath -m "$game")
    plugins=$(cygpath -m "$plugins")
fi

json=$(perl -MJSON::PP -MEncode -e '
    print JSON::PP->new->utf8->pretty->canonical->encode({
        gameDir => decode("UTF-8", $ARGV[0]), pluginsDir => decode("UTF-8", $ARGV[1])
    });
' "$game" "$plugins")
set -o noclobber
printf '%s\n' "$json" > "$config"
echo "Created $config. Run bash scripts/plugins.sh to manage plugins."
