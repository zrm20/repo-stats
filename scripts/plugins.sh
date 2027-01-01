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

catalog=$(perl -MJSON::PP -0777 -ne '
    my $mods = decode_json($_);
    die "Expected an array in mods/catalog.json\n" unless ref($mods) eq "ARRAY";
    my %seen;
    for my $mod (@$mods) {
        die "Invalid catalog entry\n" unless ref($mod) eq "HASH";
        my ($id, $kind, $path, $requirement) = @$mod{qw(id kind path requirement)};
        die "Invalid or duplicate mod ID\n"
            unless defined($id) && $id =~ /\A[A-Za-z0-9][A-Za-z0-9_.-]*\z/ && !$seen{lc $id}++;
        die "Invalid catalog entry for $id\n"
            unless $kind =~ /\A(?:source|prebuilt)\z/
                && $requirement =~ /\A(?:host-only|everyone)\z/
                && ref($mod->{dependencies}) eq "ARRAY";
        next if $kind eq "prebuilt";
        die "Invalid source project path for $id\n"
            unless $path =~ m{\Asource/(?:[A-Za-z0-9_ -][A-Za-z0-9_. -]*/)+\Q$id\E\.csproj\z}
                && -f "mods/$path";
        print "$id\tmods/$path\n";
    }
' mods/catalog.json)
if [[ -z $catalog ]]; then
    echo "No source mods in the catalog." >&2
    exit 1
fi
names=()
projects=()
while IFS=$'\t' read -r name project; do
    names+=("$name")
    projects+=("$project")
    echo "${#names[@]}) $name"
done <<< "$catalog"
read -r -p "Mods (e.g. 1 2 3, Enter to cancel): " -a choices
selected=()
for choice in "${choices[@]}"; do
    if [[ ! $choice =~ ^[1-9][0-9]{0,8}$ || $choice -gt ${#names[@]} ]]; then
        echo "Invalid mod selection." >&2
        exit 1
    fi
    selected[choice-1]=1
done
if (( ${#selected[@]} == 0 )); then exit 0; fi

if [[ $action == 2 ]]; then
    for index in "${!selected[@]}"; do
        name=${names[index]}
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
for index in "${!selected[@]}"; do
    project=${projects[index]}
    dotnet build "$project" -c Release --no-incremental \
        "-p:RepoGameDir=$game" "-p:BepInExCore=$core" \
        "-p:TracerReferences=$core" "-p:TracerUnityReferences=$game/REPO_Data/Managed"
    dll=${project%/*}/bin/Release/netstandard2.1/${names[index]}.dll
    if [[ ! -f $dll ]]; then
        echo "Missing build output: $dll" >&2
        exit 1
    fi
    outputs+=("$dll")
done
if [[ $action == 3 ]]; then exit 0; fi

# Stage complete files on the destination filesystem before replacing DLLs.
stage=$(mktemp -d "$plugins/.repo-stats.XXXXXX")
trap 'for dll in "${outputs[@]}"; do rm -f -- "$stage/${dll##*/}"; done; rmdir -- "$stage"' EXIT
for dll in "${outputs[@]}"; do
    target=$plugins/${dll##*/}
    if [[ -L $target || -d $target ]]; then
        echo "Expected a regular plugin file at $target" >&2
        exit 1
    fi
    cp -- "$dll" "$stage/"
done
for dll in "${outputs[@]}"; do
    target=$plugins/${dll##*/}
    mv -fT -- "$stage/${dll##*/}" "$target"
    echo "Installed $target"
done
