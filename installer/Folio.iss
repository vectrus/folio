; Folio installer (Inno Setup)
;
; Per-user, no-admin install of Folio into %LOCALAPPDATA%\Programs\Folio.
; Always registers Folio as an available handler for .md / .markdown:
;   - right-click "Open with Folio" Explorer context menu verb
;   - entry in Settings > Apps > Default Apps (via RegisteredApplications)
;   - entry in the classic "Open with" picker
; Optional task (checked by default): make Folio the default app that
; opens .md / .markdown on double-click by claiming the ProgID and clearing
; any previous per-user UserChoice for those extensions.
;
; Build order:
;   1. dotnet publish -c Release -r win-x64 --self-contained true
;        -p:PublishSingleFile=true -o publish\win-x64
;      (run from src\Folio.App, or see the repo root for the exact command)
;   2. ISCC installer\Folio.iss

#define MyAppName "Folio"
#define MyAppVersion "1.2.0"
#define MyAppPublisher "Folio"
#define MyAppExeName "Folio.exe"
#define MyPublishDir "..\publish\win-x64"

[Setup]
AppId={{01BD2B9E-ED6D-4239-9B05-3E16C77CF4B7}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableDirPage=no
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=Folio-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
DisableWelcomePage=no
SetupIconFile=..\src\Folio.App\app.ico
ChangesAssociations=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#MyPublishDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#MyPublishDir}\Assets\*"; DestDir: "{app}\Assets"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyPublishDir}\Science\*"; DestDir: "{app}\Science"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked
Name: "fileassoc"; Description: "Open &.md files with Folio by default"; GroupDescription: "File associations:"; Flags: checkedonce

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "{code:LaunchParameters}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

; ---------------------------------------------------------------------------
; Registry: all HKCU (per-user, no admin required).
; ---------------------------------------------------------------------------
[Registry]

; 1. ProgID for Folio-owned Markdown documents.
Root: HKCU; Subkey: "Software\Classes\Folio.md"; ValueType: string; ValueName: ""; ValueData: "Markdown Document"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Folio.md\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"",0"
Root: HKCU; Subkey: "Software\Classes\Folio.md\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""

; 2. Let Explorer/"Open with" recognize the exe directly.
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".md"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".markdown"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\{#MyAppExeName}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""

; 3. Add Folio to the "Open with" list (always, even if not default).
Root: HKCU; Subkey: "Software\Classes\.md\OpenWithProgids"; ValueType: string; ValueName: "Folio.md"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.markdown\OpenWithProgids"; ValueType: string; ValueName: "Folio.md"; ValueData: ""; Flags: uninsdeletevalue

; 4. Explicit named right-click verb: "Open with Folio".
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.md\shell\OpenWithFolio"; ValueType: string; ValueName: ""; ValueData: "Open with Folio"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.md\shell\OpenWithFolio"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Open with Folio"
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.md\shell\OpenWithFolio"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"""
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.md\shell\OpenWithFolio\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.markdown\shell\OpenWithFolio"; ValueType: string; ValueName: ""; ValueData: "Open with Folio"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.markdown\shell\OpenWithFolio"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Open with Folio"
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.markdown\shell\OpenWithFolio"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"""
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.markdown\shell\OpenWithFolio\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""

; 5. Capabilities + RegisteredApplications: choosable in Default Apps settings.
Root: HKCU; Subkey: "Software\Folio"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Folio\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#MyAppName}"
Root: HKCU; Subkey: "Software\Folio\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "A lightweight Markdown reader and editor."
Root: HKCU; Subkey: "Software\Folio\Capabilities\FileAssociations"; ValueType: string; ValueName: ".md"; ValueData: "Folio.md"
Root: HKCU; Subkey: "Software\Folio\Capabilities\FileAssociations"; ValueType: string; ValueName: ".markdown"; ValueData: "Folio.md"
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Folio"; ValueData: "Software\Folio\Capabilities"; Flags: uninsdeletevalue

; 6. Optional task: make Folio the default double-click handler.
;    Clears any previous UserChoice so the ProgID below takes effect.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.md\UserChoice"; ValueType: none; Flags: deletekey; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.markdown\UserChoice"; ValueType: none; Flags: deletekey; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.md"; ValueType: string; ValueName: ""; ValueData: "Folio.md"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKCU; Subkey: "Software\Classes\.markdown"; ValueType: string; ValueName: ""; ValueData: "Folio.md"; Flags: uninsdeletevalue; Tasks: fileassoc

[UninstallDelete]
; Browser component data, OCR language files, temporary pictures, and the log. Folio made all of it.
; Settings, keys, and the library are in {userappdata}\Folio and stay.
Type: filesandordirs; Name: "{localappdata}\Folio"
; Never {app} as a whole: someone can install into a folder that holds other files.
Type: dirifempty; Name: "{app}"

; ---------------------------------------------------------------------------
; Extra programs page: shows which optional programs are already installed.
; It only looks; installing them happens in Folio (Help > Setup check).
; Folio's own check (src\Folio.App\Help\SetupCheck.cs) is more thorough.
; ---------------------------------------------------------------------------
[Code]
var
  OpenSetupCheck: TNewCheckBox;

function OnPath(const Exe: String): Boolean;
begin
  Result := FileSearch(Exe, GetEnv('PATH')) <> '';
end;

{ Is Base\<folder that matches Mask>\Rest there? For folders with a version number in the name. }
function InVersionFolder(const Base, Mask, Rest: String): Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if FindFirst(Base + '\' + Mask, Found) then
  try
    repeat
      if ((Found.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and
         FileExists(Base + '\' + Found.Name + '\' + Rest) then
        Result := True;
    until Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

function HasTesseract: Boolean;
begin
  Result := OnPath('tesseract.exe') or
    FileExists(ExpandConstant('{commonpf64}\Tesseract-OCR\tesseract.exe')) or
    FileExists(ExpandConstant('{commonpf32}\Tesseract-OCR\tesseract.exe')) or
    FileExists(ExpandConstant('{localappdata}\Programs\Tesseract-OCR\tesseract.exe'));
end;

function HasGhostscript: Boolean;
begin
  Result := OnPath('gswin64c.exe') or OnPath('gswin32c.exe') or
    InVersionFolder(ExpandConstant('{commonpf64}\gs'), 'gs*', 'bin\gswin64c.exe') or
    InVersionFolder(ExpandConstant('{commonpf32}\gs'), 'gs*', 'bin\gswin32c.exe') or
    InVersionFolder(ExpandConstant('{localappdata}\Programs\gs'), 'gs*', 'bin\gswin64c.exe');
end;

function HasOcrmypdf: Boolean;
begin
  Result := OnPath('ocrmypdf.exe') or
    InVersionFolder(ExpandConstant('{userappdata}\Python'), 'Python3*', 'Scripts\ocrmypdf.exe') or
    InVersionFolder(ExpandConstant('{localappdata}\Programs\Python'), 'Python3*', 'Scripts\ocrmypdf.exe') or
    InVersionFolder(ExpandConstant('{commonpf64}'), 'Python3*', 'Scripts\ocrmypdf.exe') or
    InVersionFolder(ExpandConstant('{sd}'), 'Python3*', 'Scripts\ocrmypdf.exe');
end;

function HasOllama: Boolean;
begin
  Result := OnPath('ollama.exe') or
    FileExists(ExpandConstant('{localappdata}\Programs\Ollama\ollama.exe'));
end;

function HasPandoc: Boolean;
begin
  Result := OnPath('pandoc.exe') or
    FileExists(ExpandConstant('{localappdata}\Pandoc\pandoc.exe')) or
    FileExists(ExpandConstant('{commonpf64}\Pandoc\pandoc.exe'));
end;

function HasWebView2: Boolean;
var
  Version: String;
begin
  Result :=
    (RegQueryStringValue(HKLM32, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) or
     RegQueryStringValue(HKCU, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version)) and
    (Version <> '') and (Version <> '0.0.0.0');
end;

function AddRow(const Page: TWizardPage; const Top: Integer; const Name, Purpose: String; const Installed: Boolean): Integer;
var
  NameText, StateText, PurposeText: TNewStaticText;
begin
  NameText := TNewStaticText.Create(Page);
  NameText.Parent := Page.Surface;
  NameText.Caption := Name;
  NameText.Font.Style := [fsBold];
  NameText.Top := Top;

  StateText := TNewStaticText.Create(Page);
  StateText.Parent := Page.Surface;
  if Installed then
    StateText.Caption := 'Installed'
  else
    StateText.Caption := 'Not found';
  StateText.Left := ScaleX(104);
  StateText.Top := Top;

  PurposeText := TNewStaticText.Create(Page);
  PurposeText.Parent := Page.Surface;
  PurposeText.Caption := Purpose;
  PurposeText.Left := ScaleX(176);
  PurposeText.Top := Top;

  Result := Top + ScaleY(20);
end;

procedure InitializeWizard;
var
  Page: TWizardPage;
  Intro: TNewStaticText;
  Top: Integer;
  Ocr: Boolean;
begin
  Page := CreateCustomPage(wpInfoAfter, 'Extra programs',
    'Folio is installed. It can do more with these free programs.');

  Intro := TNewStaticText.Create(Page);
  Intro.Parent := Page.Surface;
  Intro.AutoSize := False;
  Intro.WordWrap := True;
  Intro.Width := Page.SurfaceWidth;
  Intro.Height := ScaleY(34);
  Intro.Caption := 'You need none of them to write, or to import PDFs that already contain text. ' +
    'Folio does not include them, but it helps you install them.';

  Ocr := HasTesseract and HasGhostscript and HasOcrmypdf;
  Top := ScaleY(42);
  Top := AddRow(Page, Top, 'Tesseract', 'Scanned PDFs: recognises the letters', HasTesseract);
  Top := AddRow(Page, Top, 'Ghostscript', 'Scanned PDFs: turns pages into images', HasGhostscript);
  Top := AddRow(Page, Top, 'OCRmyPDF', 'Scanned PDFs: drives the two above', HasOcrmypdf);
  Top := AddRow(Page, Top, 'Ollama', 'AI models on this computer', HasOllama);
  Top := AddRow(Page, Top, 'Pandoc', 'Export to Word, PDF and more', HasPandoc);
  Top := AddRow(Page, Top, 'WebView2', 'The preview beside the editor', HasWebView2);

  OpenSetupCheck := TNewCheckBox.Create(Page);
  OpenSetupCheck.Parent := Page.Surface;
  OpenSetupCheck.Top := Top + ScaleY(12);
  OpenSetupCheck.Width := Page.SurfaceWidth;
  OpenSetupCheck.Height := ScaleY(20);
  OpenSetupCheck.Caption := 'Help me install what is missing when Folio starts';
  OpenSetupCheck.Checked := not (Ocr and HasOllama and HasPandoc and HasWebView2);

  Intro := TNewStaticText.Create(Page);
  Intro.Parent := Page.Surface;
  Intro.Top := OpenSetupCheck.Top + ScaleY(26);
  Intro.Caption := 'You can open this later in Folio: Help > Setup check.';
end;

function LaunchParameters(Param: String): String;
begin
  Result := '';
  if OpenSetupCheck.Checked then
    Result := '--setup-check';
end;
