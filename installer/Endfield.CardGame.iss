; SPDX-License-Identifier: AGPL-3.0-only
#ifndef InputDir
  #define InputDir "..\artifacts\publish"
#endif
#ifndef AppVersion
  #define AppVersion "0.2.6"
#endif
#define AppExe "Endfield.CardGame.exe"
#define ProjectUrl "https://github.com/Dr-hydra/Endfield-Card-Game-Tool"

[Setup]
AppId=Dr-hydra.Endfield.CardGame
AppName={cm:ToolName}
AppVerName={cm:ToolName} {#AppVersion}
SetupIconFile=..\src\Endfield.CardGame\Cards.ico
DisableDirPage=no
AllowNoIcons=yes
DisableProgramGroupPage=yes
ShowLanguageDialog=auto
VersionInfoDescription=Endfield Cards Setup
VersionInfoProductName=Endfield Cards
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

[CustomMessages]
english.ToolName=Endfield Cards
english.MissingComponent=Could not find %1.%nYou can install it from Microsoft after setup. Open the download page now?
english.CppRuntime=Microsoft Visual C++ x64 Runtime
english.MicrosoftLocale=en-us
#if FileExists("..\artifacts\ref\ChineseSimplified.isl")
chinesesimp.ToolName=环带斗牌助手
chinesesimp.MissingComponent=未检测到 %1。%n安装助手后，可从微软官网下载并安装此组件。现在打开下载页吗？
chinesesimp.CppRuntime=Microsoft Visual C++ x64 运行库
chinesesimp.MicrosoftLocale=zh-cn
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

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
Name: "{autoprograms}\{cm:ToolName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{cm:ToolName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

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
  if MsgBox(FmtMessage(CustomMessage('MissingComponent'), [ComponentName]),
    mbConfirmation, MB_YESNO) = IDYES then
    ShellExec('open', Address, '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and not WizardSilent then begin
    if not HasDesktop10 then
      OfferDownload('.NET 10 Desktop Runtime x64', 'https://dotnet.microsoft.com/' + CustomMessage('MicrosoftLocale') + '/download/dotnet/10.0');
    if not HasCppRuntime then
      OfferDownload(CustomMessage('CppRuntime'), 'https://learn.microsoft.com/' + CustomMessage('MicrosoftLocale') + '/cpp/windows/latest-supported-vc-redist');
  end;
end;
