; Reviewed preview. Build only from a separately verified public ZIP.
#ifndef AppVersion
  #error AppVersion required
#endif
#ifndef PackageSha256
  #error Package SHA256 required
#endif
#ifndef PayloadDir
  #error Verified payload folder required
#endif
#ifndef HelperExe
  #error Lifecycle helper executable required
#endif
#ifndef OutputDir
  #error Output directory required
#endif
#ifndef VcMinimum
  #error Explicit x64 VC runtime minimum required
#endif
#ifndef PreviewLabel
  #define PreviewLabel "reviewed preview candidate"
#endif
#define Product "GlassKit"
#define Bundle "{app}\versions\" + AppVersion
#define Hub Bundle + "\Hub\GlassKit.Hub.exe"
#define Lifecycle "{app}\Installer\GlassKit.Lifecycle.exe"

[Setup]
AppId={{4FCA6E5B-1BA2-4798-99F1-C0BC46269056}
AppName={#Product}
AppVersion={#AppVersion}
AppVerName={#Product} {#AppVersion} Preview ({#PreviewLabel})
AppPublisher=GlassKit
DefaultDirName={localappdata}\Programs\GlassKit
DefaultGroupName=GlassKit
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=no
UsePreviousGroup=no
UsePreviousTasks=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22621
AllowUNCPath=no
CloseApplications=no
RestartApplications=no
AlwaysRestart=no
RestartIfNeededByRun=no
UninstallLogMode=append
UninstallDisplayName={#Product} {#AppVersion} Preview
UninstallDisplayIcon={#Hub}
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName=GlassKit Preview
VersionInfoDescription=GlassKit {#AppVersion} Preview Setup
VersionInfoCompany=GlassKit
LicenseFile={#PayloadDir}\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=GlassKit-{#AppVersion}-preview-Setup
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
SetupMutex=GlassKit.Setup.v1

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Every file is from the exact verified ZIP except the single ownership marker.
Source: "{#PayloadDir}\*"; DestDir: "{#Bundle}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#HelperExe}"; DestDir: "{app}\Installer"; DestName: "GlassKit.Lifecycle.exe"; Flags: ignoreversion
Source: "{#HelperExe}"; DestName: "LifecycleBootstrap.exe"; Flags: dontcopy

[Icons]
Name: "{userprograms}\GlassKit\GlassKit"; Filename: "{#Hub}"; WorkingDir: "{#Bundle}\Hub"
Name: "{userdesktop}\GlassKit"; Filename: "{#Hub}"; WorkingDir: "{#Bundle}\Hub"; Tasks: desktopicon

[Run]
Filename: "{#Hub}"; Description: "{cm:LaunchProgram,GlassKit Hub}"; WorkingDir: "{#Bundle}\Hub"; Flags: postinstall unchecked nowait skipifsilent runasoriginaluser

; No [Registry] entries for startup, no [UninstallDelete], no [InstallDelete],
; no restart manager or force-close. Inno logs only the exact installed files.

[Code]
const
  ProductVersion = '{#AppVersion}';
  PayloadHash = '{#PackageSha256}';
  VcMin = '{#VcMinimum}';
  DotNetUrl = 'https://dotnet.microsoft.com/download/dotnet/10.0';
  VcUrl = 'https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist';

function Q(const S: String): String;
begin
  Result := '"' + S + '"';
end;

function HelperRun(const Helper, Args: String; var ExitCode: Integer): Boolean;
begin
  ExitCode := -1;
  Result := Exec(Helper, Args, '', SW_HIDE, ewWaitUntilTerminated, ExitCode) and (ExitCode = 0);
end;

function LocalMessage(const English, Russian: String): String;
begin
  if ActiveLanguage = 'russian' then Result := Russian else Result := English;
end;

function OwnershipError: String;
begin
  Result := LocalMessage('The install location or its owner marker cannot be verified. No installed files or unrelated applications were changed. Do not copy a portable bundle over an installed version.',
    'Не удалось подтвердить папку или маркер установки. Файлы установки и посторонние приложения не изменены. Не копируйте portable-сборку поверх установленной версии.');
end;

function BusyError: String;
begin
  Result := LocalMessage('An installer-owned GlassKit instance could not be safely stopped or the Dock guard did not confirm taskbar restoration. Close the installed modules normally and retry. Setup will not kill processes, alter Explorer or remove files.',
    'Не удалось безопасно завершить установленные модули GlassKit или подтвердить восстановление панели задач. Штатно закройте установленные модули и повторите. Setup не убивает процессы, не меняет Explorer и не удаляет файлы при этой ошибке.');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Helper: String;
  Code: Integer;
begin
  Result := '';
  NeedsRestart := False;
  try
    ExtractTemporaryFile('LifecycleBootstrap.exe');
    Helper := ExpandConstant('{tmp}\LifecycleBootstrap.exe');
    if not HelperRun(Helper, '--runtime', Code) then begin
      Result := LocalMessage('Install Microsoft .NET Desktop Runtime 10 (x64) from the official Microsoft page and retry: ',
        'Установите Microsoft .NET Desktop Runtime 10 (x64) с официальной страницы Microsoft и повторите: ') + DotNetUrl;
      exit;
    end;
    if not HelperRun(Helper, '--vc-runtime ' + Q(VcMin), Code) then begin
      Result := LocalMessage('Install the official Microsoft Visual C++ Redistributable (x64), version ',
        'Установите официальный Microsoft Visual C++ Redistributable (x64), версия ') + VcMin +
        LocalMessage(' or later, and retry: ', ' или новее, и повторите: ') + VcUrl;
      exit;
    end;
    if not HelperRun(Helper, '--prepare ' + Q(ExpandConstant('{app}')) + ' ' + Q(ProductVersion) + ' ' + Q(PayloadHash), Code) then begin
      if Code = 3 then Result := OwnershipError
      else if Code = 4 then Result := DotNetUrl
      else Result := BusyError;
    end;
  except
    Result := LocalMessage('The safety helper could not run. Setup was stopped before replacing any installed files.',
      'Не удалось запустить помощник безопасной установки. Setup остановлен до замены установленных файлов.');
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep = ssPostInstall then begin
    { Only migrate already-enabled exact owned values. Never add autorun. }
    if not HelperRun(ExpandConstant('{#Lifecycle}'), '--activate ' + Q(ExpandConstant('{app}')) + ' ' + Q(ProductVersion), Code) then
      SuppressibleMsgBox(LocalMessage('The new version was copied, but existing owned autostart migration could not be verified. Review autostart in Hub before restarting Windows.',
        'Новая версия скопирована, но перенос ранее включённого автозапуска не подтверждён. Проверьте автозапуск в Hub перед перезагрузкой Windows.'), mbError, MB_OK, IDOK);
  end;
end;

function InitializeUninstall: Boolean;
var
  Code: Integer;
begin
  { Refuse before any logged file deletion if helper cannot prove ownership,
    gracefully stop verified modules, verify guard restoration, and remove
    exact owned startup values only. Unrelated paths and settings untouched. }
  Result := HelperRun(ExpandConstant('{#Lifecycle}'), '--uninstall ' + Q(ExpandConstant('{app}')), Code);
  if not Result then begin
    if Code = 3 then SuppressibleMsgBox(OwnershipError, mbError, MB_OK, IDOK)
    else if Code = 7 then SuppressibleMsgBox(LocalMessage('Could not verify removal of installer-owned autostart values. Uninstall stopped.',
      'Не удалось подтвердить удаление автозапуска этой установки. Удаление остановлено.'), mbError, MB_OK, IDOK)
    else SuppressibleMsgBox(BusyError, mbError, MB_OK, IDOK);
  end;
end;
