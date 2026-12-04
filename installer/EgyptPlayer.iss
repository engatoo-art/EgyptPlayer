; ============================================================
;  Egypt.Player installer (Inno Setup 6.5+ / 7)
;  Build:  ISCC.exe installer\EgyptPlayer.iss   (after "dotnet publish" into ..\publish)
; ============================================================

#define MyAppName "Egypt.Player"
; Version can be passed from the command line: ISCC /DMyAppVersion=1.2.0
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#define MyAppExe "EgyptPlayer.exe"
#define SourceDir "..\publish"

[Setup]
AppId={{6F1C2A7E-3B4D-4E8A-9C1F-2D7B5A9E0C34}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=Egypt.Player
DefaultDirName={autopf}\Egypt.Player
DefaultGroupName=Egypt.Player
DisableProgramGroupPage=yes
; Per-user install by default (no admin); user may choose "all users" in a dialog
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\dist
OutputBaseFilename=EgyptPlayer-Setup-{#MyAppVersion}
SetupIconFile=..\src\EgyptPlayer\Assets\EgyptPlayer.ico
UninstallDisplayIcon={app}\{#MyAppExe}
UninstallDisplayName={#MyAppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ShowLanguageDialog=yes
UsePreviousLanguage=no
ChangesAssociations=yes
CloseApplications=yes

[Languages]
Name: "arabic";  MessagesFile: "compiler:Languages\Arabic.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "french";  MessagesFile: "compiler:Languages\French.isl"

[CustomMessages]
english.AssocTask=Use Egypt.Player for all video and audio files ("Open with")
arabic.AssocTask=استخدام Egypt.Player لكل ملفات الفيديو والصوت ("فتح باستخدام")
french.AssocTask=Utiliser Egypt.Player pour tous les fichiers vidéo et audio (« Ouvrir avec »)
english.PlayerLangTitle=Player language
arabic.PlayerLangTitle=لغة البرنامج
french.PlayerLangTitle=Langue du lecteur
english.PlayerLangDesc=Choose the display language of Egypt.Player
arabic.PlayerLangDesc=اختر لغة واجهة Egypt.Player
french.PlayerLangDesc=Choisissez la langue d'affichage d'Egypt.Player
english.PlayerLangSub=You can change it any time from Settings.
arabic.PlayerLangSub=يمكنك تغييرها في أي وقت من الإعدادات.
french.PlayerLangSub=Vous pourrez la changer à tout moment dans les Paramètres.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "assoc"; Description: "{cm:AssocTask}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Egypt.Player"; Filename: "{app}\{#MyAppExe}"
Name: "{autodesktop}\Egypt.Player"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\EgyptPlayer"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\EgyptPlayer"; ValueType: string; ValueName: "Language"; ValueData: "{code:GetPlayerLang}"; Flags: uninsdeletevalue; Check: not WizardSilent
Root: HKCU; Subkey: "Software\EgyptPlayer"; ValueType: dword; ValueName: "LanguagePending"; ValueData: "1"; Flags: uninsdeletevalue; Check: not WizardSilent

[Run]
Filename: "{app}\{#MyAppExe}"; Parameters: "--register-assoc"; Flags: runhidden waituntilterminated; Tasks: assoc
Filename: "{app}\{#MyAppExe}"; Description: "{cm:LaunchProgram,Egypt.Player}"; Flags: nowait postinstall skipifsilent
; After an automatic (silent) update, reopen the player
Filename: "{app}\{#MyAppExe}"; Flags: nowait; Check: WizardSilent

[UninstallRun]
Filename: "{app}\{#MyAppExe}"; Parameters: "--unregister-assoc"; Flags: runhidden waituntilterminated; RunOnceId: "UnregAssoc"

[Code]
var
  LangPage: TInputOptionWizardPage;

procedure InitializeWizard;
begin
  LangPage := CreateInputOptionPage(wpSelectTasks,
    CustomMessage('PlayerLangTitle'), CustomMessage('PlayerLangDesc'),
    CustomMessage('PlayerLangSub'), True, False);
  LangPage.Add('العربية');
  LangPage.Add('English');
  LangPage.Add('Français');
  if ActiveLanguage = 'arabic' then
    LangPage.SelectedValueIndex := 0
  else if ActiveLanguage = 'french' then
    LangPage.SelectedValueIndex := 2
  else
    LangPage.SelectedValueIndex := 1;
end;

function GetPlayerLang(Param: String): String;
begin
  case LangPage.SelectedValueIndex of
    0: Result := 'ar';
    2: Result := 'fr';
  else
    Result := 'en';
  end;
end;
