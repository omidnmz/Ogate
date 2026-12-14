; Inno Setup script for Ogate. Built by .github/workflows/release.yml
; Local build:  iscc /DAppVersion=0.3.0 /DSourceDir=..\src\bin\Release\net48 installer\Ogate.iss

#ifndef AppVersion
  #define AppVersion "0.4.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\src\bin\Release\net48"
#endif

[Setup]
AppId={{8C1D7E2A-4B6F-4E9A-9C2D-5F3A1B7E6D40}
AppName=Ogate
AppVersion={#AppVersion}
AppVerName=Ogate {#AppVersion}
AppPublisher=omidnmz
AppPublisherURL=https://github.com/omidnmz/Ogate
AppSupportURL=https://github.com/omidnmz/Ogate/issues
DefaultDirName={autopf}\Ogate
DefaultGroupName=Ogate
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=Ogate-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\Ogate.exe
UninstallDisplayName=Ogate
CloseApplications=force

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Start Ogate automatically when I sign in"; GroupDescription: "Options:"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Options:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,Microsoft.Web.WebView2.Wpf.dll"; Flags: recursesubdirs ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Ogate"; Filename: "{app}\Ogate.exe"
Name: "{group}\Uninstall Ogate"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Ogate"; Filename: "{app}\Ogate.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Ogate.exe"; Parameters: "--enable-autostart"; Flags: runhidden waituntilterminated; Tasks: autostart; StatusMsg: "Registering automatic start..."
Filename: "{app}\Ogate.exe"; Parameters: "--disable-autostart"; Flags: runhidden waituntilterminated; Tasks: not autostart
Filename: "{app}\Ogate.exe"; Description: "Start Ogate now"; Flags: postinstall nowait skipifsilent

[UninstallRun]
; removes every firewall rule Ogate created and the startup task
Filename: "{app}\Ogate.exe"; Parameters: "--uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "OgateCleanup"

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\Ogate"

[Code]
procedure StopOgate();
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Ogate.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopOgate();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopOgate();
  Result := True;
end;
