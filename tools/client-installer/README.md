# REPO client installer

The Windows x64 EXE installs the same everyone set for Steam hosts and guests. Close REPO before changing files. The installer uses the game's own BepInEx directory and the [shared manager](../mod-manager/README.md).

## Build and share

Use Windows PowerShell and the .NET 8 SDK or newer. Restore requires the Windows x64 .NET 8 runtime packs. For source clients, use the game directory from the root's ignored repo-stats.local.json or pass -GameDir with a Steam game path. The local build needs REPO_Data/Managed and BepInEx/core.

1. Add at least one approved everyone entry to mods/catalog.json. The current host-only catalog deliberately fails the build. Supply every transitive prebuilt dependency as an everyone entry with its exact package directory and manifest. Use dependencyOnly for dependencies that should install only when needed.
2. Extract one trusted Windows BepInExPack under mods/prebuilt/BepInEx-BepInExPack-5.4.2304 or the version required by your clients. Keep manifest.json at the package root and BepInExPack/ directly below it. The installer includes winhttp.dll, doorstop_config.ini and BepInEx/core DLLs. Source loader declarations use this exact version. Keep the local pack out of version control.
3. Run the build from the repository root.

~~~powershell
.\scripts\build-client.ps1 -Version 1.2.0
~~~

The builder compiles everyone source projects, verifies package manifests and hashes, then tests the embedded bundle on a temporary target. It runs the published EXE's verification before moving the file to dist/REPO-Client-Setup-1.2.0.exe. Use a new version for each bundle.

Check the reported byte count against the sharing service's attachment limit. The synthetic builds were about 72 MB. Share the EXE manually with the group, along with its SHA-256 for comparison.

~~~powershell
Get-FileHash .\dist\REPO-Client-Setup-1.2.0.exe
~~~

## Guests

Run the EXE on Windows. Select the Steam REPO folder or browse to the folder containing REPO.exe. The version and file counts appear before confirmation. Details reveals package names and paths.

For a first installation, select **Set up BepInEx** and then **Install / update**. Confirm the folder and changes. Cancel leaves the game untouched. Run the new EXE to update, or choose **Remove** to remove managed client mods. The loader, settings and unrelated plugins stay in place. Existing loaders must match the pack version or, for a manual installation without a manifest, the two core DLL hashes.

## Hosts

Use the same EXE with an explicit Steam game folder. PowerShell's Start-Process waits for this Windows application and returns its exit code. Use plan to preview file paths and hashes, install to sync, or remove to uninstall the group. Add --setup to install only when authorizing a first-time loader setup.

~~~powershell
$exe = '.\REPO-Client-Setup-1.2.0.exe'
$game = 'D:\Steam Library\steamapps\common\REPO'
$process = Start-Process $exe -ArgumentList "install ""$game"" --setup" -NoNewWindow -Wait -PassThru
$process.ExitCode
~~~

Zero means success. For a conflict, read the diagnostic or open Details in the guest app. Keep the plugins/.repo-stats ledger for future updates.

## Verification

Run .\tools\client-installer\Test-ClientInstaller.ps1 to build two synthetic versions and exercise isolated Steam-like targets. The guest form check simulates cancellation and confirmation. The fixture test compares hashes across targets, checks missing dependencies and loader conflicts, then updates and removes the client set. It deletes the temporary builds.

For a clean Windows check, copy only the EXE to a Windows x64 machine without an SDK or checkout. Run it against an isolated Steam REPO copy, confirm the preview, install, and compare DLL hashes with a host using the same EXE. Repeat with the next version and remove the shared set. Record the results on #15. Real multiplayer verification is tracked in #16.
