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
#define MyAppVersion "1.1.0"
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

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked
Name: "fileassoc"; Description: "Open &.md files with Folio by default"; GroupDescription: "File associations:"; Flags: checkedonce

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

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
; Best-effort cleanup of the WebView2 user data folder and any leftover
; per-tab render temp files created at runtime.
Type: filesandordirs; Name: "{localappdata}\Folio"
Type: filesandordirs; Name: "{app}"
