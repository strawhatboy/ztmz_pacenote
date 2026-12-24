#ifndef Stage
  #error "Run build\package-avalonia-nativeaot.bat to stage the Windows application and default resources."
#endif
#define AppName "ZTMZ Pacenote Tool (Avalonia)"
#define ExeName "com.ztmz.PacenoteTool.exe"
#define AppVersion GetVersionNumbersString(Stage + "\app\" + ExeName)

[Setup]
SignTool=mssign $f
AppId={{2E11C291-3B92-4826-A9C7-46E456CA97AA}
AppName={#AppName}
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=ZTMZ Club
DefaultDirName={localappdata}\Programs\ZTMZ\PacenoteTool-Avalonia
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
WizardStyle=modern
SetupIconFile=..\src\ZTMZ.PacenoteTool.WpfGUI\Assets\app.ico
UninstallDisplayIcon={app}\{#ExeName}
OutputBaseFilename=ZTMZ-PacenoteTool-Avalonia-{#AppVersion}-win-x64-setup
Compression=lzma2/ultra64
SolidCompression=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl,customMessage.en.isl"; LicenseFile: "..\LICENSE"; InfoBeforeFile: "{#Stage}\app\eula.txt"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl,customMessage.cn.isl"; LicenseFile: "..\LICENSE"; InfoBeforeFile: "{#Stage}\app\eula-cn.txt"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Stage}\app\*"; Excludes: "\dashboards\car_damage\reference\damage_icon_source_sheet.png"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Stage}\data\*"; DestDir: "{code:GetDataRoot}"; Flags: onlyifdoesntexist uninsneveruninstall recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\ZTMZ.Launcher.exe"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\ZTMZ.Launcher.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ZTMZ.Launcher.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
function GetDataRoot(Param: String): String;
begin
  Result := GetEnv('ZTMZ_DATA_HOME');
  if Trim(Result) = '' then
    RegQueryStringValue(HKCU, 'Software\ZTMZ Next Generation Pacenote Tool', 'ZTMZHome', Result);
  if Trim(Result) = '' then
    Result := ExpandConstant('{userdocs}\My Games\ZTMZClub_nextgen');
end;
