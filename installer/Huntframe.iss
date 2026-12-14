#define AppName "Huntframe"
#define AppExe "GameLauncher.exe"
#define AppIcon "Assets\AppIcon.ico"
#define AppUserModelID "Huntframe.Launcher"
#define DataDir "{localappdata}\GameLauncher"
; Family name of the existing Huntframe MSIX package.
#define LegacyDir "{localappdata}\Packages\29816d46-0bc0-4cd4-8d04-298ef0a60904_pevpm5nqk9n6p\LocalCache\Local"

[Setup]
AppId={{C5F0A27E-BE38-458E-87E4-D6B8A5514A3E}
AppName={#AppName}
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Huntframe Installer
AppPublisher=johnj
AppPublisherURL=https://github.com/johnjohn142004-ops/GameLauncher
DefaultDirName={localappdata}\Programs\Huntframe
DisableDirPage=auto
DefaultGroupName=Huntframe
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
SetupIconFile=..\GameLauncher\{#AppIcon}
UninstallDisplayIcon={app}\{#AppExe}
OutputDir={#OutputDirPath}
OutputBaseFilename=Huntframe-Setup-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
; Retain existing unpackaged data and import each legacy file only once.
Source: "{#LegacyDir}\GameLauncher\Library\*.json"; DestDir: "{#DataDir}\Library"; Flags: external skipifsourcedoesntexist onlyifdoesntexist uninsneveruninstall; Check: ShouldImportMsixData
Source: "{#LegacyDir}\GameLauncher\last-played-game.txt"; DestDir: "{#DataDir}"; Flags: external skipifsourcedoesntexist onlyifdoesntexist uninsneveruninstall; Check: ShouldImportMsixData
Source: "{#LegacyDir}\GameLauncher\return-after-playing.txt"; DestDir: "{#DataDir}"; Flags: external skipifsourcedoesntexist onlyifdoesntexist uninsneveruninstall; Check: ShouldImportMsixData
Source: "{#LegacyDir}\VFS\GameLauncher\Library\*.json"; DestDir: "{#DataDir}\Library"; Flags: external skipifsourcedoesntexist onlyifdoesntexist uninsneveruninstall; Check: ShouldImportMsixData
Source: "{#LegacyDir}\VFS\GameLauncher\last-played-game.txt"; DestDir: "{#DataDir}"; Flags: external skipifsourcedoesntexist onlyifdoesntexist uninsneveruninstall; Check: ShouldImportMsixData
Source: "{#LegacyDir}\VFS\GameLauncher\return-after-playing.txt"; DestDir: "{#DataDir}"; Flags: external skipifsourcedoesntexist onlyifdoesntexist uninsneveruninstall; Check: ShouldImportMsixData

[Icons]
Name: "{group}\Huntframe"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; IconFilename: "{app}\{#AppExe}"; AppUserModelID: "{#AppUserModelID}"
Name: "{autodesktop}\Huntframe"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; IconFilename: "{app}\{#AppExe}"; AppUserModelID: "{#AppUserModelID}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,Huntframe}"; Flags: nowait postinstall skipifsilent

[Code]
function ShouldImportMsixData: Boolean;
begin
  Result := not FileExists(ExpandConstant('{#DataDir}\.msix-imported')) and
    (DirExists(ExpandConstant('{#LegacyDir}\GameLauncher')) or
     DirExists(ExpandConstant('{#LegacyDir}\VFS\GameLauncher')));
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and ShouldImportMsixData then
  begin
    if not SaveStringToFile(ExpandConstant('{#DataDir}\.msix-imported'), '1', False) then
      Log('Could not save the Huntframe MSIX import marker.');
  end;
end;
