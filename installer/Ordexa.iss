; Inno Setup script for Ordexa. Build with installer\build-installer.ps1 (publishes the app first).
#define AppName "Ordexa"
#ifndef AppVersion
  ; the release build passes the tag's version: ISCC /DAppVersion=1.2.3 (.github/workflows/release.yml)
  #define AppVersion "0.0.1"
#endif
#define AppExe "Ordexa.exe"
#define PublishDir "..\publish"

[Setup]
AppId={{6F2A9C1E-3B7D-4E8A-9C55-0D1E2F3A4B5C}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppName}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=Ordexa-Setup-{#AppVersion}
SetupIconFile=..\src\Ordexa.App\Ordexa.ico
; Brand images, exported from Assets\*.svg by make-brand.cs (100 % and 200 % scale)
WizardImageFile=Assets\WizardImage.bmp,Assets\WizardImage@2x.bmp
WizardSmallImageFile=Assets\WizardSmall.bmp,Assets\WizardSmall@2x.bmp
WizardImageStretch=no
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; Ordexa only works with the user's own files: installing just for the current user needs no administrator rights.
; Setup asks (or pass /ALLUSERS) to install for everyone into Program Files instead.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
; Setup and Uninstall wait until Ordexa is closed (the app holds this mutex while it runs, App.xaml.cs):
; replacing or removing files of a running app, or closing it by force mid-copy, could leave a half-written file.
AppMutex=Ordexa.Running
; Always asks English or Portuguese (Windows' language preselected); Ordexa uses the same one (--language= in [Run])
ShowLanguageDialog=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[CustomMessages]
english.RemoveSettings=Also remove your Ordexa settings (folders, destinations, rules and history)?
brazilianportuguese.RemoveSettings=Remover também as configurações do Ordexa (pastas, destinos, regras e histórico)?
english.AppLanguage=en
brazilianportuguese.AppLanguage=pt-BR

[Messages]
; the language asked here is Ordexa's too, not only the installer's
english.SelectLanguageLabel=Select the language for Ordexa and its installation.
brazilianportuguese.SelectLanguageLabel=Selecione o idioma do Ordexa e da instalação.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "notices\*"; DestDir: "{app}\notices"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; "Start with Windows" (set from the Ordexa icon in the notification area): nothing is written here, only removed on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Ordexa"; Flags: uninsdeletevalue dontcreatekey

[Run]
; the first start keeps the language picked here (an existing choice wins)
Filename: "{app}\{#AppExe}"; Parameters: "--language={cm:AppLanguage}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; an update started from Ordexa opens it again, as the user (not as administrator, after an install for all users)
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: IsUpdate

[Code]
// Started by Ordexa's updater (AutoUpdate.cs passes /UPDATE=1).
function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

// Ordexa closes right after starting its update: wait for it (up to 30 s) instead of refusing as AppMutex would.
function InitializeSetup: Boolean;
var
  Tries: Integer;
begin
  Tries := 0;
  if IsUpdate then
    while CheckForMutexes('Ordexa.Running') and (Tries < 120) do
    begin
      Sleep(250);
      Tries := Tries + 1;
    end;
  Result := True;
end;

// Settings and history live in %LocalAppData%\Ordexa; ask before removing them (silent uninstall keeps them).
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\Ordexa');
    if DirExists(DataDir) and
       (SuppressibleMsgBox(CustomMessage('RemoveSettings'),
          mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES) then
      DelTree(DataDir, True, True, True);
  end;
end;
