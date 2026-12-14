[Setup]
AppId=snilend.Chrona
AppName=Chrona
AppVersion=1.8.0-preview.3
AppPublisher=snilend
AppPublisherURL=https://github.com/snilend/Chrona
DefaultDirName={localappdata}\Programs\Chrona
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
UninstallDisplayIcon={app}\Chrona.exe
SetupIconFile=Assets\ChronaIcon.ico
WizardSmallImageFile=Assets\ChronaWizard.bmp
OutputDir=dist
OutputBaseFilename=Chrona-Setup-x64
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start Chrona when I sign in"; Flags: unchecked

[Files]
Source: "payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "LICENSE.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "PRIVACY.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Chrona"; Filename: "{app}\Chrona.exe"
Name: "{userdesktop}\Chrona"; Filename: "{app}\Chrona.exe"; Tasks: desktopicon
Name: "{userstartup}\Chrona"; Filename: "{app}\Chrona.exe"; Parameters: "--startup"; Tasks: startup

[Run]
Filename: "{app}\Chrona.exe"; Description: "Launch Chrona"; Flags: postinstall nowait skipifsilent
