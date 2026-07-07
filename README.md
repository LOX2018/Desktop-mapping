# 藏宝鼠 - 桌面文件自动归档管理工具

一款轻量级的 Windows 系统托盘应用，自动监控桌面新增文件/文件夹，按类型归档到指定目录，并在原位创建快捷方式。

## 功能特性

### 核心功能

- **自动归档** — 实时监控桌面，新创建的文件/文件夹自动移动到目标目录，原位留下快捷方式
- **一键搬家** — 批量将桌面上已有的文件/文件夹按类型归档，一键清理桌面
- **快捷方式同步删除** — 删除桌面快捷方式时，自动联动删除目标位置的文件（始终生效，不受自动归档开关影响）
- **智能防抖** — 330ms 防抖机制，等待文件名确认后再处理，避免移动未命名的空文件

### 类型配置

- **内置类型库** — 预置 7 大分类（文档、图片、视频、音频、压缩包、程序、文件夹），一键选择
- **模板 + 自定义** — 支持从模板勾选，也支持手动输入扩展名
- **按类型独立路径** — 每种文件类型可配置不同的目标存储路径
- **多类型合并** — 多个类型可共享同一目标路径，合并显示在一行

### 排除列表

- 横向标签式展示，点击选中/取消
- 默认排除 `.lnk`、`.tmp`、`.url`
- 支持自由添加任意扩展名

### 其他

- 欢迎界面 — 启动时显示应用状态和配置摘要
- 开机自启 — 可选开机自动运行
- 自动创建目录 — 目标路径不存在时自动创建
- 资源管理器刷新 — 文件移动后自动刷新桌面

## 技术栈

| 项目 | 技术 |
|------|------|
| 框架 | .NET 8 WinForms |
| 文件监控 | FileSystemWatcher |
| 键盘钩子 | Win32 API (WH_KEYBOARD_LL) |
| 默认名检测 | 注册表 ShellNew + 模式匹配 |
| 资源刷新 | Shell32 SHChangeNotify |

## 项目结构

```
src/DesktopStorageManager/
├── Program.cs                  # 程序入口
├── AppContext.cs               # 系统托盘上下文，生命周期管理
├── Config/
│   ├── AppConfig.cs            # 配置模型
│   └── ConfigManager.cs        # 配置读写（JSON 持久化）
├── Services/
│   ├── OperationService.cs     # 核心归档调度
│   ├── FileMover.cs            # 文件移动服务
│   ├── FolderMover.cs          # 文件夹移动服务
│   └── ShortcutCreator.cs      # 快捷方式创建服务
├── UI/
│   ├── WelcomeForm.cs          # 启动欢迎界面
│   ├── SettingsForm.cs         # 设置界面
│   ├── SettingsForm.Designer.cs
│   ├── ProgressDialog.cs       # 进度对话框
│   └── TagLabel.cs             # 排除列表标签控件
├── Utils/
│   ├── Logger.cs               # 日志工具
│   └── ShellHelper.cs          # 资源管理器刷新
├── Watcher/
│   └── DesktopFolderWatcher.cs # 桌面文件监控
└── Resources/
    ├── app.ico                 # 应用图标
    └── app.png                 # 应用图片
```

## 快速开始

### 环境要求

- Windows 10 / 11
- .NET 8 Runtime（发布版已自包含，无需额外安装）

### 从源码构建

```bash
dotnet run --project src/DesktopStorageManager
```

### 构建安装包

```bash
# 1. 发布应用
dotnet publish src/DesktopStorageManager/DesktopStorageManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -o publish/app

# 2. 复制资源文件
Copy-Item src/DesktopStorageManager/Resources publish/app/Resources -Recurse

# 3. 使用 Inno Setup 编译安装包
& "C:\Users\H\AppData\Local\Programs\Inno Setup 6\ISCC.exe" setup.iss
```

生成的安装包位于 `installer/` 目录。

## 使用方式

1. 运行程序后，系统托盘显示仓鼠图标
2. 双击图标或右键 → **设置**，配置文件类型和目标路径
3. 勾选 **启用自动归档**，开始监控桌面
4. 点击 **一键桌面搬家**，批量归档桌面已有文件

## 许可证

[MIT License](LICENSE)
# Desktop-mapping