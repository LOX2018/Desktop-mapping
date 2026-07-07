using System.Drawing;
using System.Windows.Forms;
using DesktopStorageManager.Config;

namespace DesktopStorageManager.UI;

/// <summary>
/// 启动欢迎界面，显示应用状态和快捷操作
/// </summary>
public class WelcomeForm : Form
{
    private readonly AppConfig _config;
    private readonly ConfigManager _configManager;

    private Panel _headerPanel = null!;
    private Label _lblAppName = null!;
    private Label _lblVersion = null!;
    private PictureBox _picIcon = null!;
    private Panel _statusPanel = null!;
    private Label _lblStatusTitle = null!;
    private Label _lblStatusDesc = null!;
    private Panel _infoPanel = null!;
    private Button _btnSettings = null!;
    private Button _btnMinimize = null!;
    private Label _lblPath = null!;

    public bool ShouldOpenSettings { get; private set; }

    public WelcomeForm(AppConfig config, ConfigManager configManager)
    {
        _config = config;
        _configManager = configManager;
        InitializeComponent();
        LoadStatus();
    }

    private void InitializeComponent()
    {
        SuspendLayout();

        Text = "藏宝鼠";
        Size = new Size(460, 380);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Color.White;

        // 加载窗口图标
        var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "app.ico");
        if (File.Exists(iconPath))
            Icon = new Icon(iconPath);

        // === 顶部品牌区域 ===
        _headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 100,
            BackColor = Color.FromArgb(58, 123, 213)
        };

        _picIcon = new PictureBox
        {
            Size = new Size(64, 64),
            Location = new Point(24, 18),
            SizeMode = PictureBoxSizeMode.StretchImage
        };
        var appIconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "app.png");
        if (File.Exists(appIconPath))
            _picIcon.Image = Image.FromFile(appIconPath);
        else
            _picIcon.Image = SystemIcons.Application.ToBitmap();

        _lblAppName = new Label
        {
            Text = "藏宝鼠",
            Font = new Font("Microsoft YaHei UI", 18, FontStyle.Bold),
            ForeColor = Color.White,
            Location = new Point(100, 18),
            AutoSize = true
        };

        _lblVersion = new Label
        {
            Text = "v1.0.0 · 桌面文件自动归档管理工具",
            Font = new Font("Microsoft YaHei UI", 9),
            ForeColor = Color.FromArgb(200, 220, 255),
            Location = new Point(100, 58),
            AutoSize = true
        };

        _headerPanel.Controls.AddRange(new Control[] { _picIcon, _lblAppName, _lblVersion });

        // === 状态信息区域 ===
        _statusPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 90,
            Padding = new Padding(24, 16, 24, 8)
        };

        _lblStatusTitle = new Label
        {
            Font = new Font("Microsoft YaHei UI", 12, FontStyle.Bold),
            Location = new Point(24, 16),
            AutoSize = true
        };

        _lblStatusDesc = new Label
        {
            Font = new Font("Microsoft YaHei UI", 9),
            ForeColor = Color.FromArgb(100, 100, 100),
            Location = new Point(24, 48),
            AutoSize = true
        };

        _statusPanel.Controls.AddRange(new Control[] { _lblStatusTitle, _lblStatusDesc });

        // === 配置信息区域 ===
        _infoPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 80,
            BackColor = Color.FromArgb(248, 249, 250),
            Padding = new Padding(24, 12, 24, 8)
        };

        _lblPath = new Label
        {
            Font = new Font("Microsoft YaHei UI", 9),
            ForeColor = Color.FromArgb(80, 80, 80),
            Location = new Point(24, 16),
            AutoSize = true
        };

        _infoPanel.Controls.Add(_lblPath);

        // === 底部按钮区域 ===
        var buttonPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 60,
            BackColor = Color.FromArgb(248, 249, 250)
        };

        _btnSettings = new Button
        {
            Text = "⚙ 打开设置",
            Font = new Font("Microsoft YaHei UI", 10),
            Size = new Size(130, 36),
            Location = new Point(140, 12),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(58, 123, 213),
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        _btnSettings.FlatAppearance.BorderSize = 0;
        _btnSettings.Click += (s, e) =>
        {
            ShouldOpenSettings = true;
            DialogResult = DialogResult.OK;
            Close();
        };

        _btnMinimize = new Button
        {
            Text = "最小化到托盘",
            Font = new Font("Microsoft YaHei UI", 10),
            Size = new Size(130, 36),
            Location = new Point(285, 12),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(108, 117, 125),
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        _btnMinimize.FlatAppearance.BorderSize = 0;
        _btnMinimize.Click += (s, e) =>
        {
            ShouldOpenSettings = false;
            DialogResult = DialogResult.Cancel;
            Close();
        };

        buttonPanel.Controls.AddRange(new Control[] { _btnSettings, _btnMinimize });

        // === 组装 ===
        Controls.Add(_infoPanel);
        Controls.Add(_statusPanel);
        Controls.Add(_headerPanel);
        Controls.Add(buttonPanel);

        ResumeLayout(false);
    }

    private void LoadStatus()
    {
        if (_config.IsEnabled && _config.HasAnyTarget())
        {
            _lblStatusTitle.Text = "● 自动归档已启用";
            _lblStatusTitle.ForeColor = Color.FromArgb(40, 167, 69);
            _lblStatusDesc.Text = "桌面新文件将自动移动到目标位置，快捷方式删除联动已激活";
        }
        else if (_config.HasAnyTarget())
        {
            _lblStatusTitle.Text = "○ 自动归档未启用";
            _lblStatusTitle.ForeColor = Color.FromArgb(255, 193, 7);
            _lblStatusDesc.Text = "已配置目标路径，但自动归档未开启；快捷方式删除联动已激活";
        }
        else
        {
            _lblStatusTitle.Text = "○ 尚未配置";
            _lblStatusTitle.ForeColor = Color.FromArgb(220, 53, 69);
            _lblStatusDesc.Text = "请先打开设置，配置文件类型和目标路径";
        }

        // 显示配置摘要
        var typeCount = _config.TypePaths.Count(k => !string.IsNullOrWhiteSpace(k.Value));
        var excludedCount = _config.ExcludedExtensions.Count;
        var defaultPath = string.IsNullOrWhiteSpace(_config.DefaultPath) ? "未设置" : _config.DefaultPath;

        _lblPath.Text = $"📁 已配置 {typeCount} 个类型映射 · 排除 {excludedCount} 种扩展名\n📂 默认归档路径：{defaultPath}";
    }
}
