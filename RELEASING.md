# Publish Huntframe updates

## Windows EXE installer

On Windows, install a .NET SDK that can build the project and Inno Setup 6.3 or later. Run the build script from the repository root.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\Build-Installer.ps1
```

The script reads the version from `GameLauncher/Package.appxmanifest` by default and writes `GameLauncher/bin/Installer/Huntframe-Setup-x64.exe`. Use `-Version 1.0.3.0` for an EXE-only version or `-InnoCompiler` to point to a different copy of `ISCC.exe`. The installer includes the x64 .NET, Windows App SDK, and LibVLC files and installs per user.

Upload `Huntframe-Setup-x64.exe` to the public stable GitHub release with a matching tag, such as `v1.0.3` for `1.0.3.0`. Attach both installers to the same release if you ship both editions. The EXE edition's **Check for updates** opens the installer download when a newer version is available. Run the new installer to update in place. This edition installs without an MSIX publisher certificate. Windows may still show a reputation warning for an unsigned installer.

Settings and the game library live under `%LOCALAPPDATA%\GameLauncher`. The installer preserves that directory during upgrades and uninstall, and imports missing files from the existing Huntframe MSIX data folder if Windows redirected them there. When switching from MSIX, run the EXE installer before uninstalling the MSIX so it can still access any redirected files.

## MSIX installer

Install a signed MSIX build that contains the updater once. On Windows 10 version 2004 or later, open Huntframe’s gear menu and choose **Check for updates**. Choose **Download and install** when an update appears. Once it is ready, close and reopen Huntframe. Windows verifies the package signature and applies the update under the existing package identity. [Microsoft MSIX signing guidance](https://learn.microsoft.com/en-us/windows/msix/package/signing-package-overview)

## Build and publish a release

1. Increase `Identity Version` in [Package.appxmanifest](GameLauncher/Package.appxmanifest), for example from `1.0.0.0` to `1.0.1.0`. Keep the package name and publisher from the installed version.
2. In Visual Studio, use **Package and Publish → Create App Packages** and choose sideloading. Sign with a certificate that matches the manifest publisher and is trusted on the target PCs. Generate a bundle for the architectures you ship, set bundle generation to **Always**, and use the exact manifest version. If the build needs a newer Windows App Runtime, make it available to users before they update or package the runtime with the app. [WinUI packaging guidance](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/single-project-msix) · [Windows App SDK self-contained deployment](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps)
3. Publish a stable GitHub release and mark it as latest. Use a tag matching the package version, such as `v1.0.1` for `1.0.1.0` or `v1.0.1.2` when the fourth component is nonzero. Upload the signed bundle itself as `Huntframe.msixbundle`. The default feed is [GameLauncher Releases](https://github.com/johnjohn142004-ops/GameLauncher/releases). It must be visible without signing in. If the source repository is private, point `Repository` in [LauncherUpdates.cs](GameLauncher/LauncherUpdates.cs) to a public releases-only repository before building the updater. [GitHub Releases API](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)
4. Before distributing broadly, test from the previous signed build on a Windows test machine. Install through the gear menu, reopen Huntframe, and check that the new version is shown and the game library is still there.
