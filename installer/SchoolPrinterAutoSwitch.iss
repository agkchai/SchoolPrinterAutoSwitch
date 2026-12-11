; Inno Setup 6 Script for SchoolPrinterAutoSwitch v2.0.0

#define MyAppName "SchoolPrinterAutoSwitch"
#define MyAppVersion "2.0.0"
#define MyAppPublisher "School Printer Auto Switch"
#define MyAppExeName "SchoolPrinterAutoSwitch.exe"

[Setup]
AppId={{8F4C7B3E-2A1D-4E5B-9C6A-1D2E3F4A5B6C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
OutputDir=D:\SchoolPrinterAutoSwitch\installer\Output
OutputBaseFilename=SchoolPrinterAutoSwitch-Setup-v{#MyAppVersion}
SetupIconFile=D:\SchoolPrinterAutoSwitch\src\SchoolPrinterAutoSwitch\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "Auto-Start minimized on Windows login (Recommended)"; GroupDescription: "Startup Options:"

[Files]
Source: "D:\SchoolPrinterAutoSwitch\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "D:\SchoolPrinterAutoSwitch\installer\drivers\win-g2010-1_3-n_mcd.exe"; DestDir: "{app}\drivers"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#MyAppName}"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
; Add Firewall rules if running elevated (silently ignored if non-admin)
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""SchoolPrinterAutoSwitch P2P (UDP 9185)"" dir=in action=allow protocol=UDP localport=9185"; Flags: runhidden waituntilterminated; Check: IsAdminInstallMode
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""SchoolPrinterAutoSwitch PrintServer (TCP 9100,9180)"" dir=in action=allow protocol=TCP localport=9100,9180"; Flags: runhidden waituntilterminated; Check: IsAdminInstallMode
; Optional: Launch bundled Canon G2010 driver installer if present (shellexec handles UAC elevation)
Filename: "{app}\drivers\win-g2010-1_3-n_mcd.exe"; Description: "Install Canon PIXMA G2010 Driver (win-g2010-1_3-n_mcd.exe)"; Flags: shellexec nowait postinstall skipifsilent unchecked; Check: FileExists(ExpandConstant('{app}\drivers\win-g2010-1_3-n_mcd.exe'))
; Launch after installation
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""SchoolPrinterAutoSwitch P2P (UDP 9185)"""; Flags: runhidden waituntilterminated; RunOnceId: "DelFwP2P"; Check: IsAdminInstallMode
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""SchoolPrinterAutoSwitch PrintServer (TCP 9100,9180)"""; Flags: runhidden waituntilterminated; RunOnceId: "DelFwSrv"; Check: IsAdminInstallMode

