; 藏宝鼠安装包脚本
; Inno Setup 6

#define MyAppName "藏宝鼠"
#define MyAppNameEn "TreasureMouse"
#define MyAppVersion "2.56"
#define MyAppPublisher "洛克斯个人开发"
#define MyAppExeName "TreasureMouse.exe"

[Setup]
AppId={{A1B2C3D4-E5F6-7890-ABCD-EF1234567890}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
; 强制显示"选择目标文件夹"页：默认 DisableDirPage=auto 在单分区机器上会隐藏该页，导致无法改安装路径
DisableDirPage=no
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=
OutputDir=installer
OutputBaseFilename=藏宝鼠_Setup_v2.56
SetupLogging=yes
SetupIconFile=src\DesktopStorageManager\Resources\app.ico
; 原为 lzma2/ultra64（64MB 字典），解压数百个 .NET DLL 时极慢、易被杀软扫描拖成"假死"。
; 降到 max：体积略增但解压流畅，避免安装卡死。
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
UninstallDisplayIcon={app}\Resources\app.ico
ArchitecturesInstallIn64BitMode=x64compatible

; 安装界面语言：简体中文（仅定义一种语言则不弹语言选择页，直接中文向导）
[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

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
Filename: "{app}\{#MyAppExeName}"; Description: "立即运行 {#MyAppName}"; Flags: nowait postinstall skipifsilent shellexec

[UninstallDelete]
Type: filesandordirs; Name: "{app}\Resources"
Type: filesandordirs; Name: "{localappdata}\DesktopStorageManager"

; 安装前检测"藏宝鼠"是否正在运行：若正在运行，文件被占用会导致 Inno 弹出
; "The following applications are using files…" 关闭提示，体验不佳。
; 此处改为安装开始前就拦截，提示用户先退出程序再安装，避免占用冲突。
[Code]
function IsAppRunning(): Boolean;
var
  Locator, Wmi, Processes: Variant;
  Query: string;
begin
  Result := False;
  Query := 'SELECT Name FROM Win32_Process WHERE Name="TreasureMouse.exe"';
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Locator.ConnectServer('', 'root\cimv2');
    Processes := Wmi.ExecQuery(Query);
    Result := (Processes.Count > 0);
  except
    Result := False;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if IsAppRunning() then
  begin
    MsgBox('检测到"藏宝鼠 (TreasureMouse)"正在运行。' + #13#10#13#10 +
           '请先完全退出程序（包括关闭右下角托盘图标），然后重新运行本安装包。',
           mbError, MB_OK);
    Result := False;
  end;
end;

// 卸载前检测并结束正在运行的进程，避免卸载后托盘程序仍驻留、部分文件因占用无法删除。
function InitializeUninstall(): Boolean;
var
  ResultCode: Integer;
begin
  Result := True;
  if IsAppRunning() then
  begin
    if MsgBox('检测到"藏宝鼠 (TreasureMouse)"仍在运行（含右下角托盘图标）。' + #13#10#13#10 +
              '点击"是"将立即结束程序并继续卸载；' + #13#10 +
              '点击"否"将取消本次卸载，可手动从托盘退出后再试。',
              mbConfirmation, MB_YESNO) = IDYES then
    begin
      Exec('taskkill', '/f /im TreasureMouse.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    end
    else
      Result := False;
  end;
end;
