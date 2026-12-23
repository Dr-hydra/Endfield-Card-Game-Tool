; SPDX-License-Identifier: AGPL-3.0-only
#ifndef InputDir
  #define InputDir "..\artifacts\publish"
#endif
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#define AppExe "Endfield.CardGame.exe"
#define ProjectUrl "https://github.com/Dr-hydra/Endfield-Card-Game-Tool"

[Setup]
AppId=Dr-hydra.Endfield.CardGame
AppName=Endfield Card Game Tool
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

[Files]
Source: "{#InputDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#InputDir}\Models\*"; DestDir: "{app}\Models"; Flags: ignoreversion recursesubdirs
Source: "{#InputDir}\*"; Excludes: "\Models\*,\{#AppExe},*.pdb,*.lib"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Endfield Card Game Tool"; Filename: "{app}\{#AppExe}"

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

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if (CurStep = ssPostInstall) and not WizardSilent and not HasDesktop10 then
    if MsgBox('The app requires .NET 10 Desktop Runtime (x64). Setup did not detect it. ' +
      'Open the Microsoft download page?', mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/10.0',
        '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;
