param(
    [Parameter(Mandatory)]
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$runtime = (Get-Command node -CommandType Application).Source
$npm = if ($env:OS -eq 'Windows_NT') { 'npm.cmd' } else { 'npm' }
$runtimeDirectory = Split-Path $runtime
$license = if ($env:OS -eq 'Windows_NT') {
    Join-Path $runtimeDirectory 'LICENSE'
} else {
    Join-Path (Split-Path $runtimeDirectory) 'LICENSE'
}

$platform = & $runtime -p 'process.platform + "-" + process.arch'
if ($LASTEXITCODE -ne 0) { throw 'Could not identify the Node runtime.' }

switch ($platform) {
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
    default { throw "Unsupported release target: $platform" }
}

$output = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$name = "repo-stats-viewer-$target"
$staging = Join-Path $output $name
if (Test-Path -LiteralPath $staging) { throw "Use an output folder without an existing $name directory." }
$appDirectory = (New-Item -ItemType Directory -Path (Join-Path $staging 'app') -Force).FullName
$privateRuntime = (New-Item -ItemType Directory -Path (Join-Path $staging 'runtime')).FullName

foreach ($file in 'journal.mjs', 'data.mjs', 'sample.json', 'package.json', 'package-lock.json') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $appDirectory
}
Copy-Item -LiteralPath $runtime, $license -Destination $privateRuntime
Copy-Item -LiteralPath (Join-Path $PSScriptRoot $launcher) -Destination $staging

Push-Location $appDirectory
try {
    & $npm ci --omit=dev --no-bin-links
    if ($LASTEXITCODE -ne 0) { throw 'Could not install the locked viewer dependencies.' }
} finally {
    Pop-Location
}

$archive = Join-Path $output ($name + $extension)
if ($platform -eq 'win32-x64') {
    tar.exe -a -cf $archive -C $output $name
} else {
    chmod +x (Join-Path $staging $launcher) (Join-Path $privateRuntime 'node')
    if ($LASTEXITCODE -ne 0) { throw 'Could not set executable permissions.' }
    tar -czf $archive -C $output $name
}
if ($LASTEXITCODE -ne 0) { throw 'Could not create the viewer archive.' }
