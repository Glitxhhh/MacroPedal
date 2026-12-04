; Inno Setup script for MacroPedal.
; Build:  ISCC /DAppVersion=0.1.2 installer\MacroPedal.iss   (expects the published exe at dist\MacroPedal.exe)
; Output: dist\MacroPedal-v<version>-setup.exe

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{6F0B7C1E-3D52-4A8B-9E47-2C5A1D8F7B30}
AppName=MacroPedal
AppVersion={#AppVersion}
AppPublisher=Glitxh
AppPublisherURL=https://github.com/Glitxhhh/MacroPedal
AppSupportURL=https://github.com/Glitxhhh/MacroPedal/issues
DefaultDirName={autopf}\Glitxh\MacroPedal
DefaultGroupName=MacroPedal
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\MacroPedal.exe
SetupIconFile=..\app.ico
OutputDir=..\dist
OutputBaseFilename=MacroPedal-v{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "..\dist\MacroPedal.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\MacroPedal"; Filename: "{app}\MacroPedal.exe"
Name: "{autodesktop}\MacroPedal"; Filename: "{app}\MacroPedal.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MacroPedal.exe"; Description: "{cm:LaunchProgram,MacroPedal}"; Flags: nowait postinstall skipifsilent
; Self-update: the app starts this installer with /SILENT /LAUNCH, so relaunch it (as the normal user) when finished.
Filename: "{app}\MacroPedal.exe"; Flags: nowait runasoriginaluser; Check: LaunchAfterSilent

[Code]
function CmdLineParamExists(const Name: String): Boolean;
var I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then Result := True;
end;

function LaunchAfterSilent: Boolean;
begin
  Result := WizardSilent and CmdLineParamExists('/LAUNCH');
end;
