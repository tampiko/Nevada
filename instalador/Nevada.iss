; Instalador de Nevada (Inno Setup 6) — https://jrsoftware.org/isinfo.php
; Lo compila crear-instalador.bat; el resultado queda en instalador\salida\

#define AppName "Nevada"
; La versión se toma del propio Nevada.exe (la define <Version> en Nevada.csproj o el tag en GitHub)
#define AppVersion GetVersionNumbersString(AddBackslash(SourcePath) + "..\publicado\Nevada.exe")
#define AppExe "Nevada.exe"

[Setup]
AppId={{6C1E7A52-3B8D-4F0A-9E61-5A2D8C4B7F10}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Juan Manuel
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Se instala solo para el usuario actual: no pide permisos de administrador
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=salida
OutputBaseFilename=Nevada-Setup-{#AppVersion}
SetupIconFile=..\assets\nevada.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Si Nevada está abierta, el instalador pide cerrarla
AppMutex=Nevada.SnowOverlay.SingleInstance
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "Crear acceso directo en el escritorio"; GroupDescription: "Accesos directos:"
Name: "startup"; Description: "Iniciar Nevada al encender Windows"; GroupDescription: "Opciones:"

[Files]
Source: "..\publicado\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\Desinstalar {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Mismo valor que usa la opción "Iniciar con Windows" del menú; se borra al desinstalar
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Nevada"; ValueData: """{app}\{#AppExe}"""; Tasks: startup; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Nevada"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "Abrir Nevada ahora"; Flags: nowait postinstall skipifsilent
; En una actualización automática (modo silencioso) vuelve a abrir Nevada sola
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: WizardSilent

[UninstallDelete]
Type: filesandordirs; Name: "{userappdata}\Nevada"
