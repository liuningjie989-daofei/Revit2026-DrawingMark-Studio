[Setup]
AppId={{8951D6CC-AB72-422A-BED8-49C6D56A117B}
AppName=DeliverBIM Team for Revit 2026
AppVersion=5.1.2
DefaultDirName={localappdata}\DeliverBIM.Team
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist_installer
OutputBaseFilename=DeliverBIM-Team-V5.1.2-Revit2026
Compression=lzma2
WizardStyle=modern
ArchitecturesAllowed=x64compatible

[InstallDelete]
; 清理旧版 v1~v4 残留清单，防止新旧双工具栏并存
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2026\DeliverBIM.addin"
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2026\DrawingMarkStudio.addin"
Type: filesandordirs; Name: "{userappdata}\Autodesk\Revit\Addins\2026\DrawingMarkStudio"

[Files]
Source: "..\src\DrawingMarkStudio\bin\Release\net8.0-windows\DeliverBIM.Team.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026\DeliverBIM.Team"; Flags: ignoreversion
Source: "DeliverBIM.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026"; DestName: "DeliverBIM.Team.addin"; Flags: ignoreversion

[Code]
procedure TrySilentUninstallLegacy(const AppGuid: string);
var
  sUnInstPath, sUnInstallString: string;
  iResultCode: Integer;
begin
  sUnInstPath := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\' + AppGuid + '_is1';
  sUnInstallString := '';
  if not RegQueryStringValue(HKCU, sUnInstPath, 'UninstallString', sUnInstallString) then
    RegQueryStringValue(HKLM, sUnInstPath, 'UninstallString', sUnInstallString);
  if sUnInstallString <> '' then
  begin
    sUnInstallString := RemoveQuotes(sUnInstallString);
    if FileExists(sUnInstallString) then
      Exec(sUnInstallString, '/VERYSILENT /NORESTART /SUPPRESSMSGBOXES', '', SW_HIDE, ewWaitUntilTerminated, iResultCode);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
begin
  Result := '';
  TrySilentUninstallLegacy('{8D6E4A21-3B9C-4E12-9F5A-7C8E2B4A1030}');
end;
