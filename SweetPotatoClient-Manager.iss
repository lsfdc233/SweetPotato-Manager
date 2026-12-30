; Inno 只负责安装向导。由 Velopack 管理每用户的安装、快捷方式、卸载及更新。
#ifndef VeloSetup
  #error Run build.ps1 to build the Velopack payload first.
#endif
[Setup]
AppName=神秘红薯管理器
AppVersion={#ManagerVersion}
AppPublisher=LiSFeDCo_
AppPublisherURL=https://www.lsfstudio.top
ArchitecturesAllowed=x64compatible
PrivilegesRequired=lowest
CreateAppDir=no
Uninstallable=no
DisableProgramGroupPage=yes
LicenseFile=LICENSE
SetupIconFile=icon.ico
WizardStyle=modern
Compression=none
OutputBaseFilename=SweetPotatoClient-Manager v{#ManagerVersion}

[Languages]
#if FileExists(AddBackslash(CompilerPath) + "Languages\ChineseSimplified.isl")
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

; LICENSE、NOTICE、ACKNOWLEDGEMENTS.md 和 licenses\* 由 build-installer.ps1 校验后随 VeloSetup 安装到 current。
[Files]
Source: "{#VeloSetup}"; DestName: "SPCM-Payload.exe"; Flags: dontcopy

[Run]
Filename: "{localappdata}\SPCM\神秘红薯管理器.exe"; Description: "{cm:LaunchProgram,神秘红薯管理器}"; Flags: nowait postinstall skipifsilent skipifdoesntexist

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  ExtractTemporaryFile('SPCM-Payload.exe');
  if not Exec(ExpandConstant('{tmp}\SPCM-Payload.exe'), '--silent', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Result := SysErrorMessage(Code)
  else if Code <> 0 then
    Result := Format('Velopack Setup failed (%d)', [Code]);
end;
