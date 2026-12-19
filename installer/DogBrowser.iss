; Dog Browser installer (Inno Setup 6). Built in CI:
;   iscc /DAppVersion=0.1.42 /DArch=x64 /DSourceDir=..\publish\win-x64 installer\DogBrowser.iss
; Installs per user (no admin prompt) into %LOCALAPPDATA%\Programs\Dog Browser.
; The app is self-contained (.NET and Windows App SDK inside), and WebView2 ships with Windows 11.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#if Arch == "arm64"
  #define ArchAllowed "arm64"
#else
  #define ArchAllowed "x64compatible"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\win-" + Arch
#endif

[Setup]
AppId={{AA675160-8B07-49B5-950F-3397B84FB5DA}
AppName=Dog Browser
AppVersion={#AppVersion}
AppVerName=Dog Browser {#AppVersion}
AppPublisher=Dog Browser
AppPublisherURL=https://github.com/mtgr18977/DogBrowser
AppSupportURL=https://github.com/mtgr18977/DogBrowser/issues
DefaultDirName={autopf}\Dog Browser
DefaultGroupName=Dog Browser
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed={#ArchAllowed}
ArchitecturesInstallIn64BitMode={#ArchAllowed}
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=DogBrowser-Setup-{#AppVersion}-{#Arch}
SetupIconFile=..\src\DogBrowser.App\Assets\DogBrowser.ico
UninstallDisplayIcon={app}\DogBrowser.exe
UninstallDisplayName=Dog Browser
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
InfoBeforeFile=privacidade.txt
LicenseFile=..\LICENSE
VersionInfoVersion={#AppVersion}
VersionInfoProductName=Dog Browser
VersionInfoDescription=Instalador do Dog Browser
CloseApplications=yes
ChangesAssociations=yes
RestartApplications=no

[Languages]
Name: "pt"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "terceiros.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Registry]
; Registers Dog as a browser, so it shows up in Settings > Apps > Default apps. Windows never
; lets an app make itself the default: the user picks "Definir padrão" there (or the menu item
; "Tornar o Dog o navegador padrão…", which opens that page). HKA is HKCU for a per-user install
; and HKLM for an all-users one. The app writes the same keys for the current user when they
; are missing (src\DogBrowser.App\Browser\DefaultBrowser.cs): keep both in step.
Root: HKA; Subkey: "Software\Classes\DogBrowserHTML"; ValueType: string; ValueName: ""; ValueData: "Dog Browser HTML Document"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\DogBrowserHTML"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\DogBrowserHTML\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\DogBrowser.exe"",0"
Root: HKA; Subkey: "Software\Classes\DogBrowserHTML\Application"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Dog Browser"
Root: HKA; Subkey: "Software\Classes\DogBrowserHTML\Application"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: """{app}\DogBrowser.exe"",0"
Root: HKA; Subkey: "Software\Classes\DogBrowserHTML\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\DogBrowser.exe"" ""%1"""
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser"; ValueType: string; ValueName: ""; ValueData: "Dog Browser"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\DogBrowser.exe"",0"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\DogBrowser.exe"""
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Dog Browser"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Navegador com farejadas: suas páginas em árvore, sem abas."
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: """{app}\DogBrowser.exe"",0"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities\StartMenu"; ValueType: string; ValueName: "StartMenuInternet"; ValueData: "DogBrowser"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities\URLAssociations"; ValueType: string; ValueName: "http"; ValueData: "DogBrowserHTML"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities\URLAssociations"; ValueType: string; ValueName: "https"; ValueData: "DogBrowserHTML"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities\FileAssociations"; ValueType: string; ValueName: ".htm"; ValueData: "DogBrowserHTML"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities\FileAssociations"; ValueType: string; ValueName: ".html"; ValueData: "DogBrowserHTML"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities\FileAssociations"; ValueType: string; ValueName: ".shtml"; ValueData: "DogBrowserHTML"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities\FileAssociations"; ValueType: string; ValueName: ".xht"; ValueData: "DogBrowserHTML"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities\FileAssociations"; ValueType: string; ValueName: ".xhtml"; ValueData: "DogBrowserHTML"
Root: HKA; Subkey: "Software\Classes\.htm\OpenWithProgids"; ValueType: string; ValueName: "DogBrowserHTML"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.html\OpenWithProgids"; ValueType: string; ValueName: "DogBrowserHTML"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.shtml\OpenWithProgids"; ValueType: string; ValueName: "DogBrowserHTML"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.xht\OpenWithProgids"; ValueType: string; ValueName: "DogBrowserHTML"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.xhtml\OpenWithProgids"; ValueType: string; ValueName: "DogBrowserHTML"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Dog Browser"; ValueData: "Software\Clients\StartMenuInternet\DogBrowser\Capabilities"; Flags: uninsdeletevalue

[Icons]
Name: "{autoprograms}\Dog Browser"; Filename: "{app}\DogBrowser.exe"
Name: "{autodesktop}\Dog Browser"; Filename: "{app}\DogBrowser.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\DogBrowser.exe"; Description: "{cm:LaunchProgram,Dog Browser}"; Flags: nowait postinstall skipifsilent
; Automatic updates run the setup silently with /RELAUNCH=1: open Dog again when done.
Filename: "{app}\DogBrowser.exe"; Flags: nowait skipifnotsilent; Check: ShouldRelaunch

; Old files from previous versions are removed by the [Code] below, and only from a folder
; named "Dog Browser": an [UninstallDelete] of {app} would wipe a folder like "Documentos"
; if someone had chosen it as the install folder. User data (%LOCALAPPDATA%\DogBrowser) is kept.

[Code]
function ShouldRelaunch: Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  AppDir: String;
  I: Integer;
  Exts: array of String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    // The app may also have registered itself for this user ("Tornar padrão" in an all-users
    // install, or an earlier portable run): take that out too.
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\DogBrowserHTML');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Clients\StartMenuInternet\DogBrowser');
    RegDeleteValue(HKCU, 'Software\RegisteredApplications', 'Dog Browser');
    SetArrayLength(Exts, 5);
    Exts[0] := '.htm';
    Exts[1] := '.html';
    Exts[2] := '.shtml';
    Exts[3] := '.xht';
    Exts[4] := '.xhtml';
    for I := 0 to GetArrayLength(Exts) - 1 do
      RegDeleteValue(HKCU, 'Software\Classes\' + Exts[I] + '\OpenWithProgids', 'DogBrowserHTML');
    AppDir := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
    if CompareText(ExtractFileName(AppDir), 'Dog Browser') = 0 then
      DelTree(AppDir, True, True, True);
  end;
end;
