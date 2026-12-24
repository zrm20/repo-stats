[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('RepoStats.Tracer', 'BellaBlaster', 'All')]
    [string[]] $Plugin = @('All'),
    [switch] $Install,
    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',
    [string] $GameDir,
    [string] $PluginsDir
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$projects = [ordered]@{
    'RepoStats.Tracer' = 'src/recorder'
    'BellaBlaster' = 'other-mods/BellaBlaster'
}
if ($Install -and !$PSBoundParameters.ContainsKey('Plugin')) {
    throw 'Select -Plugin RepoStats.Tracer, BellaBlaster or All to install.'
}
$selected = $projects.Keys | Where-Object { $Plugin -contains 'All' -or $Plugin -contains $_ }
$pathFile = Join-Path $root 'PATH_TO_REPO.txt'
if (!$GameDir -and (Test-Path -LiteralPath $pathFile)) {
    $GameDir = ([string](Get-Content -LiteralPath $pathFile -Raw)).Trim()
}
if ($GameDir -and ($selected -contains 'BellaBlaster' -or ($Install -and !$PluginsDir))) {
    $GameDir = (Resolve-Path -LiteralPath $GameDir).ProviderPath
}
if ($Install) {
    if (!$PluginsDir) {
        if (!$GameDir) { throw 'Provide -GameDir, PATH_TO_REPO.txt or -PluginsDir.' }
        $PluginsDir = Join-Path $GameDir 'BepInEx/plugins'
    }
    if (!(Test-Path -LiteralPath $PluginsDir -PathType Container)) {
        throw "Missing plugins directory: $PluginsDir"
    }
}

# Finish every build before replacing any installed DLL.
$outputs = @()
foreach ($name in $selected) {
    $directory = Join-Path $root $projects[$name]
    $project = Join-Path $directory "$name.csproj"
    $dll = Join-Path $directory "bin/$Configuration/netstandard2.1/$name.dll"
    $options = @()
    if ($name -eq 'BellaBlaster' -and $GameDir) {
        $options += "-p:RepoGameDir=$GameDir"
    }
    if ($PSCmdlet.ShouldProcess($project, "Rebuild $Configuration")) {
        dotnet build $project -c $Configuration --no-incremental @options
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $dll -PathType Leaf)) {
            throw "Build failed for $name. No plugins installed."
        }
    } elseif (!$WhatIfPreference) {
        return
    }
    $outputs += $dll
}
if ($Install) {
    foreach ($dll in $outputs) {
        $target = Join-Path $PluginsDir (Split-Path -Leaf $dll)
        if ($PSCmdlet.ShouldProcess($target, "Install $dll")) {
            Copy-Item -LiteralPath $dll -Destination $target -Force
            Write-Host "Installed $target"
        }
    }
}
