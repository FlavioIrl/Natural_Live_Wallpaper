[Setup]
AppId=NaturalLifeWallpaper
AppName=Natural Life Wallpaper
AppVersion={#BetaVersion}
DefaultDirName={localappdata}\Programs\Natural Life Wallpaper
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir=..\bin\installer
OutputBaseFilename=NaturalLifeWallpaper-{#BetaVersion}-win-x64
SetupIconFile=..\Assets\montanha.ico
UninstallDisplayIcon={app}\NaturalLifeWallpaper.exe
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
AppMutex=NaturalLifeWallpaper.SingleInstance
CloseApplications=no

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Messages]
SetupAppRunningError=O Natural Life Wallpaper está aberto. Clique com o botão direito no ícone da montanha na bandeja, escolha Sair e tente novamente.
UninstallAppRunningError=Para desinstalar, escolha Sair no ícone da montanha na bandeja e tente novamente.

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Natural Life Wallpaper"; Filename: "{app}\NaturalLifeWallpaper.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\NaturalLifeWallpaper.exe"; Description: "Abrir Natural Life Wallpaper"; Flags: nowait postinstall skipifsilent
