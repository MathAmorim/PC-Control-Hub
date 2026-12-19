#ifndef AppVersion
  #define AppVersion "0.1.0-beta.1"
#endif

#define AppName "PC Control Hub"
#define AppPublisher "MathAmorim"
#define AppURL "https://github.com/MathAmorim/PC-Control-Hub"
#define AppExeName "PCControlHub.exe"
#define TelemetryServiceName "PCControlHubTelemetry"

[Setup]
AppId={{8F6E2A1B-4C3D-4E5F-9A1B-2C3D4E5F6A7B}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
DefaultDirName={autopf}\PCControlHub
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\artifacts
OutputBaseFilename=PCControlHub-Setup-v{#AppVersion}-win-x64
SetupIconFile=..\src\PCControlHub\app.ico
UninstallDisplayIcon={app}\{#AppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin

[Languages]
Name: "portuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Parameters: "--elevated-action InstallTelemetryService"; Flags: runhidden waituntilterminated
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(AppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runasoriginaluser
Filename: "{app}\{#AppExeName}"; Flags: nowait skipifnotsilent runasoriginaluser

[UninstallRun]
Filename: "sc.exe"; Parameters: "stop {#TelemetryServiceName}"; Flags: runhidden waituntilterminated; RunOnceId: "StopTelemetryService"
Filename: "sc.exe"; Parameters: "delete {#TelemetryServiceName}"; Flags: runhidden waituntilterminated; RunOnceId: "DeleteTelemetryService"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  Exec('sc.exe', 'stop {#TelemetryServiceName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(600);
end;
