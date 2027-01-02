[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('\A[0-9]+\.[0-9]+\.[0-9]+\z')]
    [string]$Version,
    [string]$GameDir,
    [string]$ModsDir,
    [string]$OutputDir
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
if (!$ModsDir) { $ModsDir = Join-Path $repo 'mods' }
if (!$OutputDir) { $OutputDir = Join-Path $repo 'dist' }
$project = Join-Path $repo 'tools/client-installer'
$mods = (Resolve-Path -LiteralPath $ModsDir).Path
$catalog = Get-Content -LiteralPath "$mods/catalog.json" -Raw | ConvertFrom-Json
$clients = @($catalog | Where-Object { $_.requirement -ceq 'everyone' -and !$_.dependencyOnly })
if (!$clients.Count) { throw 'No everyone client packages in the catalog.' }

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE) { throw "dotnet $($args[0]) $($args[1]) failed." }
}

$packs = @(Get-ChildItem -LiteralPath "$mods/prebuilt" -Directory -Filter 'BepInEx-BepInExPack-*')
if ($packs.Count -ne 1 -or $packs[0].Name -cnotmatch '^BepInEx-BepInExPack-([0-9]+\.[0-9]+\.[0-9]+)$') {
    throw 'Supply exactly one versioned BepInEx-BepInExPack folder under mods/prebuilt.'
}
$loaderVersion = $Matches[1]
$OutputDir = [IO.Path]::GetFullPath($OutputDir)
$stage = Join-Path $OutputDir ".build-$([guid]::NewGuid())"
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    Invoke-Dotnet build $project -c Release
    $manager = Join-Path $repo 'tools/mod-manager/bin/Release/net8.0/ModManager.dll'
    $projects = @(Invoke-Dotnet --roll-forward Major $manager list $mods 3)
    foreach ($line in $projects) {
        $id, $path, $requirement = $line -split '\t'
        if ($requirement -cne 'everyone') { continue }
        if (!$GameDir) {
            $GameDir = (Get-Content -LiteralPath "$repo/repo-stats.local.json" -Raw | ConvertFrom-Json).gameDir
        }
        $game = (Resolve-Path -LiteralPath $GameDir).Path
        $managed = "$game/REPO_Data/Managed"
        $core = "$game/BepInEx/core"
        foreach ($file in @("$managed/Assembly-CSharp.dll", "$core/BepInEx.dll", "$core/0Harmony.dll")) {
            if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing build reference $file" }
        }
        $references = @("-p:RepoGameDir=$game", "-p:BepInExCore=$core", "-p:TracerReferences=$core", "-p:TracerUnityReferences=$managed")
        Invoke-Dotnet build "$mods/$path" -c Release --no-incremental '-warnaserror:MSB3245' @references
    }

    $builder = Join-Path $project 'bin/Release/net8.0-windows/ClientInstaller.dll'
    $archive = Join-Path $stage 'client.zip'
    Invoke-Dotnet $builder --pack $mods $Version $loaderVersion $archive
    $publish = @('-p:PublishSingleFile=true', '-p:EnableCompressionInSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:DebugType=None')
    Invoke-Dotnet publish $project -c Release -r win-x64 --self-contained @publish "-p:ClientBundle=$archive" -o "$stage/publish"
    $exe = Join-Path $stage 'publish/ClientInstaller.exe'
    $check = Start-Process -FilePath $exe -ArgumentList '--verify' -Wait -PassThru -WindowStyle Hidden
    if ($check.ExitCode -ne 0) { throw "Packaged installer verification failed ($($check.ExitCode))." }
    $destination = Join-Path $OutputDir "REPO-Client-Setup-$Version.exe"
    Move-Item -LiteralPath $exe -Destination $destination -Force
    $size = (Get-Item -LiteralPath $destination).Length
    Write-Host "$destination ($size bytes)"
} finally {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
