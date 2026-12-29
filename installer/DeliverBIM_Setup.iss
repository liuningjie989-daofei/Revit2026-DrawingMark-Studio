[Setup]
AppId={{8951D6CC-AB72-422A-BED8-49C6D56A117B}
AppName=DeliverBIM Team for Revit 2026
AppVersion=5.0.0
DefaultDirName={localappdata}\DeliverBIM.Team
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist_installer
OutputBaseFilename=DeliverBIM-Team-V5.0.0-Revit2026
Compression=lzma2
WizardStyle=modern
ArchitecturesAllowed=x64compatible

[Files]
Source: "..\src\DrawingMarkStudio\bin\Release\net8.0-windows\DeliverBIM.Team.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026\DeliverBIM.Team"; Flags: ignoreversion
Source: "DeliverBIM.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026"; DestName: "DeliverBIM.Team.addin"; Flags: ignoreversion
