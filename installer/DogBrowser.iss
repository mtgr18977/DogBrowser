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
begin
  if CurUninstallStep = usPostUninstall then
  begin
    AppDir := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
    if CompareText(ExtractFileName(AppDir), 'Dog Browser') = 0 then
      DelTree(AppDir, True, True, True);
  end;
end;
