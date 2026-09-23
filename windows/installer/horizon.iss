; Horizon installer.
;
; Built by build.ps1, which publishes the app first and passes the folder in
; as /DPayload. The app is published self-contained, so the installer does not
; have to check for a .NET runtime or send anyone to a download page.
;
; The Shortcuts page is the point of having an installer at all: it asks
; whether to put Horizon in the Start menu and on the Desktop rather than
; deciding for the user. The same two shortcuts can be turned on and off later
; from Settings, and both places agree because the presence of the .lnk is the
; setting in each.

#define AppName "Horizon"
#define AppVersion "0.1.0"
#define AppPublisher "Bartosz Milewski"
#define AppExe "Horizon.exe"

#ifndef Payload
  #error Pass the published folder in with /DPayload=<path>
#endif

[Setup]
AppId={{8E4F1A62-3C77-4B0E-9E1D-6B2A5F0C9D41}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
OutputBaseFilename=Horizon-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Artwork generated from the shared tokens by tools/make_installer_art.py, one
; file per DPI scale Inno might draw at.
SetupIconFile=..\Horizon\horizon.ico
WizardImageFile=art\wizard-164x314.bmp,art\wizard-192x386.bmp,art\wizard-246x459.bmp,art\wizard-328x628.bmp
WizardSmallImageFile=art\badge-55x55.bmp,art\badge-64x68.bmp,art\badge-92x97.bmp,art\badge-110x106.bmp,art\badge-138x140.bmp
WizardImageStretch=yes
; Modern style hides the welcome page by default, and with it the tall panel
; and the two sentences that say what Horizon is.
DisableWelcomePage=no
AppComments=A weather card for the desktop
AppReadmeFile=https://github.com/bartoszmilewski-engineeringsupport/horizon
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Per-user by default, so no elevation prompt for a weather widget; the user
; can still choose to install for everyone.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
; The default wizard says "Welcome to the Horizon Setup Wizard" and then very
; little. Two sentences about what the thing actually is are worth more.
WelcomeLabel1=%nHorizon
WelcomeLabel2=A weather card for the desktop: a sky that turns with the real sun, and a seven-day forecast one click away.%n%nSetup will install Horizon on your computer. It runs from the tray - left click shows the card, right click opens the menu.
FinishedHeadingLabel=Horizon is installed
FinishedLabelNoIcons=The card lives in the tray. Left click the icon to show or hide it, right click it for the forecast, settings and Quit.
FinishedLabel=The card lives in the tray. Left click the icon to show or hide it, right click it for the forecast, settings and Quit.

[Tasks]
Name: "startmenuicon"; Description: "Add Horizon to the &Start menu"; GroupDescription: "Shortcuts:"
Name: "desktopicon"; Description: "Put a shortcut on the &Desktop"; GroupDescription: "Shortcuts:"
Name: "autostart"; Description: "Start Horizon when I sign in"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "A weather card for the desktop"; Tasks: startmenuicon
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "A weather card for the desktop"; Tasks: desktopicon

[Registry]
; The same value Settings writes, and with the same --tray argument, so the two
; cannot disagree about what "start with the system" means.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Horizon"; ValueData: """{app}\{#AppExe}"" --tray"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start Horizon now"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; The card writes nothing outside %APPDATA%\Horizon, and that is the user's
; settings and saved places - left alone on uninstall, as config usually is.
Type: dirifempty; Name: "{app}"
