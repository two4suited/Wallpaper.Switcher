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

[UninstallRun]
; The app has no window to ask to close, and its file can't be deleted while it runs.
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM WallpaperSwitcher.exe"; Flags: runhidden; RunOnceId: "StopApp"

[UninstallDelete]
; What self-update may have left beside the app.
Type: files; Name: "{app}\WallpaperSwitcher.exe.update-old"
Type: filesandordirs; Name: "{app}\WallpaperSwitcher.exe.update-new"
Type: dirifempty; Name: "{app}"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValue = 'Wallpaper.Switcher';

// Removes the start-at-login entry, unless it starts a copy somewhere else.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if (CurUninstallStep = usUninstall) and RegQueryStringValue(HKEY_CURRENT_USER, RunKey, RunValue, Command) then
    if Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Command)) > 0 then
      RegDeleteValue(HKEY_CURRENT_USER, RunKey, RunValue);
end;
