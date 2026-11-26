; Inno Setup script for PC Deployment Toolkit
; Build it with build-installer.ps1 (publishes the EXE first, then runs this).
; Needs Inno Setup 6.3 or newer:  winget install JRSoftware.InnoSetup
;
; The app is published self-contained (.NET is inside the EXE), so there is no runtime
; to download. The "System check" page instead verifies the Windows features the
; checks rely on and explains what will be limited if any are missing.

#define AppName      "PC Deployment Toolkit"
#define AppVersion   "1.1.0"
#define AppExe       "BreakFixToolkit.exe"
#define PublishDir   "..\src\BreakFix.Ui\bin\Release\net10.0-windows\win-x64\publish"

[Setup]
; Keep this AppId the same forever, so new versions upgrade in place.
AppId={{2AC6A0C3-E461-4447-973E-B35A27F0A8A9}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Installs for the current user without admin rights; can still choose "all users".
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
; Hard requirement: Windows 10 1809 or newer (Windows 11 included).
MinVersion=10.0.17763
; x64 build; also runs on Windows on ARM through emulation.
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\src\BreakFix.Ui\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir=Output
OutputBaseFilename=PCDeploymentToolkit-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "runasadmin"; Description: "Always run as administrator (needed for BitLocker status and saved Wi-Fi passwords)"; GroupDescription: "Permissions:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\*.dll";     DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}";  Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; "Run as administrator" compatibility flag for this EXE (removed on uninstall).
Root: HKCU; Subkey: "Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers"; \
    ValueType: string; ValueName: "{app}\{#AppExe}"; ValueData: "~ RUNASADMIN"; \
    Tasks: runasadmin; Flags: uninsdeletevalue

[Run]
; shellexec so Windows shows the UAC prompt when "run as administrator" is on.
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent shellexec

[Code]
var
  CheckPage: TOutputMsgMemoWizardPage;
  WarnCount: Integer;

function Row(Status, Name, Detail: String): String;
begin
  Result := '[' + Status + ']  ' + Name + #13#10 + '          ' + Detail + #13#10#13#10;
end;

function Ok(Name, Detail: String): String;
begin
  Result := Row(' OK ', Name, Detail);
end;

function Warn(Name, Detail: String): String;
begin
  WarnCount := WarnCount + 1;
  Result := Row('WARN', Name, Detail);
end;

function BuildReport(): String;
var
  V: TWindowsVersion;
  S, Sys, Edition: String;
  FreeB, TotalB: Int64;
begin
  WarnCount := 0;
  S := '';
  Sys := ExpandConstant('{sys}');

  { Windows version }
  GetWindowsVersionEx(V);
  if V.Build >= 22000 then
    S := S + Ok('Windows 11', 'Build ' + IntToStr(V.Build))
  else
    S := S + Ok('Windows 10', 'Build ' + IntToStr(V.Build));

  { CPU architecture }
  if IsArm64 then
    S := S + Ok('Windows on ARM', 'Runs the x64 app through built-in emulation')
  else
    S := S + Ok('64-bit Windows (x64)', 'Native');

  { .NET }
  S := S + Ok('.NET 10 runtime', 'Included inside the app - nothing to install');

  { PowerShell + Storage module (Disk Health / SMART check) }
  if FileExists(Sys + '\WindowsPowerShell\v1.0\powershell.exe') then
  begin
    if DirExists(Sys + '\WindowsPowerShell\v1.0\Modules\Storage') then
      S := S + Ok('Windows PowerShell + Storage module', 'Used by the Disk Health (SMART) check')
    else
      S := S + Warn('Storage PowerShell module missing', 'Disk Health (SMART) check will show "unknown"');
  end
  else
    S := S + Warn('Windows PowerShell missing', 'Disk Health (SMART) check will show "unknown"');

  { BitLocker (manage-bde) - not available on Home editions }
  Edition := '';
  RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\Windows NT\CurrentVersion', 'EditionID', Edition);
  if (Pos('Core', Edition) = 1) or (not FileExists(Sys + '\manage-bde.exe')) then
    S := S + Warn('BitLocker tools not available', 'Windows Home edition (' + Edition + '): BitLocker check will be skipped')
  else
    S := S + Ok('BitLocker tools (manage-bde)', 'Windows ' + Edition);

  { Wi-Fi profile export (netsh wlan) }
  if RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\WlanSvc') then
    S := S + Ok('Wi-Fi service (WLAN AutoConfig)', 'Wi-Fi profile backup available')
  else
    S := S + Warn('No Wi-Fi service', 'Normal on desktops without Wi-Fi; Wi-Fi backup will find nothing');

  { Free space on the system drive (backups go to the Desktop by default) }
  if GetSpaceOnDisk64(AddBackslash(ExpandConstant('{sd}')), FreeB, TotalB) then
  begin
    if (FreeB div 1048576) >= 2048 then
      S := S + Ok('Free disk space', IntToStr(FreeB div 1048576) + ' MB free on ' + ExpandConstant('{sd}'))
    else
      S := S + Warn('Low disk space', 'Only ' + IntToStr(FreeB div 1048576) + ' MB free - backups may not fit');
  end;

  { Admin rights }
  if IsAdmin then
    S := S + Ok('Administrator', 'Setup is running elevated')
  else
    S := S + Warn('Standard user', 'BitLocker status and Wi-Fi passwords need admin. Tick "Always run as administrator" on the next page, or right-click the app > Run as administrator.');

  Result := S;
end;

procedure InitializeWizard();
var
  Report, Summary: String;
begin
  Report := BuildReport();
  if WarnCount = 0 then
    Summary := 'Everything this PC needs is already in place. Click Next to continue.'
  else
    Summary := IntToStr(WarnCount) + ' item(s) need attention. You can still install; the related checks will be limited.';

  CheckPage := CreateOutputMsgMemoPage(wpWelcome,
    'System check',
    'Checking this PC for everything PC Deployment Toolkit needs.',
    Summary, '');
  CheckPage.RichEditViewer.Font.Name := 'Consolas';
  CheckPage.RichEditViewer.Font.Size := 9;
  CheckPage.RichEditViewer.Text := Report;
end;
