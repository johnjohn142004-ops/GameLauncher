[CmdletBinding()]
param(
    [string]$Version,
    [string]$InnoCompiler,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$projectDirectory = Join-Path $repo 'GameLauncher'
$project = Join-Path $projectDirectory 'GameLauncher.csproj'
$buildRoot = Join-Path $projectDirectory 'bin\InstallerBuild'

if (-not $Version) {
    [xml]$manifest = Get-Content -LiteralPath (Join-Path $projectDirectory 'Package.appxmanifest') -Raw
    $Version = $manifest.Package.Identity.Version
}
$parsedVersion = [version]$Version
$versionParts = @($parsedVersion.Major, $parsedVersion.Minor, $parsedVersion.Build, $parsedVersion.Revision)
if ($parsedVersion.Major -lt 1 -or $parsedVersion.Revision -lt 0 -or
    $Version -ne $parsedVersion.ToString(4) -or
    $versionParts.Where({ $_ -gt [uint16]::MaxValue }).Count) {
    throw 'Use a four-part version such as 1.0.2.0 with each part in the Windows version range.'
}

if (-not $InnoCompiler) {
    $InnoCompiler = (Get-Command ISCC.exe -CommandType Application -ErrorAction SilentlyContinue).Source
}
if (-not $InnoCompiler) {
    $compilerPaths = @(
        (Join-Path $projectDirectory 'bin\InnoSetup\Compiler\ISCC.exe')
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe')
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7\ISCC.exe')
        (Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe')
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe')
    )
    $InnoCompiler = $compilerPaths | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}
if (-not $InnoCompiler) {
    throw 'Install Inno Setup 6.3 or later, or pass -InnoCompiler with the path to ISCC.exe.'
}
$InnoCompiler = (Resolve-Path -LiteralPath $InnoCompiler).Path

if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $projectDirectory 'bin\Installer'
}
$OutputDirectory = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$stage = (New-Item -ItemType Directory -Path (Join-Path $buildRoot ([guid]::NewGuid().ToString('N'))) -Force).FullName
$publish = Join-Path $stage 'publish'

try {
    & dotnet publish $project --configuration Release --runtime win-x64 --output $publish `
        --artifacts-path (Join-Path $stage 'dotnet') `
        -p:Platform=x64 -p:HuntframeInstaller=true "-p:Version=$Version"
    if ($LASTEXITCODE -ne 0) {
        throw "Huntframe publish failed with exit code $LASTEXITCODE."
    }

    $requiredFiles = @(
        'GameLauncher.exe', 'GameLauncher.pri', 'coreclr.dll', 'Microsoft.WinUI.dll',
        'Microsoft.WindowsAppRuntime.dll', 'Assets\AppIcon.ico', 'Assets\NightRelayHero.png',
        'Assets\NightRelayCard.png', 'Assets\EmberCoastCard.png', 'Assets\LastOrbitCard.png',
        'LibVLCSharp.dll', 'SharpDX.dll', 'SharpDX.Direct3D11.dll', 'SharpDX.DXGI.dll',
        'libvlc\win-x64\libvlc.dll', 'libvlc\win-x64\libvlccore.dll',
        'libvlc\win-x64\plugins\video_output\libdirect3d11_plugin.dll'
    )
    foreach ($relativePath in $requiredFiles) {
        $file = Get-Item -LiteralPath (Join-Path $publish $relativePath) -ErrorAction SilentlyContinue
        if (-not $file -or $file.Length -eq 0) {
            throw "The self-contained publish has a missing or empty file at $relativePath."
        }
    }

    $script = Join-Path $PSScriptRoot 'Huntframe.iss'
    & $InnoCompiler '/Qp' "/DAppVersion=$Version" "/DPublishDir=$publish" "/DOutputDirPath=$stage" $script
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup failed with exit code $LASTEXITCODE."
    }

    $installer = 'Huntframe-Setup-x64.exe'
    $destination = Join-Path $OutputDirectory $installer
    Move-Item -LiteralPath (Join-Path $stage $installer) -Destination $destination -Force
    Get-Item -LiteralPath $destination
}
finally {
    $resolvedBuildRoot = (Resolve-Path -LiteralPath $buildRoot).Path.TrimEnd('\') + '\'
    $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
    if ($resolvedStage.StartsWith($resolvedBuildRoot, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}
