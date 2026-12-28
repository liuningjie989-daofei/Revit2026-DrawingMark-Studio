; DeliverBIM v4.3.0 Graphical Installer (Inno Setup 6)
#define MyAppName "DeliverBIM"
#define MyAppVersion "4.3.0"
#define MyAppPublisher "DeliverBIM Studio"
#define MyAppURL "https://github.com/liuningjie989-daofei/Revit2026-DrawingMark-Studio"

[Setup]
AppId={{8D6E4A21-3B9C-4E12-9F5A-7C8E2B4A1030}
AppName={#MyAppName} for Revit 2026
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
DefaultDirName={localappdata}\DeliverBIM
DisableDirPage=no
DirExistsWarning=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist_installer
OutputBaseFilename=DeliverBIM_Setup_v4.3.0
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName={#MyAppName} v{#MyAppVersion} (Revit 2026)

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "..\src\DrawingMarkStudio\bin\Release\net8.0-windows\DrawingMarkStudio.dll"; DestDir: "{app}\DrawingMarkStudio"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2026\DrawingMarkStudio.addin"
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2026\DeliverBIM.addin"

[UninstallDelete]
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2026\DeliverBIM.addin"

[Code]
function EscapeXml(const S: string): string;
begin
  Result := S;
  StringChangeEx(Result, '&', '&amp;', True);
  StringChangeEx(Result, '<', '&lt;', True);
  StringChangeEx(Result, '>', '&gt;', True);
end;

function GetUninstallString(): string;
var
  sUnInstPath: string;
  sUnInstallString: string;
begin
  sUnInstPath := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8D6E4A21-3B9C-4E12-9F5A-7C8E2B4A1030}_is1';
  sUnInstallString := '';
  if not RegQueryStringValue(HKCU, sUnInstPath, 'UninstallString', sUnInstallString) then
    RegQueryStringValue(HKLM, sUnInstPath, 'UninstallString', sUnInstallString);
  Result := sUnInstallString;
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  sUnInstallString: string;
  iResultCode: Integer;
begin
  Result := '';
  sUnInstallString := GetUninstallString();
  if sUnInstallString <> '' then
  begin
    sUnInstallString := RemoveQuotes(sUnInstallString);
    if FileExists(sUnInstallString) then
    begin
      Exec(sUnInstallString, '/VERYSILENT /NORESTART /SUPPRESSMSGBOXES', '', SW_HIDE, ewWaitUntilTerminated, iResultCode);
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  AddinDir, AddinPath, DllPath, XmlContent: string;
begin
  if CurStep = ssPostInstall then
  begin
    AddinDir := ExpandConstant('{userappdata}\Autodesk\Revit\Addins\2026');
    ForceDirectories(AddinDir);
    AddinPath := AddinDir + '\DeliverBIM.addin';
    DllPath := EscapeXml(ExpandConstant('{app}\DrawingMarkStudio\DrawingMarkStudio.dll'));

    XmlContent :=
      '<?xml version="1.0" encoding="utf-8" standalone="no"?>' + #13#10 +
      '<RevitAddIns>' + #13#10 +
      '  <AddIn Type="Application">' + #13#10 +
      '    <Name>DeliverBIM</Name>' + #13#10 +
      '    <Assembly>' + DllPath + '</Assembly>' + #13#10 +
      '    <AddInId>9E74C2A1-6B42-4A93-8F1D-3C85A0E24601</AddInId>' + #13#10 +
      '    <FullClassName>DrawingMarkStudio.App</FullClassName>' + #13#10 +
      '    <VendorId>DeliverBIM</VendorId>' + #13#10 +
      '    <VendorDescription>DeliverBIM - Revit 2026 BIM Delivery &amp; Modeling Toolkit</VendorDescription>' + #13#10 +
      '  </AddIn>' + #13#10 +
      '</RevitAddIns>' + #13#10;

    SaveStringToFile(AddinPath, XmlContent, False);
  end;
end;

[Messages]
WelcomeLabel1=欢迎安装 DeliverBIM v4.3.0
WelcomeLabel2=本向导将为您安装 Autodesk Revit 2026 复合型工程交付插件 DeliverBIM。%n%n若检测到旧版本，向导将自动静默卸载旧程序（保留您的个人参数与 AI 配置），再安装至您指定的目录并自动注册到 Revit 2026。%n%n安装前请确保已关闭 Revit 2026。
FinishedHeadingLabel=DeliverBIM v4.3.0 安装完成
FinishedLabel=插件已安装至您指定的目录，并已完成 Revit 2026 自动注册。现在可以启动 Revit 2026，在顶部功能区点击 DeliverBIM 开始使用。
