using System.Drawing;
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
    private AppConfig _config;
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
        contextMenu.Items.Add(new ToolStripSeparator());

        _enableItem = new ToolStripMenuItem("启用自动归档")
        {
            Checked = _config.IsEnabled,
            CheckOnClick = true
        };
        _enableItem.Click += OnToggleEnabled;
        contextMenu.Items.Add(_enableItem);

        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add("退出", null, OnExitClick);

        _notifyIcon.ContextMenuStrip = contextMenu;
        _notifyIcon.DoubleClick += OnSettingsClick;
    }

    private void WireUpServices()
    {
        _watcher.ItemReady += OnItemReady;
        _watcher.ShortcutCleanupCompleted += OnShortcutCleanupCompleted;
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

    private void OnShortcutCleanupCompleted(string shortcutName, bool success)
    {
        var msg = success
            ? $"已同步删除目标文件（{shortcutName}）"
            : $"同步删除目标失败（{shortcutName}）";
        OnOperationCompleted(msg, success);
    }

    private void OnSettingsClick(object? sender, EventArgs e)
    {
        using var form = new SettingsForm(_config, _configManager);
        form.ShowDialog();

        if (form.Saved)
        {
            Logger.Info("设置已更新，重新应用配置");
            ApplyConfig();
            UpdateTrayMenuChecked();
        }
    }

    private void OnToggleEnabled(object? sender, EventArgs e)
    {
        if (sender is ToolStripMenuItem item)
        {
            _config.IsEnabled = item.Checked;
            _configManager.Save(_config);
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
        var progressDialog = new UI.ProgressDialog();
        progressDialog.Show();
        progressDialog.FormClosed += (_, _) => progressDialog.Dispose();

        // 获取桌面路径
        var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        // 订阅进度事件（保存引用以便完成后取消订阅，避免累积泄漏）
        Action<string, int, int, string> progressHandler = (currentItem, completed, total, message) =>
        {
            try
            {
                progressDialog.UpdateProgress(currentItem, completed, total, message);
            }
            catch (ObjectDisposedException)
            {
                // 对话框已关闭，忽略后续更新
            }
        };
        _operationService.BatchProgress += progressHandler;

        // 操作完成后取消订阅并关闭对话框
        Action<string, bool>? completionHandler = null;
        completionHandler = (message, success) =>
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
                _operationService.OperationCompleted -= completionHandler;
                _operationService.BatchProgress -= progressHandler;
            }
        };
        _operationService.OperationCompleted += completionHandler;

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
