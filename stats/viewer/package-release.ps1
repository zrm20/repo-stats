param(
    [Parameter(Mandatory)]
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$runtime = (Get-Command node -CommandType Application | Select-Object -First 1).Source
$npm = if ($env:OS -eq 'Windows_NT') { 'npm.cmd' } else { 'npm' }
$runtimeDirectory = Split-Path $runtime
$license = if ($env:OS -eq 'Windows_NT') {
    Join-Path $runtimeDirectory 'LICENSE'
} else {
    Join-Path (Split-Path $runtimeDirectory) 'LICENSE'
}

$platform = & $runtime -p 'process.platform'
if ($LASTEXITCODE -ne 0) { throw 'Could not identify the Node runtime.' }
$architecture = & $runtime -p 'process.arch'
if ($LASTEXITCODE -ne 0) { throw 'Could not identify the Node architecture.' }

switch ("$platform-$architecture") {
    'win32-x64' {
        $target = 'windows-x64'
        $extension = '.zip'
        $launcher = 'repo-stats-viewer.cmd'
    }
    'linux-x64' {
        $target = 'linux-x64'
        $extension = '.tar.gz'
        $launcher = 'repo-stats-viewer'
    }
    default { throw "Unsupported release target: $platform-$architecture" }
}

$output = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$name = "repo-stats-viewer-$target"
$staging = Join-Path $output $name
if (Test-Path -LiteralPath $staging) { throw "Use an output folder without an existing $name directory." }
$appDirectory = (New-Item -ItemType Directory -Path (Join-Path $staging 'app') -Force).FullName
$privateRuntime = (New-Item -ItemType Directory -Path (Join-Path $staging 'runtime')).FullName

Push-Location $PSScriptRoot
try {
    & $npm ci
    if ($LASTEXITCODE -ne 0) { throw 'Could not install the locked viewer dependencies.' }
    & $npm run build
    if ($LASTEXITCODE -ne 0) { throw 'Could not build the web viewer.' }
} finally {
    Pop-Location
}

foreach ($file in 'server.mjs', 'data.mjs', 'dist') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $appDirectory -Recurse
}
Copy-Item -LiteralPath $runtime, $license -Destination $privateRuntime
Copy-Item -LiteralPath (Join-Path $PSScriptRoot $launcher) -Destination $staging

$archive = Join-Path $output ($name + $extension)
if ($platform -eq 'win32') {
    tar.exe -a -cf $archive -C $output $name
} else {
    chmod +x (Join-Path $staging $launcher) (Join-Path $privateRuntime 'node')
    if ($LASTEXITCODE -ne 0) { throw 'Could not set executable permissions.' }
    tar -czf $archive -C $output $name
}
if ($LASTEXITCODE -ne 0) { throw 'Could not create the viewer archive.' }
