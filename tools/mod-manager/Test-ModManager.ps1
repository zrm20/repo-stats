$ErrorActionPreference = 'Stop'
$manager = Join-Path $PSScriptRoot 'bin/Release/net8.0/ModManager.dll'
dotnet build $PSScriptRoot -c Release
if ($LASTEXITCODE) { throw 'Build failed' }

$root = Join-Path ([IO.Path]::GetTempPath()) "Mod manager $([guid]::NewGuid())"
$plugins = "$root/plugins"
$bundle = "$root/bundle"
$target = "$plugins/Shared.dll"
$ledger = "$plugins/.repo-stats/installed.json"

function Invoke-Manager($operation, $expectedError, $scope = 'client', [string[]]$ids = @()) {
    $ErrorActionPreference = 'Continue'
    $output = dotnet $manager $operation $scope $plugins $bundle @ids 2>&1
    if ($expectedError) {
        if (!$LASTEXITCODE -or "$output" -notlike "*$expectedError*") { throw "Expected $expectedError. $output" }
    } elseif ($LASTEXITCODE) { throw "$output" }
}

function Write-Catalog($hash) {
    $entry = @{
        id = 'Shared'
        kind = 'dll'
        path = 'payload/Shared.dll'
        requirement = 'everyone'
        dependencies = @()
        hashes = @{ 'Shared.dll' = $hash }
    }
    ConvertTo-Json -InputObject @($entry) -Depth 4 | Set-Content "$bundle/catalog.json" -Encoding Ascii
}

New-Item -ItemType Directory $root | Out-Null
try {
    New-Item -ItemType Directory $plugins,"$bundle/payload" | Out-Null
    $source = "$bundle/payload/Shared.dll"
    Copy-Item $manager $source
    $old = (Get-FileHash $source).Hash
    Write-Catalog $old
    Invoke-Manager plan
    if (Test-Path "$plugins/.repo-stats") { throw 'Preview changed the target' }
    Invoke-Manager install
    $ledgerHash = (Get-FileHash $ledger).Hash

    # Simulate termination after replacing the plugin but before committing the ledger.
    $pending = "$plugins/.repo-stats/pending"
    New-Item -ItemType Directory $pending | Out-Null
    Add-Content $source 'v2'
    $new = (Get-FileHash $source).Hash
    $change = @{ Path = 'Shared.dll'; Before = $old; After = $new }
    ConvertTo-Json -InputObject @($change) | Set-Content "$pending/changes.json" -Encoding Ascii
    Move-Item $target "$pending/old-0"
    Copy-Item $source $target
    Invoke-Manager install 'Bundle hash mismatch'
    if ((Get-FileHash $target).Hash -ne $old -or (Get-FileHash $ledger).Hash -ne $ledgerHash) {
        throw 'Recovery failed'
    }

    Write-Catalog $new
    Invoke-Manager install
    if ((Get-FileHash $target).Hash -ne $new) { throw 'Retry failed' }
    Add-Content $target 'local edit'
    Invoke-Manager remove 'Modified managed file'
    Copy-Item $source $target
    Invoke-Manager remove
    Invoke-Manager remove
    if (Test-Path $target) { throw 'Removal failed' }
    Invoke-Manager remove $null host Shared
    Copy-Item $source $target
    Invoke-Manager install 'Unmanaged DLL'
    Invoke-Manager remove 'Unmanaged DLL' host Shared
    if ((Get-FileHash $target).Hash -ne $new) {
        throw 'Unmanaged host removal must report the conflict and preserve the DLL'
    }
    'Mod manager checks passed.'
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}
