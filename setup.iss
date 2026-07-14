; 藏宝鼠安装包脚本
; Inno Setup 6

#define MyAppName "藏宝鼠"
#define MyAppNameEn "TreasureMouse"
#define MyAppVersion "2.30"
#define MyAppPublisher "洛克斯个人开发"
#define MyAppExeName "TreasureMouse.exe"

[Setup]
AppId={{A1B2C3D4-E5F6-7890-ABCD-EF1234567890}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=
OutputDir=installer
OutputBaseFilename=藏宝鼠_Setup_v2.30
SetupIconFile=src\DesktopStorageManager\Resources\app.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
UninstallDisplayIcon={app}\Resources\app.ico
ArchitecturesInstallIn64BitMode=x64compatible

; 安装界面语言
[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式(&D)"; GroupDescription: "附加选项:"
Name: "quicklaunchicon"; Description: "创建快速启动栏快捷方式(&Q)"; GroupDescription: "附加选项:"; Flags: unchecked

[Files]
; 发布目录全部文件：主程序 exe、托管程序集 dll、.NET 运行时、配置文件、Resources 子目录等。
; 注意：框架依赖模式下 TreasureMouse.exe 只是原生启动壳，必须同目录存在 TreasureMouse.dll 才能运行；
; 之前只复制 exe+Resources 导致安装后缺 dll 无法启动。此处用通配递归包含整个 publish\app 目录。
Source: "publish\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "立即运行 {#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}\Resources"
Type: filesandordirs; Name: "{localappdata}\DesktopStorageManager"
