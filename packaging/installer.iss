; The Windows setup program, built by package.sh with Version, Arch, Source, Output and Name defined.
; It installs for the current user only, so no administrator is needed and the app can still update itself.

[Setup]
AppId={{6F2C1E9A-3B47-4C8E-9D21-7A5E0B4F8C63}
AppName=Wallpaper Switcher
AppVersion={#Version}
AppPublisher=two4suited
AppPublisherURL=https://github.com/two4suited/Wallpaper.Switcher
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Wallpaper.Switcher
; A folder the user can't write to would stop self-update, so don't ask.
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed={#Arch}
ArchitecturesInstallIn64BitMode={#Arch}
CloseApplications=force
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\Wallpaper.App\Assets\app.ico
UninstallDisplayIcon={app}\WallpaperSwitcher.exe
OutputDir={#Output}
OutputBaseFilename={#Name}

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{userprograms}\Wallpaper Switcher"; Filename: "{app}\WallpaperSwitcher.exe"

[Run]
Filename: "{app}\WallpaperSwitcher.exe"; Description: "Start Wallpaper Switcher"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; What self-update may have left beside the app.
Type: files; Name: "{app}\WallpaperSwitcher.exe.update-old"
Type: filesandordirs; Name: "{app}\WallpaperSwitcher.exe.update-new"
Type: dirifempty; Name: "{app}"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValue = 'Wallpaper.Switcher';

// The app has no window to ask to close, and its file can't be deleted while it runs. Stops the installed copy
// only, and waits until its file is free: Inno tries each delete once.
procedure StopApp;
var
  Exe, Quoted, Command: String;
  Code, Attempt: Integer;
begin
  Exe := ExpandConstant('{app}\WallpaperSwitcher.exe');
  Quoted := Exe;
  StringChangeEx(Quoted, '''', '''''', True);
  Command := 'Get-Process WallpaperSwitcher -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq ''' + Quoted +
    ''' } | Stop-Process -Force -PassThru | Wait-Process -Timeout 10';
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), '-NoProfile -NonInteractive -Command "' + Command + '"',
    '', SW_HIDE, ewWaitUntilTerminated, Code);
  for Attempt := 1 to 20 do
  begin
    if not FileExists(Exe) or DeleteFile(Exe) then
      Break;
    Sleep(500);
  end;
end;

// Removes the start-at-login entry, unless it starts a copy somewhere else.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep <> usUninstall then
    Exit;
  StopApp;
  if RegQueryStringValue(HKEY_CURRENT_USER, RunKey, RunValue, Command) then
    if Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Command)) > 0 then
      RegDeleteValue(HKEY_CURRENT_USER, RunKey, RunValue);
end;
