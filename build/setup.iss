#define MyAppName "ZTMZ Next Generation Pacenote Tool"
#ifndef MyAppPublishRoot
  #define MyAppPublishRoot "target\publish\ZTMZ.PacenoteTool.WpfGUI\release_win-x64"
#endif
#define MyAppPublishPath AddBackslash(SourcePath) + MyAppPublishRoot + "\ZTMZ.PacenoteTool.WpfGUI.exe"
#if !FileExists(AddBackslash(SourcePath) + MyAppPublishRoot + "\Assets\Games\wrc9.jpg") || !FileExists(AddBackslash(SourcePath) + MyAppPublishRoot + "\games\WRC9Bridge\Wrc9Bridge.dll") || !FileExists(AddBackslash(SourcePath) + MyAppPublishRoot + "\games\WRC9Bridge\Wrc9BridgeInject.exe")
  #error "WRC9 provider payload is missing. Run the release build and payload verification first."
#endif
#if !FileExists(MyAppPublishPath)
  #error "Published WPF executable was not found. Run build\publish.bat before packaging."
#endif
#define MyAppMonacoIndexPath AddBackslash(SourcePath) + MyAppPublishRoot + "\Assets\Monaco\index.html"
#if !FileExists(MyAppMonacoIndexPath)
  #error "Published Monaco editor assets were not found. Run build\publish.bat before packaging."
#endif
#define MyAppPacenoteIconManifestPath AddBackslash(SourcePath) + MyAppPublishRoot + "\Assets\PacenoteIcons\v1\manifest.json"
#if !FileExists(MyAppPacenoteIconManifestPath)
  #error "Published pacenote icon assets were not found. Run build\publish.bat before packaging."
#endif
#define MyAppVersion GetVersionNumbersString(MyAppPublishPath)
#if !FileExists(AddBackslash(SourcePath) + MyAppPublishRoot + "\Assets\Games\wrcg.jpg") || !FileExists(AddBackslash(SourcePath) + MyAppPublishRoot + "\games\WRCGBridge\WrcGenerationsBridge.dll") || !FileExists(AddBackslash(SourcePath) + MyAppPublishRoot + "\games\WRCGBridge\WrcGenerationsBridgeInject.exe")
  #error "Published WRCG image or bridge is missing. Run build\publish.bat before packaging."
#endif
#define MyAppNativeDashboardPath AddBackslash(SourcePath) + MyAppPublishRoot + "\native-dashboard\win-x64\ztmz_dashboard_overlay.dll"
#if !FileExists(MyAppNativeDashboardPath)
  #error "Published native dashboard DLL is missing. Run build\publish.bat before packaging."
#endif
#define MyAppNativeFontPath AddBackslash(SourcePath) + MyAppPublishRoot + "\fonts\"
#define MyAppNativeX86Path AddBackslash(SourcePath) + MyAppPublishRoot + "\native-dashboard\win-x86\"
#if !FileExists(MyAppNativeX86Path + "ztmz_dashboard_overlay.dll") || !FileExists(MyAppNativeX86Path + "ztmz_dashboard_injector.exe")
  #error "Published x86 native dashboard DLL/injector is missing. Run build\publish.bat."
#endif
#if !FileExists(MyAppNativeFontPath + "WRCCleanRoman.ttf") || !FileExists(MyAppNativeFontPath + "WRCCleanBold.ttf")
  #error "Published native dashboard fonts are missing. Run build\publish.bat before packaging."
#endif
#ifndef MyAppReleaseSuffix
  #define MyAppReleaseSuffix "-rc31"
#endif
#define MyAppPublisher "ZTMZ Club"
#define MyAppURL "https://gitee.com/ztmz/ztmz_pacenote"
#define MyAppExeName "ZTMZ.PacenoteTool.WpfGUI.exe"
#define MyLauncherExeName "ZTMZ.Launcher.exe"
#if !FileExists(AddBackslash(SourcePath) + MyAppPublishRoot + "\ZTMZ.Launcher.exe") || !FileExists(AddBackslash(SourcePath) + MyAppPublishRoot + "\ZTMZ.startup.json")
  #error "Native startup launcher/manifest is missing. Run build\publish.bat."
#endif
#define FolderName "ZTMZClub_nextgen"
#ifndef MyAppDisplayName
  #define MyAppDisplayName MyAppName
#endif
#ifndef MyAppId
  #define MyAppId "{{9EF39FA9-58C6-40E7-B957-75EAC73369E7}"
#endif
#ifndef MyAppInstallFolder
  #define MyAppInstallFolder "ztmzclub_pacenotetool_nextgen"
#endif
#ifndef MyAppInstallDirValueName
  #define MyAppInstallDirValueName "InstallDir"
#endif

[Components]
Name: "ztmz_ngptool"; Description: "ZTMZ Next Generation Pacenote Tool"; Types: full compact custom; Flags: fixed

; selectable components
Name: "webview2"; Description: "Microsoft Edge WebView2 Runtime"; Types: full custom; ExtraDiskSpaceRequired: 50000000

[Code]
type
  TDotNetRuntimes = record
    Desktop, AspNetCore, Core: Int64;
  end;

var
  DownloadPage: TDownloadWizardPage;
  DirPage: TInputDirWizardPage;
  HiddenPage: TInputDirWizardPage;
  HiddenPage2: TInputDirWizardPage;

#include "installer_paths.iss"

procedure AppendDirBrowseClick(Sender: TObject);
begin
  HiddenPage.Values[0] := DirPage.Values[0];
  HiddenPage.Buttons[0].OnClick(HiddenPage.Buttons[0]);
  DirPage.Values[0] := HiddenPage.Values[0];
end;
procedure AppendDirBrowseClick2(Sender: TObject);
begin
  HiddenPage2.Values[0] := DirPage.Values[1];
  HiddenPage2.Buttons[0].OnClick(HiddenPage2.Buttons[0]);
  DirPage.Values[1] := HiddenPage2.Values[0];
end;

function SkipPage(Sender: TWizardPage): Boolean;
begin
  Result := True;
end;



function IsChinaStandardTime: Boolean;
var
  TimeZoneKeyName: String;
begin
  Result := RegQueryStringValue(HKEY_LOCAL_MACHINE,
    'SYSTEM\CurrentControlSet\Control\TimeZoneInformation',
    'TimeZoneKeyName', TimeZoneKeyName) and
    (CompareText(TimeZoneKeyName, 'China Standard Time') = 0);
end;

function GetDotNetDesktopRuntimeDownloadUrl: String;
begin
  if IsChinaStandardTime then
  begin
    Log('Using the Gitee .NET Desktop Runtime mirror for China Standard Time.');
    Result := 'https://gitee.com/ztmz/dotnet-runtimes/releases/download/desktop-10.0.10/windowsdesktop-runtime-10.0.10-win-x64.exe';
  end
  else
  begin
    Log('Using the Microsoft .NET Desktop Runtime download.');
    Result := 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe';
  end;
end;

function GetAspNetCoreRuntimeDownloadUrl: String;
begin
  if IsChinaStandardTime then
  begin
    Log('Using the Gitee ASP.NET Core Runtime mirror for China Standard Time.');
    Result := 'https://gitee.com/ztmz/dotnet-runtimes/releases/download/aspnet-core10.0.10/aspnetcore-runtime-10.0.10-win-x64.exe';
  end
  else
  begin
    Log('Using the Microsoft ASP.NET Core Runtime download.');
    Result := 'https://aka.ms/dotnet/10.0/aspnetcore-runtime-win-x64.exe';
  end;
end;

function LatestRuntimeVersion(const RuntimeName: String; const Output: TExecOutput): Int64;
var
  I: Integer;
  Prefix, Line, Version: String;
  Packed: Int64;
begin
  Result := 0;
  Prefix := RuntimeName + ' ';
  for I := 0 to GetArrayLength(Output.StdOut) - 1 do
  begin
    Line := Output.StdOut[I];
    if Pos(Prefix, Line) = 1 then
    begin
      Delete(Line, 1, Length(Prefix));
      Version := Copy(Line, 1, Pos(' ', Line) - 1);
      if (Pos('10.0.', Version) = 1) and StrToVersion(Version, Packed) and (Packed > Result) then
        Result := Packed;
    end;
  end;
end;

function ParseDotNetRuntimes(const Output: TExecOutput; ExitCode: Integer): TDotNetRuntimes;
begin
  Result.Desktop := 0;
  Result.AspNetCore := 0;
  Result.Core := 0;
  if (ExitCode <> 0) or Output.Error then Exit;
  Result.Desktop := LatestRuntimeVersion('Microsoft.WindowsDesktop.App', Output);
  Result.AspNetCore := LatestRuntimeVersion('Microsoft.AspNetCore.App', Output);
  Result.Core := LatestRuntimeVersion('Microsoft.NETCore.App', Output);
end;

function NeedsCoreRuntime(const Runtimes: TDotNetRuntimes): Boolean;
begin
  { Shared frameworks can require a newer base patch than the application itself. }
  Result := (Runtimes.Core = 0) or (Runtimes.Core < Runtimes.Desktop) or
    (Runtimes.Core < Runtimes.AspNetCore);
end;

function RuntimeVersionText(Packed: Int64): String;
begin
  if Packed = 0 then Result := '-'
  else
  begin
    { VersionToStr adds a fourth component that dotnet --list-runtimes omits. }
    Result := VersionToStr(Packed);
    Delete(Result, Length(Result) - 1, 2);
  end;
end;

function RuntimeSummary(const Runtimes: TDotNetRuntimes): String;
begin
  Result := 'Microsoft.NETCore.App ' + RuntimeVersionText(Runtimes.Core) + #13#10 +
    'Microsoft.WindowsDesktop.App ' + RuntimeVersionText(Runtimes.Desktop) + #13#10 +
    'Microsoft.AspNetCore.App ' + RuntimeVersionText(Runtimes.AspNetCore);
end;

function ReadDotNetRuntimes: TDotNetRuntimes;
var
  Root, Host: String;
  ExitCode: Integer;
  Output: TExecOutput;
begin
  { Match the launcher's host search. PATH may resolve an unrelated x86 SDK. }
  Root := GetEnv('DOTNET_ROOT_X64');
  if Root = '' then Root := GetEnv('DOTNET_ROOT');
  if Root = '' then
    RegQueryStringValue(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Root);
  if Root = '' then Root := ExpandConstant('{commonpf64}\dotnet');
  Host := AddBackslash(Root) + 'dotnet.exe';
  if not FileExists(Host) or not ExecAndCaptureOutput(Host, '--list-runtimes', '', SW_HIDE,
    ewWaitUntilTerminated, ExitCode, Output) then ExitCode := -1;
  Result := ParseDotNetRuntimes(Output, ExitCode);
  Log(Host + ': ' + RuntimeSummary(Result));
end;

function HasWebView2Version(RootKey: Integer): Boolean;
var
  Version: String;
  Packed: Int64;
begin
  Result := RegQueryStringValue(RootKey,
    'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version)
    and StrToVersion(Version, Packed) and (Packed > 0);
end;

function IsWebView2Installed(): Boolean;
begin
  Result := HasWebView2Version(HKLM32) or HasWebView2Version(HKCU);
end;

function OnDownloadProgress(const Url, Filename: String; const Progress, ProgressMax: Int64): Boolean;
begin
  if ProgressMax <> 0 then
    Log(Format('  %d of %d bytes done.', [Progress, ProgressMax]))
  else
    Log(Format('  %d bytes done.', [Progress]));
  Result := True;
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'InstallDir', DirPage.Values[0]);
  SetPreviousData(PreviousDataKey, 'ZTMZHome', DirPage.Values[1]);
end;

function GetInstallDir(const Param: String): String;
begin
  Result := DirPage.Values[0];
end;

function GetZTMZHome(const Param: String): String;
begin
  Result := DirPage.Values[1];
end;

procedure ProjectLinkLabelOnClick(Sender: TObject; const Link: string; LinkType: TSysLinkType);
var
  ErrorCode: Integer;
begin
  ShellExecAsOriginalUser('open', 'http://gitee.com/ztmz', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
end;

{ The Main Function }
procedure InitializeWizard;
var
  ProjectLinkLabel: TNewLinkLabel;
  ConfiguredInstallDir: String;
  ConfiguredDataHome: String;
begin
  { the link label at bottom left}
  ProjectLinkLabel := TNewLinkLabel.Create(WizardForm);
  ProjectLinkLabel.Parent := WizardForm;
  ProjectLinkLabel.Caption := '<a href="http://gitee.com/ztmz">ZTMZ Club</a>';
  ProjectLinkLabel.Left := ScaleX(16);
  ProjectLinkLabel.Top :=
    WizardForm.BackButton.Top +
    (WizardForm.BackButton.Height div 2) -
    (ProjectLinkLabel.Height div 2);
  ProjectLinkLabel.Anchors := [akLeft, akBottom];
  ProjectLinkLabel.OnLinkClick := @ProjectLinkLabelOnClick;

  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), SetupMessage(msgPreparingDesc), @OnDownloadProgress);

  DirPage := CreateInputDirPage(
  wpSelectDir, SetupMessage(msgWizardSelectDir), '', ExpandConstant('{cm:SelectInstallTarget}'), False, '');

  DirPage.Add(ExpandConstant('{cm:ZTMZInstallFolder}'));
  DirPage.Add(ExpandConstant('{cm:ZTMZFolder}'));

  { GetPreviousData reads Inno's uninstall data, not our application registry key. }
  ConfiguredInstallDir := '';
  RegQueryStringValue(HKEY_CURRENT_USER, 'Software\{#MyAppName}',
    '{#MyAppInstallDirValueName}', ConfiguredInstallDir);
  DirPage.Values[0] := ResolveInstallDirectory(
    ExpandConstant('{param:DIR|}'), ConfiguredInstallDir,
    GetPreviousData('InstallDir', ''), WizardDirValue);
  { Keep Inno's app directory, Ready page and uninstaller beside the program. }
  WizardForm.DirEdit.Text := DirPage.Values[0];
  Log('Selected ZTMZ installation directory: ' + DirPage.Values[0]);
  { The application may have moved its data folder since the last installation. }
  ConfiguredDataHome := '';
  RegQueryStringValue(HKEY_CURRENT_USER, 'Software\{#MyAppName}', 'ZTMZHome', ConfiguredDataHome);
  if Trim(ConfiguredDataHome) <> '' then
    DirPage.Values[1] := ConfiguredDataHome
  else
  begin
    try
      DirPage.Values[1] := GetPreviousData('ZTMZHome', ExpandConstant('{userdocs}\My Games\{#FolderName}'));
    except
      { Fall back if the user's Documents folder cannot be resolved. }
      DirPage.Values[1] := GetPreviousData('ZTMZHome', ExpandConstant('{autoappdata}\{#FolderName}'));
    end;
  end;

  DirPage.Buttons[0].OnClick := @AppendDirBrowseClick;
  DirPage.Buttons[1].OnClick := @AppendDirBrowseClick2;

  HiddenPage := CreateInputDirPage(
    wpSelectDir, SetupMessage(msgWizardSelectDir), '', '', True, ExpandConstant('{cm:ZTMZInstallFolder}'));
  HiddenPage.Add('');
  HiddenPage.OnShouldSkipPage := @SkipPage;

  HiddenPage2 := CreateInputDirPage(
    wpSelectDir, SetupMessage(msgWizardSelectDir), '', '', True, ExpandConstant('{cm:ZTMZFolder}'));
  HiddenPage2.Add('');
  HiddenPage2.OnShouldSkipPage := @SkipPage;
end;

function AcquirePrerequisite(const FileName, Url: String): Boolean;
var
  Attempt: Integer;
  ErrorMessage, LocalFile: String;
begin
  Result := True;
  LocalFile := ExpandConstant('{tmp}\') + FileName;
  if FileExists(LocalFile) then Exit;
  repeat
    for Attempt := 1 to 3 do
    begin
      DownloadPage.Clear;
      DownloadPage.Add(Url, FileName, '');
      try
        Log(Format('Downloading %s (attempt %d/3): %s', [FileName, Attempt, Url]));
        DownloadPage.Download;
        Exit;
      except
        ErrorMessage := GetExceptionMessage;
        DeleteFile(LocalFile);
        if DownloadPage.AbortedByUser then
        begin
          Result := False;
          Exit;
        end;
        Log(ErrorMessage);
      end;
      if Attempt < 3 then Sleep(Attempt * 1000);
    end;
    if WizardSilent then RaiseException(ErrorMessage);
  until SuppressibleMsgBox(FmtMessage(CustomMessage('RetryRuntimeDownload'), [FileName, ErrorMessage]),
    mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY;
  Result := False;
end;

function InstallPrerequisite(const FileName, Parameters, Url: String): Boolean;
var
  ExitCode: Integer;
  LocalFile: String;
begin
  Result := AcquirePrerequisite(FileName, Url);
  if not Result then Exit;
  LocalFile := ExpandConstant('{tmp}\') + FileName;
  if not Exec(LocalFile, Parameters, '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
  begin
    DeleteFile(LocalFile);
    RaiseException(FileName + ': ' + SysErrorMessage(ExitCode));
  end;
  if (ExitCode <> 0) and (ExitCode <> 3010) then
    RaiseException(Format('%s (%d): %s', [FileName, ExitCode, SysErrorMessage(ExitCode)]));
end;

function EnsureDotNetRuntimes: Boolean;
var
  Runtimes: TDotNetRuntimes;
begin
  Result := False;
  Runtimes := ReadDotNetRuntimes;
  if Runtimes.Desktop = 0 then
  begin
    if not InstallPrerequisite('dotnet-desktop-10.exe', '/install /passive /norestart',
      GetDotNetDesktopRuntimeDownloadUrl) then Exit;
    Runtimes := ReadDotNetRuntimes;
  end;
  if Runtimes.AspNetCore = 0 then
  begin
    if not InstallPrerequisite('dotnet-aspnetcore-10.exe', '/install /passive /norestart',
      GetAspNetCoreRuntimeDownloadUrl) then Exit;
    Runtimes := ReadDotNetRuntimes;
  end;
  if (Runtimes.Desktop > 0) and (Runtimes.AspNetCore > 0) and NeedsCoreRuntime(Runtimes) then
  begin
    if not InstallPrerequisite('dotnet-runtime-10.exe', '/install /passive /norestart',
      'https://aka.ms/dotnet/10.0/dotnet-runtime-win-x64.exe') then Exit;
    Runtimes := ReadDotNetRuntimes;
  end;
  if (Runtimes.Desktop = 0) or (Runtimes.AspNetCore = 0) or NeedsCoreRuntime(Runtimes) then
    RaiseException(FmtMessage(CustomMessage('IncompatibleDotNetRuntimes'), [RuntimeSummary(Runtimes)]));
  Result := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  WizardForm.DirEdit.Text := DirPage.Values[0];
  Result := True;
  if CurPageID <> wpReady then Exit;
  DownloadPage.Show;
  try
    try
      Result := EnsureDotNetRuntimes;
      if not Result then Exit;
      if WizardIsComponentSelected('webview2') and not IsWebView2Installed() then
        Result := InstallPrerequisite('MicrosoftEdgeWebview2Setup.exe', '/silent /install',
          'https://go.microsoft.com/fwlink/p/?LinkId=2124703');
    except
      Result := False;
      if not DownloadPage.AbortedByUser and (GetExceptionMessage <> '') then
        SuppressibleMsgBox(GetExceptionMessage, mbCriticalError, MB_OK, IDOK);
    end;
  finally
    DownloadPage.Hide;
  end;
end;

[Setup]
; Release signing is configured by package_signed.bat through guarded sign_local.bat.
; Never place PFX passwords in Inno commands or bypass build/release-signing.json.

; NOTE: The value of AppId uniquely identifies this application. Do not use the same AppId value in installers for other applications.
; (To generate a new GUID, click Tools | Generate GUID inside the IDE.)
AppId={#MyAppId}
AppName={#MyAppDisplayName}
AppVersion={#MyAppVersion}
; .NET 10 does not support Windows 7 or Windows 8.1.
MinVersion=10.0
ArchitecturesAllowed=x64compatible
;AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\{#MyAppInstallFolder}
DisableProgramGroupPage=yes
; Uncomment the following line to run in non administrative install mode (install for current user only.)
PrivilegesRequired=lowest
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
VersionInfoVersion={#MyAppVersion}
;PrivilegesRequired=lowest
UninstallDisplayIcon={code:GetInstallDir}\{#MyAppExeName}
WizardSmallImageFile=wizard_small_image.bmp

; use custom dir page
DisableDirPage=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl,customMessage.en.isl"; LicenseFile:"..\LICENSE"; InfoBeforeFile:"..\src\ZTMZ.PacenoteTool.WpfGUI\eula.txt";
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl,customMessage.cn.isl"; LicenseFile:"..\LICENSE"; InfoBeforeFile:"..\src\ZTMZ.PacenoteTool.WpfGUI\eula-cn.txt";

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}";

[InstallDelete]
Type: files; Name: "{code:GetZTMZHome}\config.json";
; Refresh bundled Serena without deleting legacy Xiaoyi or changing its saved selection.
Type: filesandordirs; Name: "{code:GetZTMZHome}\codrivers\Serena-Mandarin-review";

[Files]
; No json file!
; Source: "target\publish\ZTMZ.PacenoteTool.WpfGUI\release_win-x64\*.json"; Excludes:"config.json,userconfig.json,*.deps.json,*.runtimeconfig.json"; DestDir: "{code:GetZTMZHome}"; Flags: ignoreversion
; Source: "target\publish\ZTMZ.PacenoteTool.WpfGUI\release_win-x64\*.csv"; DestDir: "{code:GetZTMZHome}"; Flags: ignoreversion
Source: "{#MyAppPublishRoot}\codrivers\*"; DestDir: "{code:GetZTMZHome}\codrivers"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\profiles\*"; Excludes: "default\Assetto Corsa Rally\*"; DestDir: "{code:GetZTMZHome}\profiles"; Flags: ignoreversion recursesubdirs createallsubdirs skipifsourcedoesntexist
Source: "{#MyAppPublishRoot}\lang\*"; DestDir: "{code:GetZTMZHome}\lang"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\games\*"; Excludes:"*.json,dashboards\*"; DestDir: "{code:GetInstallDir}\games"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\games\lang\*.json"; DestDir: "{code:GetInstallDir}\games\lang"; Flags: ignoreversion recursesubdirs createallsubdirs
; BeamNG's optional bridge is packaged from these files at runtime, so its JSON
; manifest and input-action definition must remain beside the provider DLL.
Source: "{#MyAppPublishRoot}\games\BeamNGMod\*.json"; DestDir: "{code:GetInstallDir}\games\BeamNGMod"; Flags: ignoreversion recursesubdirs createallsubdirs
; ACR's experimental bridge is explicitly enabled by the user at runtime.
Source: "{#MyAppPublishRoot}\games\ACRExperimentalBridge\*.json"; DestDir: "{code:GetInstallDir}\games\ACRExperimentalBridge"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\games\*.json"; Excludes:"*.deps.json"; DestDir: "{code:GetZTMZHome}\games"; Flags: ignoreversion recursesubdirs createallsubdirs
; Source: "target\publish\ZTMZ.PacenoteTool.WpfGUI\release_win-x64\runtimes\*"; DestDir: "{code:GetInstallDir}\runtimes"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\dashboards\*"; DestDir: "{code:GetZTMZHome}\dashboards"; Flags: ignoreversion recursesubdirs createallsubdirs
; WebDashboardServer serves its static client and fonts beside the installed executable.
Source: "{#MyAppPublishRoot}\wwwroot\*"; DestDir: "{code:GetInstallDir}\wwwroot"; Flags: ignoreversion recursesubdirs createallsubdirs
; Third-party satellite resource DLLs are intentionally omitted (English fallback).
; WebView2Loader.dll is already included at the application root by setup_normal.iss.
Source: "{#MyAppPublishRoot}\ThirdPartyNotices\*"; DestDir: "{code:GetInstallDir}\ThirdPartyNotices"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\fonts\*"; DestDir: "{code:GetInstallDir}\fonts"; Flags: ignoreversion recursesubdirs createallsubdirs
; The in-game renderer reuses the shared fonts above.
Source: "{#MyAppPublishRoot}\native-dashboard\win-x64\ztmz_dashboard_overlay.dll"; DestDir: "{code:GetInstallDir}\native-dashboard\win-x64"; Flags: ignoreversion
Source: "{#MyAppPublishRoot}\native-dashboard\win-x64\licenses\volk.txt"; DestDir: "{code:GetInstallDir}\native-dashboard\win-x64\licenses"; Flags: ignoreversion
Source: "{#MyAppPublishRoot}\native-dashboard\win-x86\ztmz_dashboard_overlay.dll"; DestDir: "{code:GetInstallDir}\native-dashboard\win-x86"; Flags: ignoreversion
Source: "{#MyAppPublishRoot}\native-dashboard\win-x86\ztmz_dashboard_injector.exe"; DestDir: "{code:GetInstallDir}\native-dashboard\win-x86"; Flags: ignoreversion
Source: "{#MyAppPublishRoot}\native-dashboard\win-x86\licenses\volk.txt"; DestDir: "{code:GetInstallDir}\native-dashboard\win-x86\licenses"; Flags: ignoreversion
; Native overlays resolve fonts from the separately configured data directory.
Source: "{#MyAppPublishRoot}\fonts\*"; DestDir: "{code:GetZTMZHome}\fonts"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\x64\*"; DestDir: "{code:GetInstallDir}\x64"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\x86\*"; DestDir: "{code:GetInstallDir}\x86"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\Assets\ztmz_ngptool_3.0_help.png"; DestDir: "{code:GetInstallDir}\Assets"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\Assets\Games\*"; DestDir: "{code:GetInstallDir}\Assets\Games"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\Assets\Monaco\*"; DestDir: "{code:GetInstallDir}\Assets\Monaco"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MyAppPublishRoot}\Assets\PacenoteIcons\*"; DestDir: "{code:GetInstallDir}\Assets\PacenoteIcons"; Flags: ignoreversion recursesubdirs createallsubdirs
; db files
Source: "..\src\ZTMZ.PacenoteTool.Base\*.zdb"; DestDir: "{code:GetZTMZHome}"; Flags: ignoreversion
Source: "..\src\ZTMZ.PacenoteTool.RBR\*.zdb"; DestDir: "{code:GetZTMZHome}\games"; Flags: ignoreversion
; NOTE: Don't use "Flags: ignoreversion" on any shared system files

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{code:GetInstallDir}\{#MyLauncherExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{code:GetInstallDir}\{#MyLauncherExeName}"; Tasks: desktopicon

[Run]
Filename: "{code:GetInstallDir}\{#MyLauncherExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Registry]
Root: HKCU; Subkey: "Software\{#MyAppName}"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\{#MyAppName}"; ValueType: string; ValueName: "{#MyAppInstallDirValueName}"; ValueData: "{code:GetInstallDir}"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\{#MyAppName}"; ValueType: string; ValueName: "ZTMZHome"; ValueData: "{code:GetZTMZHome}"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\{#MyAppName}"; ValueType: string; ValueName: "AppVersion"; ValueData: "{#MyAppVersion}"; Flags: uninsdeletevalue
