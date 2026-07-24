# 更新日志 (CHANGELOG)

## v2.56 (2026-07-25)

### 修复 (Fixes)

- **修复开机自启后归档丢失**：归档目标盘（D:/网络盘/移动盘）开机后约 13 秒才就绪，此间创建的文件被 watcher 捕获、移动失败且被永久标记为已处理、再不重试。`TrayAppContext` 新增启动期「归档就绪」缓冲：后台轮询所有目标盘根（`DriveInfo.IsReady`，每 500ms，上限 30 秒），就绪前到达的待归档项先缓冲，盘就绪后自动释放并重跑归档，文件不再丢失。版本号 bump 到 v2.56（`藏宝鼠_Setup_v2.56.exe`）。

## v2.55 (2026-07-25)

### 改进 (Improvements)

- **管理页「关闭」按钮着色**：由默认灰改为与「删除选中」一致的主题蓝色（`MakeBtn("关闭", true)`）。版本号 bump 到 v2.55。

## v2.53 / v2.54 (2026-07-25)

### 改进 (Improvements)

- **主窗体内嵌切换**：「管理」与「软件迁移」改为在**主窗体内嵌切换**（子窗体 `TopLevel=false` / `FormBorderStyle=None` / `Dock=Fill`），不再弹独立窗口；子页用「关闭/返回」(`RequestReturn` 事件) 切回主页面。`OpenManage`/`OpenRelocation` 缓存子窗体实例，`ShowMainContent` 统一 Dispose。版本号 bump 到 v2.53 / v2.54。

## v2.51 (2026-07-24)

### 改进 (Improvements)

- **开机自启改任务计划程序**：因程序已 `requireAdministrator`，从 `HKCU\Run` 启动必弹 UAC、开机那一瞬没点「是」就静默失败。新增 `AutoStartHelper`（`schtasks /SC ONLOGON /RL HIGHEST`，任务名 `TreasureMouseAutoStart`），开机自动以最高权限拉起；`UpdateAutoStart`/`FixAutoStartPath` 均走它并清理旧 `HKCU\Run` 项。`/TR` 用 `ArgumentList` 精确传带引号 exe 路径。

## v2.49 (2026-07-24)

### 修复 (Fixes)

- **修复「修复不生效」根因——自启指向热加载旧副本**：开机自启注册表项指向 `%TEMP%\TreasureMouseHot\<guid>\TreasureMouse.exe`（Debug 热加载副本），旧版先占单实例 Mutex，新装版本只是唤醒旧窗口，导致 v2.46~v2.48 的迁移记录修复「看起来永远不生效」。修复：① `UpdateAutoStart` 检测 exe 位于 `TreasureMouseHot` 时跳过写入；② `Program.FixAutoStartPath()` 启动自愈，自启项指向热加载副本或路径不存在时自动改写为当前 exe 路径。

## v2.46 ~ v2.48 (2026-07-24)

### 修复 (Fixes)

- **修复「软件迁移记录表格空白」**：开机自启后「已迁移记录」表格空白（挪动正常）。排查确认记录文件 `relocation_history.json` 路径与字段均兼容，非数据问题。v2.46 改 Load 触发 + 记录优先独立刷新；v2.47 加 `[迁移]` 诊断日志；v2.48 加固 `RefreshHistory` 为 `Load` 内最前且完全独立，并 `BeginInvoke` 在布局完成后二次重刷（防御内嵌 `TopLevel=false` 子窗体 Load 时控件未布局导致行已加但不绘制）。

## v2.45 (2026-07-24)

### 修复 (Fixes)

- **修复开机后约 10 分钟无法自动挪动 + 迁移一直异常**：`DesktopFolderWatcher.WaitUntilStable` 文件夹快照去掉「修改时间」维度（仅文件数+总大小，避开 OneDrive/Defender 元数据触碰误判），`RequiredStableChecks` 2→3、`MaxStableWaitMs` 10min→90s。
- **修复解压竞态（解压一部分就被挪走一部分）**：新增批量收口——就绪项入 `_readyBatch`，`Timer` 设 `BurstSettleMs=1200` 静默窗口，整批稳定后 `FlushReadyBatch` 统一回调；`Stop()` 释放定时器。
- **修复迁移开机必败**：`HasEnoughSpace` 对未就绪盘返回 true（误判空间充足）。新增 `CheckTargetDisk` 区分未就绪/空间不足，`Migrate` 对未就绪盘重试等待约 16 秒；`CheckOccupancy` 遇共享冲突 `Thread.Sleep(800)` 复测一次，避开开机扫描瞬时误报。

## v2.44 (2026-07-14)

### 改进 (Enhancements)

- **「软件迁移」工具栏新增「删除记录」按钮**：位于「打开目标盘」按钮右侧，红色危险按钮着色，点击后勾选确认即可批量删除选中的迁移历史记录（仅移除记录条目，不触碰磁盘数据）。
- **「已安装应用」/「已迁移记录」表格新增表头全选复选框**：在复选框列表头绘制勾选方块，点击后全选或取消全选下方所有表行，便于批量操作。版本号 bump 到 v2.44（`藏宝鼠_Setup_v2.44.exe`）。

## v2.42 (2026-07-14)

### 修复 (Fixes)

- **修复「迁移成功但记录不显示」**：`AppMigrationService` 用独立的 `MigrationHistoryStore` 写盘，界面侧 `_store` 仍持有打开页面时的内存快照，刷新表格读不到新记录，应用仍显示「可迁移」。新增 `Reload()`，在 `RefreshHistory` / `RefreshApps` 时从 `relocation_history.json` 重载。顺带在副标题说明 Junction 透明性：原路径「看起来还有文件」是正常现象（实为指向目标盘的联接）。版本号 bump 到 v2.42（`藏宝鼠_Setup_v2.42.exe`）。

## v2.41 (2026-07-14)

### 修复 (Fixes)

- **修复 Junction 创建恒失败（迁移真正根因）**：`Junction.Create` 的 `ReparseDataLength` 漏算 MountPoint 头 8 字节，导致 `FSCTL_SET_REPARSE_POINT` 必失败。日志表现为复制成功后「设置重解析点失败，已回滚」（LANDrop / Bandizip / 搞机助手等同症状）。已修正并补充 Win32 错误码日志；同盘与跨盘（Local\Programs → D:）实测通过。
- **过滤 Package Cache 伪应用**：扫描器用 `DisplayIcon` 回退路径时，把 `ProgramData\Package Cache` / `Local\Package Cache` 里的安装包缓存（VC++ 运行库、.NET SDK 等）当成已安装应用列出；这些不可迁移且会被危险路径拦截。扫描阶段直接剔除 Package Cache 与 ProgramData 项。版本号 bump 到 v2.41（`藏宝鼠_Setup_v2.41.exe`）。

## v2.40 (2026-07-14)

### 修复 (Fixes)

- **修复「软件迁移每次都失败」**：v2.39 的 `HasExecutable` 只扫安装目录顶层；很多应用把 exe 放在 `bin/` 等子目录，被误判为「数据目录」后走 `FileShare.None` 文件锁预检，再被杀软/ACL 报「拒绝访问」当成占用 → 迁移永远失败。现改为最多下钻 4 层找 exe；占用预检只认共享冲突(32)，不再把拒绝访问(5)当占用；进程路径匹配加边界，避免前缀误伤。
- **修复「软件迁移页表格底部末行被遮挡」**：状态栏 `Dock=Bottom` 比 `SplitContainer` 更早加入控件树，Fill 先占满剩余区后 Bottom 叠在表格底上，末行永久被挡。调整 Add 顺序，让 Bottom/Top 先布局再给 Fill 剩余空间。版本号 bump 到 v2.40（`藏宝鼠_Setup_v2.40.exe`）。

## v2.39 (2026-07-14)

### 修复 (Fixes)

- **修复 v2.38 迁移每次失败**：`HasExecutable` 逻辑反写（需扫到 500+ 个 exe 才判定为应用目录），正常应用被误判为数据目录并误报占用。改为顶层找到首个 exe 即返回 true。
- **修复卸载后托盘进程仍驻留**：`setup.iss` 新增 `InitializeUninstall`，卸载前检测并强制结束 `TreasureMouse.exe`。版本号 bump 到 v2.39（`藏宝鼠_Setup_v2.39.exe`）。

## v2.38 (2026-07-14)

### 改进 (Improvements)

- **移植 Viap 迁移前预检**：危险路径分级拦截（BLOCKED/WARNING）+ 占用预检（进程 exe 路径匹配 / 数据目录文件锁）。版本号 bump 到 v2.38（`藏宝鼠_Setup_v2.38.exe`）。

## v2.37 (2026-07-14)

### 修复 (Fixes)

- **修复软件迁移「半迁移残局」+ 结果不可见**：原逻辑对复制失败的文件「静默跳过」(`skipped++`)，而完整性校验条件是 `大小不符 && skipped==0`，只要 `skipped>0` 就放行继续迁移——于是源被搬走、目标却残缺、且无记录，用户“不知道算成功还是失败”。修复：复制失败的任意文件（含目录枚举失败）一律判为失败，源保持原样并彻底清理已复制的目标（新增 `DeleteDirRobust`：去只读属性+重试，确保残片能被删掉），杜绝半迁移。
- **新增迁移/恢复结果汇总弹窗**：批量操作结束后用 `MessageBox` 清晰列出每个应用的成功/失败与原因（如“N 个文件复制失败：可能被占用/无权限”），成败同时写入日志（`[迁移] 成功/失败`）。不再仅依赖一闪而过的状态栏。版本号 bump 到 v2.37（`藏宝鼠_Setup_v2.37.exe`）。

## v2.36 (2026-07-14)

### 修复 (Fixes)

- **修复安装后「立即运行」报错 code 740（请求的操作需要提升）**：v2.35 给 exe 加了 `requireAdministrator` 清单后，Inno Setup 的 `[Run]` 段默认用 `CreateProcess` 拉起程序（非提权令牌），遇到需提权的 exe 直接报 `CreateProcess failed; code 740`。在 `[Run]` 条目加上 `shellexec` 标志，让安装器改用 `ShellExecute` 启动，自动遵循清单完成提权（安装器本身已管理员运行则静默继承，否则弹 UAC）。版本号 bump 到 v2.36（`藏宝鼠_Setup_v2.36.exe`）。

## v2.35 (2026-07-14)

### 修复 (Fixes)

- **修复「已以管理员启动却仍提示需要管理员权限」**：原 `AdminHelper.IsRunningAsAdmin()` 用 `WindowsPrincipal.IsInRole(Administrator)` 判定，在部分提权路径（尤其是程序无清单、靠右键/runas 提权）下会误判为非管理员，导致迁移页反复弹出“需要管理员权限”提示条。改为用 P/Invoke `GetTokenInformation(TokenElevation)` 直接查询进程令牌的提权标志，结果最可靠。
- **默认以管理员身份启动**：新增 `app.manifest`，将 `requestedExecutionLevel` 设为 `requireAdministrator`，并接入 csproj 的 `ApplicationManifest`。此后双击快捷方式、开始菜单、开机自启均会自动触发提权，软件迁移不再依赖手动“以管理员身份运行”。版本号 bump 到 v2.35（`藏宝鼠_Setup_v2.35.exe`）。

## v2.34 (2026-07-14)

### 修复 (Fixes)

- **修复「点击快捷方式/再次启动无反应」**：程序关闭主窗体后仍驻留系统托盘（单实例 `Mutex` 一直持有）。此前再次点击桌面/开始菜单快捷方式时，新进程检测到互斥锁已存在就直接 `return` 静默退出，导致主页面打不开、毫无反应。现改为：第二个进程通过命名事件 `TreasureMouse_ShowEvent` 通知已有实例，由已有实例在 UI 线程把主窗体还原并置前（不存在则重新打开）。`Program.cs` 负责事件 Signal，`AppContext.cs` 起后台线程监听并在 UI 线程执行 `ShowMainWindow()`。版本号 bump 到 v2.34（`藏宝鼠_Setup_v2.34.exe`）。

## v2.33 (2026-07-14)

### 修复 (Fixes)

- **安装前检测程序运行（安装器行为改进）**：新增 `setup.iss` 的 `[Code]` 段，`InitializeSetup` 通过 WMI `Win32_Process` 查询 `TreasureMouse.exe` 是否在运行。若正在运行，安装开始前即弹中文提示「请先完全退出程序（包括关闭右下角托盘图标）」并中止安装，避免文件被占用时弹出 Inno 的 “The following applications are using files…” 自动关闭对话框。版本号 bump 到 v2.33 以区分安装包（`藏宝鼠_Setup_v2.33.exe`）。程序本体逻辑未变。

## v2.32 (2026-07-14)

### 修复 (Fixes)

- **安装包修复（仅打包层，程序逻辑同 v2.31）**：① 修复「无法选择安装路径」——`setup.iss` 未设 `DisableDirPage`，默认 `auto` 在单分区机器会隐藏目录选择页，改为 `DisableDirPage=no` 强制显示；② 修复「安装卡死」——`Compression` 由 `lzma2/ultra64`（64MB 字典）降为 `lzma2/max`，避免解压数百个 .NET DLL 时过慢、易被杀软实时扫描拖成假死。另加 `SetupLogging=yes` 便于排错。版本号 bump 到 v2.32 仅用于区分安装包文件名（`藏宝鼠_Setup_v2.32.exe`）。

## v2.31 (2026-07-14)

### 新功能 (Features)

- **发布脚本自动递增小版本号**：新增 `build_release.ps1`，一键完成「递增小版本号（如 v2.30 → v2.31）→ self-contained 发布 → Inno Setup 打包」。版本号在三处自动同步：`DesktopStorageManager.csproj`（Version/FileVersion/AssemblyVersion）、`setup.iss`（`#define MyAppVersion` 与 `OutputBaseFilename`）、`LinkageRecordsForm.cs` 界面标题文本。支持 `-NoBump` 参数跳过递增、仅重新构建打包。

### 修复 (Fixes)

- **修复软件迁移「半迁移残局」**：旧逻辑在复制源到目标后，第 6 步用 `Directory.Move` 移动源目录（系统目录如 `C:\Program Files (x86)\...` 需管理员权限），以普通权限运行时抛 `Access is denied`，异常被外层 catch 吞掉且不回滚，留下「目标已复制、源仍原样、无软链接、无记录」的半迁移残局。现改为：① 事务性迁移，内层捕获移动失败并清理目标、清晰报错，任意失败均经 `RollbackOnFailure` 兜底回滚，绝不留半迁移状态；② 进入「软件迁移」页时检测管理员权限（移动系统目录 + 创建 NTFS 重解析点都需提权），非管理员显示黄色提示条并禁用「迁移/恢复」按钮，提供「以管理员身份运行」按钮（经 `AdminHelper.RestartAsAdmin("--migrate")` 提权重启且自动打开迁移页，重启前释放单实例互斥锁以免冲突）。

## v2.30 (2026-07-13)

### 修复 (Fixes)

- **删除主界面「打开快捷方式位置」按钮**：移除工具栏该按钮及其事件处理，连带删除已无引用的 `OpenShortcutLocation()` 方法。
- **修复手动调整窗口宽度后边框重影**：统计卡片（`CardPanel`）与联动记录表格外框（`tableWrapper`）均为手绘边框，宽度变化（拉伸窗口）时未强制重绘，旧位置边框残留形成重影。`CardPanel` 加 `ResizeRedraw = true`；`tableWrapper` 订阅 `Resize` 事件调用 `Invalidate()` 重绘。
- **修复最小宽度下统计卡片数字溢出**：统计卡片数字与标签原左右并排、采用固定 22px 字号与固定间隙，窗口拉到最小时数字溢出卡片。改为间隙随卡片宽度自适应（2~6px），数字字号按「卡片可用宽 − 标签宽 − 间隙」精确测量后等比缩放（11~22px），保证整组始终落在卡片内框。
- **修复主页面表格在 Release 构建下不显示（热修）**：联动记录表格区高度由 `AdjustHeightToRows` 依据父容器 `_hostPanel` 的 `ClientSize.Height` 钳制。窗体 `Load` 阶段（尤其 Release 冷启动）`_hostPanel` 的 `Dock=Fill` 布局尚未稳定、高度可能为 0，导致表格区被算成 0 高度整块不可见；Debug 构建因 JIT 不优化、加载慢而布局已就绪，故之前未复现。修复：`AdjustHeightToRows` 在 `available<=0` 时不再钳制（保证表头+至少一行始终可见），并将高度调整延迟到布局完成后（`BeginInvoke`）执行。
- **修复安装包装后无法启动（打包热修）**：原 `setup.iss` 的 `[Files]` 段仅打包 `TreasureMouse.exe` 与 `Resources`，遗漏了框架依赖必需的托管程序集 `TreasureMouse.dll` 及配置文件，导致安装后程序因找不到程序集而无法启动（本地直接运行 `publish\app` 因 dll 齐全而正常）。改为通配递归包含整个 `publish\app` 目录；并将发布方式从框架依赖改为 **self-contained（自带 .NET 8 运行时）**，目标机无需预装任何运行时即可启动。安装包体积由约 3.3MB 增至约 48MB。
- **修复「软件迁移」页面表格末尾行被遮挡**：两表（已安装应用 / 已迁移记录）由 `BuildGrid` 生成，原采用「固定列宽 + 单个 Fill 列」混合模式。当行数较多触发垂直滚动条时，滚动条挤占客户区宽度，使列总宽超限而冒出水平滚动条，恰好压住表格末行底部造成遮挡（「已迁移记录」表列多最易触发）。改为所有列均用 `Fill` 权重模式（以原宽度为相对权重），列总宽始终等于客户区宽度（含垂直滚动条占用也会自动扣减），并显式 `ScrollBars = Vertical` 双保险，彻底消除水平滚动条遮挡。

## v2.01 (2026-07-13)

### 新功能 (Features)

- **软件迁移（App Relocation）【重大新增】**
  新增独立的「软件迁移」能力，可将已安装的软件目录或任意文件夹通过 **Junction（目录联接）** 迁移到其它磁盘，释放系统盘（C 盘）空间，且被迁移程序无感知（原路径变为指向目标的联接）。
  - 新增 `AppScanner`：扫描并列出可迁移的软件/目录；
  - 新增 `AppMigrationService` 迁移引擎，流程为：空间预检 → 复制（保留源）→ 完整性校验 → 备份原目录 → 建立 Junction → 写入迁移历史 → 清理备份；
  - 支持**恢复**：删除 Junction 并将文件移回原位置；
  - 全程支持 `CancellationToken` 取消，取消时清理半成品以保证原子性；
  - 新增 `Junction` 工具类（封装 `reparse point` 创建/删除/识别）与 `MigrationHistoryStore`（迁移历史持久化）；
  - 新增 `AppRelocationForm` 软件迁移主界面（手写统一主题）；
  - 托盘菜单新增「软件迁移」入口。

- **主界面（联动记录）重做**
  用全新的 `LinkageRecordsForm` 取代原 `WelcomeForm`（已移除）作为双击托盘后的主界面：
  品牌头部（图标 / 名称 / 版本 + 状态与配置摘要）、统计卡片、工具栏、表格与底部状态栏；
  启动即打开该主界面，关闭后仍驻留托盘后台监控，可再次打开。

- **统一主题 `Theme`**
  新增 `Theme.cs`，提供手写统一主题样式，替换原先由设计器生成、风格不一致的外观，各窗体统一调用 `Theme.ApplyGlobal()` / `Apply()`。

- **快捷方式索引 `ShortcutIndexStore`**
  新增快捷方式索引存储，支撑联动记录界面的数据展示与统计。

- **原子文件写入 `AtomicFileWriter`**
  新增工具类，保证配置、索引等文件的写入为原子操作（先写临时文件再替换），避免写入中断导致损坏。

- **Debug 热加载**
  `Program.cs` 在 Debug 配置下新增「影子复制 + 轮询」热加载：首次启动将自身复制到临时目录运行，主进程退出，临时副本轮询源码目录的构建时间，一旦重新编译完成即自动重启，实现「改完即刷」。

- **新增 `RelocationHarness` 测试工程**
  独立的轻量验证工程，用于单独运行 / 验证软件迁移引擎。

### 改进 / 重构 (Improvements & Refactors)

- **设置页重构**：`SettingsForm.cs` 大幅重写（移除设计器生成的 `SettingsForm.Designer.cs`），改用代码手写构建，统一主题风格。
- **托盘与应用入口重构**（`AppContext.cs` / `Program.cs`）：启动即打开主页面；托盘双击由打开设置页改为打开联动记录主界面；新增「软件迁移」菜单项。
- **操作编排增强**（`OperationService.cs`）：扩展批量/单文件处理，配合快捷方式索引与迁移联动。
- **桌面文件夹监视增强**（`DesktopFolderWatcher.cs`）：配合快捷方式索引与 Junction 场景，提升联动删除与监控的健壮性。
- **配置扩展**（`AppConfig.cs` / `ConfigManager.cs`）：新增软件迁移相关配置项与持久化。
- **项目文件与打包**：`DesktopStorageManager.csproj` 调整（纳入新文件、语言版本等）；`setup.iss` 升级至 v2.01（安装包 `藏宝鼠_Setup_v2.01.exe`，自包含单文件，无需额外安装 .NET 运行时）。

### 构建 / 打包

- 提供 Inno Setup 安装包 `installer/藏宝鼠_Setup_v2.01.exe`（约 47.5 MB，自包含，无需额外安装 .NET 运行时）。

## v1.0.0 (2026-07-09)

首个发布版本。基于此前分析发现的问题进行了集中修复。

### 修复 (Bug Fixes)

- **解压竞态修复（重要）**
  压缩包解压到桌面时，文件夹会在写入未完成时被提前移动，导致后续文件解压失败。
  新增稳定性检测：文件夹需递归统计内容（文件数 + 总大小 + 最新修改时间）连续两次快照一致，
  文件需可被独占打开，才判定写入/解压完成并执行归档。

- **快捷方式误删源文件（重要）**
  原逻辑下删除桌面任意 `.lnk` 都会联动删除其指向的目标文件，存在误删用户源文件的风险。
  现仅对程序自身创建的归档快捷方式（其 `Description` 带 `[TreasureMouse-Archive]` 标记）执行联动删除。

- **一键搬家与实时归档逻辑统一**
  批量搬家原先只处理显式配置的类型（`TypePaths`），忽略 `DefaultPath` 兜底，
  导致仅设置默认路径时「一键桌面搬家」实际不移动任何文件。
  现已与实时归档一致，支持 `DefaultPath` 兜底所有类型。

- **目标目录自动创建**
  实时归档在目标路径不存在时直接报错返回，与「自动创建目录」的承诺及批量搬家行为不符。
  现已在移动前自动创建目标目录。

- **托盘菜单勾选状态同步**
  通过「设置」对话框切换自动归档后，托盘菜单「启用自动归档」的勾选状态未同步更新
  （误用了菜单项数字索引）。现直接引用菜单项字段进行同步。

- **事件订阅泄漏**
  「一键桌面搬家」每次点击都会累积订阅 `BatchProgress` 事件且从不取消，造成内存泄漏。
  现已在操作完成时对称取消订阅。

- **键盘钩子发布版失效**
  单文件自包含发布下，按 Enter 确认默认名的功能因模块句柄获取失败而失效。
  改用 `GetModuleHandle(null)`，在单文件与多文件发布下均有效。

- **其他健壮性改进**
  - 去重键由文件名改为完整路径，避免不同目录下同名文件互相阻塞；
  - 快捷方式 `WorkingDirectory` 改为目标所在的父目录（文件目标更规范）；
  - 进度对话框关闭后正确释放资源。

### 构建 / 打包

- 提供 Inno Setup 安装包（`installer/藏宝鼠_Setup_v1.0.0.exe`，自包含，无需额外安装 .NET 运行时）。
- `setup.iss` 修正弃用的 `x64` 架构标识为 `x64compatible`。
