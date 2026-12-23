; SPDX-License-Identifier: AGPL-3.0-only
#ifndef InputDir
  #define InputDir "..\artifacts\publish"
#endif
#ifndef AppVersion
  #define AppVersion "0.2.5"
#endif
#define AppExe "Endfield.CardGame.exe"
#define ProjectUrl "https://github.com/Dr-hydra/Endfield-Card-Game-Tool"

[Setup]
AppId=Dr-hydra.Endfield.CardGame
AppName=环带斗牌助手
AppVerName=环带斗牌助手 {#AppVersion}
SetupIconFile=..\src\Endfield.CardGame\Cards.ico
DisableDirPage=no
AllowNoIcons=yes
DisableProgramGroupPage=yes
ShowLanguageDialog=no
VersionInfoDescription=环带斗牌助手安装程序
AppVersion={#AppVersion}
AppPublisher=Dr-hydra
AppPublisherURL={#ProjectUrl}
AppSupportURL={#ProjectUrl}/issues
DefaultDirName={localappdata}\Programs\Endfield Card Game Tool
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts\installer
OutputBaseFilename=Endfield-Card-Game-Tool-{#AppVersion}-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}

[Languages]
#if FileExists("..\artifacts\ref\ChineseSimplified.isl")
Name: "chinesesimp"; MessagesFile: "..\artifacts\ref\ChineseSimplified.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; Flags: unchecked

[Files]
Source: "{#InputDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#InputDir}\Music\*.mp3"; DestDir: "{app}\Music"; Flags: ignoreversion
Source: "{#InputDir}\Soundboard\v????.mp3"; DestDir: "{app}\Soundboard"; Flags: ignoreversion
Source: "{#InputDir}\Models\hyperdou.onnx"; DestDir: "{app}\Models"; Flags: ignoreversion
Source: "{#InputDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#InputDir}\Endfield.CardGame.*.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#InputDir}\licenses\*.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#InputDir}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#InputDir}\THIRD-PARTY.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\环带斗牌助手"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\环带斗牌助手"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Code]
function HasDesktop10: Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(HKLM32,
    'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if (Pos('10.0.', Names[I]) = 1) and (Pos('-', Names[I]) = 0) then
      begin
        Result := True;
        Exit;
      end;
end;

function HasCppRuntime: Boolean;
begin
  Result := FileExists(ExpandConstant('{sys}\msvcp140.dll')) and
            FileExists(ExpandConstant('{sys}\msvcp140_1.dll')) and
            FileExists(ExpandConstant('{sys}\vcruntime140.dll')) and
            FileExists(ExpandConstant('{sys}\vcruntime140_1.dll'));
end;

procedure OfferDownload(const ComponentName, Address: String);
var
  Code: Integer;
begin
  if MsgBox('未检测到 ' + ComponentName + '。' + #13#10 +
    '安装助手后，可从微软官网下载并安装此组件。现在打开下载页吗？',
    mbConfirmation, MB_YESNO) = IDYES then
    ShellExec('open', Address, '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and not WizardSilent then begin
    if not HasDesktop10 then
      OfferDownload('.NET 10 Desktop Runtime x64', 'https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0');
    if not HasCppRuntime then
      OfferDownload('Microsoft Visual C++ x64 运行库', 'https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist');
  end;
end;
