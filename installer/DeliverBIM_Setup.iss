; DeliverBIM v3.0.0 Graphical Installer (Inno Setup 6)
#define MyAppName "DeliverBIM"
#define MyAppVersion "3.0.0"
#define MyAppPublisher "DeliverBIM Studio"
#define MyAppURL "https://github.com/liuningjie989-daofei/Revit2026-DrawingMark-Studio"

[Setup]
AppId={{8D6E4A21-3B9C-4E12-9F5A-7C8E2B4A1030}
AppName={#MyAppName} for Revit 2026
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
DefaultDirName={userappdata}\Autodesk\Revit\Addins\2026
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist_installer
OutputBaseFilename=DeliverBIM_Setup_v3.0.0
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName={#MyAppName} v{#MyAppVersion} (Revit 2026)

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "..\src\DrawingMarkStudio\bin\Release\net8.0-windows\DrawingMarkStudio.dll"; DestDir: "{app}\DrawingMarkStudio"; Flags: ignoreversion
Source: "DeliverBIM.addin"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{app}\DrawingMarkStudio.addin"

[Messages]
WelcomeLabel1=欢迎安装 DeliverBIM v3.0.0
WelcomeLabel2=本向导将自动为 Autodesk Revit 2026 安装 DeliverBIM 插件（包含通用工具、模型工具、出图专包与项目交付四大模块），并自动清理旧版残留配置。%n%n安装前请确保已关闭 Revit 2026。
FinishedHeadingLabel=DeliverBIM v3.0.0 安装完成
FinishedLabel=插件已成功部署至 Revit 2026 加载目录。现在可以启动 Revit 2026，在顶部功能区点击 DeliverBIM 开始使用。
