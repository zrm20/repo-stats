$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot '../../scripts/build-client.ps1'
$root = Join-Path ([IO.Path]::GetTempPath()) "Client fixture $([guid]::NewGuid())"
$mods = "$root/mods"
$source = "$mods/source/Shared"
$prebuilt = "$mods/prebuilt"
$pack = "$prebuilt/BepInEx-BepInExPack-5.4.2304"
$loader = "$pack/BepInExPack"
$game = "$root/Steam Library/steamapps/common/REPO"
$other = "$root/Other Library/steamapps/common/REPO"
$plugins = "$game/BepInEx/plugins"
$first = "$root/REPO-Client-Setup-1.2.0.exe"
$second = "$root/REPO-Client-Setup-1.3.0.exe"

function Run-Installer($exe, $action, $destination, $option = '', [int]$expected = 0) {
    $arguments = "$action ""$destination"" $option"
    $process = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne $expected) { throw "$action returned $($process.ExitCode), expected $expected" }
}

function Write-Catalog($entries) {
    ConvertTo-Json -InputObject $entries -Depth 5 | Set-Content "$mods/catalog.json" -Encoding Ascii
}

function Build-Client($version) {
    & $build -Version $version -ModsDir $mods -GameDir $game -OutputDir $root
}

New-Item -ItemType Directory -Path $root | Out-Null
try {
    $core = "$loader/BepInEx/core"
    $dependency = "$prebuilt/Test-Library-1.0.0"
    $client = "$prebuilt/Test-Extra-1.0.0"
    New-Item -ItemType Directory -Path $core,$dependency,$client,$source,"$mods/source/Host" | Out-Null
    foreach ($target in @($game, $other)) {
        New-Item -ItemType Directory -Path "$target/REPO_Data/Managed" | Out-Null
        Set-Content "$target/REPO.exe" 'fixture'
        Set-Content "$target/REPO_Data/Managed/Assembly-CSharp.dll" 'reference'
    }
    foreach ($file in @("$core/BepInEx.dll", "$core/0Harmony.dll", "$loader/winhttp.dll", "$loader/doorstop_config.ini")) {
        Set-Content $file 'loader'
    }
    Copy-Item "$loader/*" $game -Recurse
    Set-Content "$pack/manifest.json" '{"name":"BepInExPack","version_number":"5.4.2304","dependencies":[]}'
    Set-Content "$dependency/manifest.json" '{"name":"Library","version_number":"1.0.0","dependencies":[]}'
    Set-Content "$client/manifest.json" '{"name":"Extra","version_number":"1.0.0","dependencies":["Test-Library-1.0.0"]}'
    Set-Content "$dependency/Library.dll" 'dependency'
    Set-Content "$client/Extra.dll" 'extra'
    Set-Content "$source/Shared.csproj" '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>netstandard2.1</TargetFramework></PropertyGroup></Project>'
    Set-Content "$source/Shared.cs" 'public class Shared {}'
    Set-Content "$mods/source/Host/Host.csproj" 'must never build'
    $hostEntry = @{ id='Host'; kind='source'; path='source/Host/Host.csproj'; requirement='host-only'; dependencies=@() }
    $shared = @{ id='Shared'; kind='source'; path='source/Shared/Shared.csproj'; requirement='everyone'; dependencies=@('BepInEx-BepInExPack') }
    $extra = @{ id='Extra'; kind='prebuilt'; path='prebuilt/Test-Extra-1.0.0'; requirement='everyone'; dependencies=@('Test-Library-1.0.0') }
    $library = @{ id='Library'; kind='prebuilt'; path='prebuilt/Test-Library-1.0.0'; requirement='everyone'; dependencies=@(); dependencyOnly=$true }

    Write-Catalog @($hostEntry,$shared,$extra)
    $failed = $false
    try { Build-Client '1.2.0' } catch {
        if ($_.Exception.Message -notlike '*--pack*') { throw }
        $failed = $true
    }
    if (!$failed -or (Test-Path $first)) { throw 'Missing dependency published an installer' }
    Write-Catalog @($hostEntry,$shared,$extra,$library)
    Build-Client '1.2.0'
    Run-Installer $first install $root '' 1
    Run-Installer $first plan $other
    Run-Installer $first install $other '' 1
    if (Test-Path "$other/BepInEx") { throw 'Preview or declined setup changed the target' }
    Set-Content "$other/winhttp.dll" 'existing'
    Run-Installer $first install $other --setup 1
    if ((Get-Content "$other/winhttp.dll") -ne 'existing' -or (Test-Path "$other/BepInEx/core")) {
        throw 'Setup conflict changed the target'
    }
    Remove-Item "$other/winhttp.dll"
    Run-Installer $first install $other --setup
    Run-Installer $first install $game
    foreach ($file in @('Shared.dll', 'Extra/Extra.dll', 'Library/Library.dll')) {
        if ((Get-FileHash "$plugins/$file").Hash -ne (Get-FileHash "$other/BepInEx/plugins/$file").Hash) {
            throw "Different installs for $file"
        }
    }
    if ((Get-ChildItem $plugins -Filter '*.dll' -Recurse).Count -ne 3) { throw 'Unexpected DLLs' }
    $old = (Get-FileHash "$plugins/Shared.dll").Hash
    Set-Content "$plugins/Unrelated.dll" 'unrelated'
    Set-Content "$game/BepInEx/settings.cfg" 'settings'
    Set-Content "$source/Shared.cs" 'public class Shared { public int NewField; }'
    Write-Catalog @($hostEntry,$shared)
    Build-Client '1.3.0'
    Run-Installer $second install $game
    if ((Get-FileHash "$plugins/Shared.dll").Hash -eq $old -or (Test-Path "$plugins/Extra/Extra.dll") -or
        (Test-Path "$plugins/Library/Library.dll")) { throw 'Update failed' }
    Run-Installer $second remove $game
    Run-Installer $second remove $game
    if ((Test-Path "$plugins/Shared.dll") -or (Get-Content "$plugins/Unrelated.dll") -ne 'unrelated' -or
        (Get-Content "$game/BepInEx/settings.cfg") -ne 'settings' -or (Get-Content "$game/winhttp.dll") -ne 'loader') {
        throw 'Removal changed unrelated files'
    }
    Write-Host 'Client installer fixtures passed.'
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}
