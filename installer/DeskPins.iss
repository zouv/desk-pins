; DeskPins per-user installer (Inno Setup 6).
; Build with: ISCC.exe /DMyVersion=<x.y.z> /DSourceDir=<unpack dir> /DOutputDir=<release dir> installer\DeskPins.iss

#ifndef MyVersion
  #define MyVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\release\unpack"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist\release"
#endif

[Setup]
AppId={{5C1C3584-43EE-46C9-AAF1-0F382D824743}
AppName=DeskPins
AppVersion={#MyVersion}
AppVerName=DeskPins {#MyVersion}
AppPublisher=DeskPins
DefaultDirName={localappdata}\Programs\DeskPins
DefaultGroupName=DeskPins
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename=DeskPins_{#MyVersion}_x64-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\DeskPins.exe
SetupIconFile=..\assets\icons\DeskPins.ico
VersionInfoVersion={#MyVersion}.0

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\DeskPins"; Filename: "{app}\DeskPins.exe"
Name: "{group}\卸载 DeskPins"; Filename: "{uninstallexe}"
Name: "{userdesktop}\DeskPins"; Filename: "{app}\DeskPins.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\DeskPins.exe"; Description: "启动 DeskPins"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; User data lives in %LOCALAPPDATA%\DeskPins and is intentionally kept.
