using DesktopStorageManager.Config;
using DesktopStorageManager.Services;
using DesktopStorageManager.UI;
using DesktopStorageManager.Utils;
using DesktopStorageManager.Watcher;

namespace DesktopStorageManager;

/// <summary>
/// 应用程序上下文，管理系统托盘图标、生命周期和核心服务协调
/// </summary>
public class TrayAppContext : ApplicationContext
{
    private NotifyIcon _notifyIcon = null!;
    private ToolStripMenuItem _enableItem = null!;
    private readonly DesktopWatcher _watcher;
    private readonly OperationService _operationService;
    private readonly ConfigManager _configManager;
    private readonly AppConfig _config;
    private bool _isRunning;

    public TrayAppContext()
    {
        _configManager = new ConfigManager();
        _config = _configManager.Load();
        _operationService = new OperationService();
        _watcher = new DesktopWatcher();

        InitializeTrayIcon();
        WireUpServices();
        ApplyConfig();

        // 启动即打开主页面（联动记录页）。无论以何种方式启动
        // （点击桌面/开始菜单快捷方式、开机自启动、安装完成后运行），
        // 入口都是同一个 Main()，因此此处统一在启动时弹出主页面，
        // 关闭后仍驻留托盘继续后台监控，可再次通过托盘打开。
        OpenLinkageRecords();
    }

    /// <summary>
    /// 打开（或激活已打开的）主页面（联动记录页）。
    /// 抽出为独立方法，便于启动时自动打开与托盘双击复用同一逻辑。
    /// </summary>
    private void OpenLinkageRecords()
    {
        if (_linkageForm is { IsDisposed: false })
        {
            _linkageForm.BringToFront();
            return;
        }
        _linkageForm = new LinkageRecordsForm(_config, _configManager, () =>
        {
            ApplyConfig();
            UpdateTrayMenuChecked();
        });
        _linkageForm.FormClosed += (_, _) => _linkageForm = null;
        _linkageForm.Show();
        Logger.Info("启动即打开主页面（联动记录）");
    }

    private void InitializeTrayIcon()
    {
        // 加载自定义图标
        var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "app.ico");
        Icon appIcon;
        
        if (File.Exists(iconPath))
        {
            appIcon = new Icon(iconPath);
        }
        else
        {
            // 如果找不到自定义图标，使用默认图标
            appIcon = SystemIcons.Application;
        }

        _notifyIcon = new NotifyIcon
        {
            Icon = appIcon,
            Text = "藏宝鼠",
            Visible = true
        };

        var contextMenu = new ContextMenuStrip();
        
        // 一键桌面搬家
        var moveAllItem = new ToolStripMenuItem("一键桌面搬家", null, OnMoveAllClick);
        contextMenu.Items.Add(moveAllItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        
        contextMenu.Items.Add("设置", null, OnSettingsClick);
        contextMenu.Items.Add("联动记录", null, OnLinkageRecordsClick);
        contextMenu.Items.Add("软件迁移", null, OnRelocationClick);
        contextMenu.Items.Add(new ToolStripSeparator());

        _enableItem = new ToolStripMenuItem("启用自动归档")
        {
            Checked = _config.IsEnabled,
            CheckOnClick = true
        };
        _enableItem.Click += OnToggleEnabled;
        contextMenu.Items.Add(_enableItem);

        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add("重试清理残留", null, OnRetryCleanupClick);
        contextMenu.Items.Add("退出", null, OnExitClick);

        _notifyIcon.ContextMenuStrip = contextMenu;
        // 双击托盘：打开联动记录主界面（而非设置页）
        _notifyIcon.DoubleClick += OnLinkageRecordsClick;
    }

    private void WireUpServices()
    {
        _watcher.ItemReady += OnItemReady;
        _watcher.ShortcutCleanupCompleted += OnShortcutCleanupCompleted;
        _watcher.StaleShortcutsDetected += OnStaleShortcutsDetected;
        _operationService.OperationCompleted += OnOperationCompleted;
    }

    private void ApplyConfig()
    {
        // 更新排除列表
        _watcher.UpdateExclusions(_config.ExcludedExtensions);

        // 自动归档是否激活（控制新文件的自动移动）
        _isRunning = _config.IsEnabled && _config.HasAnyTarget();

        // FileSystemWatcher 始终启动 —— 用于实时监听快捷方式删除并联动删除目标文件
        // 无论“自动归档”是否开启，快捷方式删除联动都必须生效
        _watcher.Start();

        if (_isRunning)
            Logger.Info($"自动归档已启用，默认路径: {_config.DefaultPath}，排除: [{string.Join(", ", _config.ExcludedExtensions)}]");
        else
            Logger.Info("自动归档未启用（功能关闭或未配置目标路径），快捷方式删除联动仍生效");
    }

    private void OnItemReady(string itemPath, bool isDirectory)
    {
        if (!_isRunning) return;
        Task.Run(() => _operationService.ProcessItem(itemPath, isDirectory, _config));
    }

    private void OnOperationCompleted(string message, bool success)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(3000, "藏宝鼠", message,
                success ? ToolTipIcon.Info : ToolTipIcon.Warning);
        }
        catch (Exception ex)
        {
            Logger.Error("显示气泡通知失败", ex);
        }
    }

    private void OnShortcutCleanupCompleted(string shortcutName, bool success, string? error)
    {
        var msg = success
            ? $"已同步删除目标文件（{shortcutName}）"
            : $"联动删除失败（{shortcutName}）：{error ?? "未知原因"}";
        OnOperationCompleted(msg, success);
    }

    private void OnStaleShortcutsDetected(int count)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(5000, "藏宝鼠",
                $"发现 {count} 个归档快捷方式可能已被删除或移走，其目标仍保留在磁盘。\n请打开“联动记录”确认是否清理（避免误删被移走的真实数据）。",
                ToolTipIcon.Warning);
        }
        catch (Exception ex)
        {
            Logger.Error("显示离线缺失气泡失败", ex);
        }
    }

    private void OnSettingsClick(object? sender, EventArgs e)
    {
        using var form = new SettingsForm(_config);
        form.ShowDialog();

        if (form.Saved)
        {
            Logger.Info("设置已更新，重新应用配置");
            ApplyConfig();
            UpdateTrayMenuChecked();
        }
    }

    private LinkageRecordsForm? _linkageForm;

    private void OnLinkageRecordsClick(object? sender, EventArgs e)
    {
        OpenLinkageRecords();
    }

    private AppRelocationForm? _relocationForm;

    private void OnRelocationClick(object? sender, EventArgs e)
    {
        if (_relocationForm is { IsDisposed: false })
        {
            _relocationForm.BringToFront();
            return;
        }
        _relocationForm = new AppRelocationForm(_config);
        _relocationForm.FormClosed += (_, _) => _relocationForm = null;
        _relocationForm.Show();
        Logger.Info("打开软件迁移主界面");
    }

    private void OnRetryCleanupClick(object? sender, EventArgs e)
    {
        var count = _watcher.PendingCleanupCount;
        if (count == 0)
        {
            _notifyIcon.ShowBalloonTip(2000, "藏宝鼠", "当前没有待清理的残留目标", ToolTipIcon.Info);
            return;
        }
        _watcher.TriggerRetryCleanup();
        _notifyIcon.ShowBalloonTip(2000, "藏宝鼠", $"已触发 {count} 个残留目标的清理重试", ToolTipIcon.Info);
    }

    private void OnToggleEnabled(object? sender, EventArgs e)
    {
        if (sender is ToolStripMenuItem item)
        {
            _config.IsEnabled = item.Checked;
            ConfigManager.Save(_config);
            ApplyConfig();
            Logger.Info($"自动归档已{(item.Checked ? "启用" : "禁用")}");
        }
    }

    private void UpdateTrayMenuChecked()
    {
        // 直接引用"启用自动归档"菜单项，避免依赖脆弱的数字索引
        _enableItem.Checked = _config.IsEnabled;
    }

    private void OnExitClick(object? sender, EventArgs e)
    {
        Logger.Info("用户退出程序");
        _watcher.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        Application.Exit();
    }

    private void OnMoveAllClick(object? sender, EventArgs e)
    {
        if (!_config.HasAnyTarget())
        {
            MessageBox.Show("请先在设置中配置目标路径", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // 确认对话框
        var result = MessageBox.Show(
            "将把桌面上所有符合条件的文件和文件夹移动到目标位置，并在原位置创建快捷方式。\n\n是否继续？",
            "一键桌面搬家",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (result != DialogResult.Yes) return;

        // 显示进度对话框（Show 模式下不会自动释放，设为关闭即释放避免资源泄漏）
        var progressDialog = new ProgressDialog();
        progressDialog.Show();
        progressDialog.FormClosed += (_, _) => progressDialog.Dispose();

        // 获取桌面路径
        var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        // 订阅进度事件（保存引用以便完成后取消订阅，避免累积泄漏）
        void ProgressHandler(string currentItem, int completed, int total, string message)
        {
            try
            {
                progressDialog.UpdateProgress(currentItem, completed, total, message);
            }
            catch (ObjectDisposedException)
            {
                // 对话框已关闭，忽略后续更新
            }
        }
        _operationService.BatchProgress += ProgressHandler;

        // 操作完成后取消订阅并关闭对话框
        void CompletionHandler(string message, bool success)
        {
            try
            {
                progressDialog.Complete(message, success);
            }
            catch (ObjectDisposedException)
            {
                // 对话框已关闭，忽略
            }
            finally
            {
                // 取消订阅避免内存泄漏（进度与完成事件都要解除）
                _operationService.OperationCompleted -= CompletionHandler;
                _operationService.BatchProgress -= ProgressHandler;
            }
        }
        _operationService.OperationCompleted += CompletionHandler;

        // 在后台线程执行
        Task.Run(() =>
        {
            try
            {
                _operationService.MoveAllDesktopItems(_config, desktopPath);
            }
            catch (Exception ex)
            {
                Logger.Error("桌面搬家失败", ex);
                try
                {
                    progressDialog.Complete($"操作失败: {ex.Message}", false);
                }
                catch (ObjectDisposedException)
                {
                    // 对话框已关闭，忽略
                }
            }
        });
    }
}
