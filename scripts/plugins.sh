#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."
config=repo-stats.local.json
if [[ ! -f $config ]]; then
    echo "Run bash scripts/init.sh first." >&2
    exit 1
fi

paths=$(perl -MJSON::PP -0777 -ne '
    my $config = decode_json($_);
    for my $key (qw(gameDir pluginsDir)) {
        my $path = $config->{$key};
        die "Invalid $key in repo-stats.local.json\n"
            if !defined($path) || ref($path) || $path =~ /[\r\n\0]/ || !length($path);
        utf8::encode($path);
        print "$path\n";
    }
' "$config")
game=${paths%%$'\n'*}
plugins=${paths#*$'\n'}
if [[ ! -d $plugins ]]; then
    echo "Missing plugins directory: $plugins" >&2
    exit 1
fi

echo "Plugins directory: $plugins"
echo "1) Install/update"
echo "2) Uninstall"
echo "3) Build only"
read -r -p "Action (1-3, Enter to cancel): " action
case $action in
    '') exit 0 ;;
    1|2|3) ;;
    *) echo "Invalid action." >&2; exit 1 ;;
esac

echo "1) RepoStats.Tracer"
echo "2) BellaBlaster"
echo "3) DuckMultiplier"
echo "4) LovePotion"
read -r -p "Mods (e.g. 1 2 3 4, Enter to cancel): " -a choices
selected=()
for choice in "${choices[@]}"; do
    case $choice in
        1) selected[1]=RepoStats.Tracer ;;
        2) selected[2]=BellaBlaster ;;
        3) selected[3]=DuckMultiplier ;;
        4) selected[4]=LovePotion ;;
        *) echo "Invalid mod selection." >&2; exit 1 ;;
    esac
done
if (( ${#selected[@]} == 0 )); then exit 0; fi

if [[ $action == 2 ]]; then
    for name in "${selected[@]}"; do
        target=$plugins/$name.dll
        if [[ -f $target || -L $target ]]; then
            rm -- "$target"
            echo "Removed $target"
        else
            echo "$name is already absent."
        fi
    done
    exit 0
fi

if [[ ! -d $game/REPO_Data/Managed ]]; then
    echo "Missing game assemblies in $game/REPO_Data/Managed" >&2
    exit 1
fi
core=$game/BepInEx/core
if [[ -d $plugins/../core ]]; then
    core=$plugins/../core
fi
if command -v cygpath >/dev/null; then
    game=$(cygpath -m "$game")
    core=$(cygpath -m "$core")
fi

# Finish all builds before replacing any installed DLL.
outputs=()
for name in "${selected[@]}"; do
    case $name in
        RepoStats.Tracer)
            project=src/recorder
            options=("-p:TracerReferences=$core" "-p:TracerUnityReferences=$game/REPO_Data/Managed")
            ;;
        BellaBlaster|DuckMultiplier|LovePotion)
            project=other-mods/$name
            options=("-p:RepoGameDir=$game" "-p:BepInExCore=$core")
            ;;
    esac
    dotnet build "$project/$name.csproj" -c Release --no-incremental "${options[@]}"
    dll=$project/bin/Release/netstandard2.1/$name.dll
    if [[ ! -f $dll ]]; then
        echo "Missing build output: $dll" >&2
        exit 1
    fi
    outputs+=("$dll")
done
if [[ $action == 3 ]]; then exit 0; fi

# Stage complete files on the destination filesystem before replacing DLLs.
stage=$(mktemp -d "$plugins/.repo-stats.XXXXXX")
trap 'rm -f -- "$stage/RepoStats.Tracer.dll" "$stage/BellaBlaster.dll" "$stage/DuckMultiplier.dll" "$stage/LovePotion.dll"; rmdir -- "$stage"' EXIT
for dll in "${outputs[@]}"; do
    target=$plugins/${dll##*/}
    if [[ -L $target || -d $target ]]; then
        echo "Expected a regular plugin file at $target" >&2
        exit 1
    fi
    cp -- "$dll" "$stage/"
done
for name in "${selected[@]}"; do
    target=$plugins/$name.dll
    mv -fT -- "$stage/$name.dll" "$target"
    echo "Installed $target"
done
