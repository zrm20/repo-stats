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

manager() {
    dotnet tools/mod-manager/bin/Release/net8.0/ModManager.dll "$@"
}
dotnet build tools/mod-manager -c Release --nologo
catalog=$(manager list mods "$action")
names=()
projects=()
shared=()
while IFS=$'\t' read -r name project requirement; do
    if [[ $requirement == everyone && $action != 3 ]]; then
        shared+=("$project")
        continue
    fi
    names+=("$name")
    projects+=("$project")
    echo "${#names[@]}) $name"
done <<< "$catalog"
if [[ $action != 3 ]]; then
    echo "e) Everyone set"
fi
read -r -p "Mods (e.g. 1 2 3, Enter to cancel): " -a choices
if (( ${#choices[@]} == 0 )); then exit 0; fi

scope=host
ids=()
builds=()
if [[ $action != 3 && ${choices[*]} == e ]]; then
    scope=everyone
    builds=("${shared[@]}")
else
    selected=()
    for choice in "${choices[@]}"; do
        if [[ ! $choice =~ ^[1-9][0-9]{0,8}$ || $choice -gt ${#names[@]} ]]; then
            echo "Invalid mod selection." >&2
            exit 1
        fi
        selected[choice-1]=1
    done
    for index in "${!selected[@]}"; do
        ids+=("${names[index]}")
        builds+=("${projects[index]}")
    done
fi

if [[ $action == 2 ]]; then
    manager remove "$scope" "$plugins" mods "${ids[@]}"
    echo "Removal complete."
    exit 0
fi

for project in "${builds[@]}"; do
    if [[ $project == - ]]; then continue; fi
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
    dotnet build "mods/$project" -c Release --no-incremental \
        "-p:RepoGameDir=$game" "-p:BepInExCore=$core" \
        "-p:TracerReferences=$core" "-p:TracerUnityReferences=$game/REPO_Data/Managed"
    dll=mods/${project%/*}/bin/Release/netstandard2.1/${project##*/}
    if [[ ! -f ${dll%.csproj}.dll ]]; then
        echo "Missing build output: ${dll%.csproj}.dll" >&2
        exit 1
    fi
done
if [[ $action == 3 ]]; then exit 0; fi
manager install "$scope" "$plugins" mods "${ids[@]}"
echo "Install/update complete."
