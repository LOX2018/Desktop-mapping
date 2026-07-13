using System.Diagnostics;
using DesktopStorageManager.Config;
using DesktopStorageManager.Services;
using DesktopStorageManager.Utils;
using DesktopStorageManager.Watcher;

namespace DesktopStorageManager.UI;

/// <summary>
/// 软件/目录软链接迁移主界面（藏宝鼠双引擎之二，对应 viap 的核心能力）。
/// 扫描已安装应用 → 把真实数据搬到非系统盘 → 原位置建 Junction 透明指回 → 可一键恢复。
/// 与「桌面文件归档」(LinkageRecordsForm) 并列共存，互不干扰。
/// </summary>
public class AppRelocationForm : Form
{
    private readonly AppConfig _config;
    private readonly MigrationHistoryStore _store = new();
    private List<InstalledApp> _apps = new();
    private string? _driveFilter;               // null=全部，否则形如 "C"

    private DataGridView _appGrid = null!;
    private DataGridView _histGrid = null!;
    private ProgressBar _progress = null!;
    private Label _lblStatus = null!;
    private FlowLayoutPanel _filterBar = null!;
    private Label _subTitle = null!;
    private SplitContainer _split = null!;
    private bool _userMovedSplitter;
    private bool _suppressSplitterMoved;   // 程序自动设定分隔条时抑制「用户拖动」判定

    /// <summary>点击"返回主页面"按钮时触发</summary>
    public event EventHandler? RequestReturn;

    public AppRelocationForm(AppConfig config)
    {
        _config = config;
        InitializeComponent();
        Load += (_, _) => RefreshAll();
        // 在 Shown（布局完成后）设定主次比例，避免 Load 阶段设置被后续布局覆盖
        Shown += (_, _) =>
        {
            ApplyDefaultSplit();
            UpdatePublisherColumn(); // 小窗首次打开即按宽度决定「发布商」列显隐
        };
    }

    private void InitializeComponent()
    {
        Theme.Apply(this);
        Text = "软件迁移（软链接）";
        Size = new Size(1000, 700);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(960, 560);
        var icon = Theme.LoadAppIconBitmap();
        if (icon != null) Icon = Icon.FromHandle(((Bitmap)icon).GetHicon());

        // ===== 品牌头部 =====
        var header = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = Theme.Primary };
        var pic = new PictureBox
        {
            Size = new Size(44, 44),
            Location = new Point(20, 16),
            SizeMode = PictureBoxSizeMode.StretchImage,
            Image = icon
        };
        var title = new Label
        {
            Text = "软件迁移（软链接）",
            Font = Theme.FontTitle,
            ForeColor = Color.White,
            Location = new Point(76, 14),
            AutoSize = true
        };
        _subTitle = new Label
        {
            Text = "把应用安装/存储目录搬到非系统盘，原路径以 Junction 透明指回，程序无感知",
            Font = Theme.FontSubtitle,
            ForeColor = Color.White,
            Location = new Point(76, 46),
            AutoSize = true,
            AutoEllipsis = true,
            MaximumSize = new Size(800, 20)
        };
        header.Controls.AddRange(new Control[] { pic, title, _subTitle });

        // ===== 工具栏 =====
        var toolCard = new Panel { Dock = DockStyle.Top, Height = 52, Margin = new Padding(Theme.Spacing, Theme.Spacing, Theme.Spacing, 0), Padding = new Padding(10, 6, 10, 6), BackColor = Theme.BgApp };
        var toolFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty, AutoScroll = true };
        var btnReturnReloc = new Button { Text = "返回主页面", Size = new Size(100, 30), FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(22, 119, 255), Margin = new Padding(4, 2, 8, 2), Cursor = Cursors.Hand };
        btnReturnReloc.FlatAppearance.BorderSize = 0;
        btnReturnReloc.Click += (_, _) => RequestReturn?.Invoke(this, EventArgs.Empty);
        var btnScan = MakeToolBtn("扫描应用");
        btnScan.Click += (_, _) => RefreshApps();
        var btnMigrate = MakeToolBtn("迁移选中");
        btnMigrate.Click += (_, _) => MigrateSelected();
        var btnRestore = MakeToolBtn("恢复选中");
        btnRestore.Click += (_, _) => RestoreSelected();
        var btnTarget = MakeToolBtn("设置迁移目标…");
        btnTarget.Click += (_, _) => PickRelocationPath();
        btnTarget.Width = 130; // 完整显示按钮功能描述
        var btnOpen = MakeToolBtn("打开目标盘");
        btnOpen.Click += (_, _) => OpenTarget();
        toolFlow.Controls.AddRange(new Control[] { btnReturnReloc, btnScan, btnMigrate, btnRestore, btnTarget, btnOpen });
        toolCard.Controls.Add(toolFlow);

        // ===== 安装位置筛选条 =====
        _filterBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            BackColor = Theme.Surface,
            Padding = new Padding(10, 6, 10, 6),
            WrapContents = false,
            AutoScroll = true
        };
        var lblFilter = new Label
        {
            Text = "安装位置：",
            Font = Theme.FontBase(9F),
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 6, 0)
        };
        _filterBar.Controls.Add(lblFilter);

        // ===== 主体：上下两个列表 =====
        // 注：SplitterDistance / Panel1MinSize / Panel2MinSize 依赖控件实际宽度，
        // 必须等布局完成后（Shown/Resize）再设定，否则初始化阶段 SplitContainer 还未挂到窗体、
        // 宽度为默认值，会触发「SplitterDistance 必须在 Panel1MinSize 和 Width-Panel2MinSize 之间」异常。
        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            BackColor = Theme.BgApp
        };

        // 上：已安装应用
        var topPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgApp, Padding = new Padding(Theme.Spacing, 8, Theme.Spacing, 8) };
        var topTitle = new Label { Text = "已安装应用（勾选后「迁移选中」）", Font = Theme.FontSection, ForeColor = Theme.Text, Dock = DockStyle.Top, Height = 24 };
        _appGrid = BuildGrid(new[] {
            ("colChkA", "", 36),
            ("colNameA", "名称", 200),
            ("colPubA", "发布商", 160),
            ("colLocA", "安装位置", 260),
            ("colSizeA", "大小", 90),
            ("colStatusA", "状态", 90)
        }, fillColumn: "colLocA");
        // 双击"安装位置"列 → 在资源管理器中打开对应路径
        _appGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            var loc = _appGrid.Rows[e.RowIndex].Cells["colLocA"].Value?.ToString();
            if (!string.IsNullOrWhiteSpace(loc) && Directory.Exists(loc))
            {
                try { Process.Start("explorer.exe", loc); }
                catch (Exception ex) { Logger.Warn($"打开安装位置失败: {loc} - {ex.Message}"); }
            }
        };
        topPanel.Controls.Add(_appGrid);
        topPanel.Controls.Add(topTitle);
        _split.Panel1.Controls.Add(topPanel);

        // 下：迁移记录
        var botPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgApp, Padding = new Padding(Theme.Spacing, 8, Theme.Spacing, 8) };
        var botTitle = new Label { Text = "已迁移记录（勾选后可恢复）", Font = Theme.FontSection, ForeColor = Theme.Text, Dock = DockStyle.Top, Height = 24 };
        _histGrid = BuildGrid(new[] {
            ("colChkH", "", 36),
            ("colNameH", "名称", 180),
            ("colOrigH", "原路径", 240),
            ("colTgtH", "目标路径", 240),
            ("colSizeH", "大小", 80),
            ("colTimeH", "迁移时间", 130),
            ("colStatH", "状态", 80)
        }, fillColumn: "colTgtH");
        botPanel.Controls.Add(_histGrid);
        botPanel.Controls.Add(botTitle);
        _split.Panel2.Controls.Add(botPanel);

        // ===== 底部状态 + 进度 =====
        var statusPanel = new Panel { Dock = DockStyle.Bottom, Height = 40, BackColor = Theme.Surface, Padding = new Padding(12, 6, 12, 6) };
        _progress = new ProgressBar { Dock = DockStyle.Top, Height = 6, Style = ProgressBarStyle.Continuous, Visible = false };
        _lblStatus = new Label { Text = "就绪", Dock = DockStyle.Fill, Font = Theme.FontSubtitle, ForeColor = Theme.TextSecondary, AutoSize = false };
        statusPanel.Controls.Add(_lblStatus);
        statusPanel.Controls.Add(_progress);
        // 进度条覆盖在状态栏顶部
        _progress.Dock = DockStyle.Top;

        Controls.Add(statusPanel);
        Controls.Add(_split);
        Controls.Add(_filterBar);
        Controls.Add(toolCard);
        Controls.Add(header);

        Resize += (_, _) => OnFormResize();
        // 只有用户用鼠标拖动分隔条才触发 SplitterMoving；程序设定 SplitterDistance
        // 或容器最大化自动微调只触发 SplitterMoved，不触发 SplitterMoving。
        // 因此用 SplitterMoving 判定「用户手动拖过」，避免最大化时被自动调整误标记而失去比例联动。
        _split.SplitterMoving += (_, _) =>
        {
            if (_suppressSplitterMoved) return;
            _userMovedSplitter = true;
        };
        _split.SplitterMoved += (_, _) =>
        {
            if (_userMovedSplitter) KeepPanelsVisible();
        };
    }

    /// <summary>
    /// 按窗口状态设定左右面板比例：小窗（非最大化）1:1，全屏（最大化）6:4。
    /// 仅在用户未手动拖动过分隔条时生效。Panel1MinSize / Panel2MinSize 同样在此设定（依赖实际宽度，初始化阶段不可设）。
    /// </summary>
    private void ApplyDefaultSplit()
    {
        if (_split == null) return;
        int span = _split.Orientation == Orientation.Vertical ? _split.Width : _split.Height;
        int avail = span - _split.SplitterWidth;
        if (avail <= 0) return;
        const int p1Min = 220;   // 主功能「已安装应用」保证可见
        const int p2Min = 470;   // 已迁移记录：至少放下 勾选36+名称180+原路径240≈456 + 边距/滚动条，确保名称与原路径基本可见（同时满足小窗 1:1）
        // 窗口太窄时（理论上受 MinimumSize=960 约束不会到这步）跳过，避免同样触发校验异常
        if (avail < p1Min + p2Min) return;
        _suppressSplitterMoved = true;
        try
        {
            _split.Panel1MinSize = p1Min;
            _split.Panel2MinSize = p2Min;
            // 小窗左右 1:1；全屏左:右 = 6.4:3.6
            double ratio = (this.WindowState == FormWindowState.Maximized) ? 0.64 : 0.50;
            int desiredP1 = (int)(avail * ratio);
            int p1 = Math.Clamp(desiredP1, p1Min, avail - p2Min);
            _split.SplitterDistance = p1;
        }
        finally
        {
            _suppressSplitterMoved = false;
        }
    }

    /// <summary>
    /// 窗口尺寸变化时的自适应：保证上下两个面板都不被压没，副标题超宽省略。
    /// </summary>
    private void OnFormResize()
    {
        if (!_userMovedSplitter) ApplyDefaultSplit();
        else KeepPanelsVisible();
        UpdatePublisherColumn();
        if (_subTitle != null)
            _subTitle.MaximumSize = new Size(Math.Max(160, Width - 100), 20);
    }

    /// <summary>
    /// 按窗口的「小窗/全屏」状态显隐「发布商」列：
    /// 非最大化（小窗，含默认启动尺寸）时隐藏，最大化（全屏）后展示。
    /// 与右上角「全屏/小窗」开关直接对应，而非按像素宽度判断。
    /// </summary>
    private void UpdatePublisherColumn()
    {
        if (_appGrid == null) return;
        var col = _appGrid.Columns["colPubA"];
        if (col == null) return;
        bool show = this.WindowState == FormWindowState.Maximized;
        if (col.Visible != show) col.Visible = show;
    }

    /// <summary>
    /// 约束分隔条，使上下面板均不小于各自最小尺寸（小窗模式下主功能仍可见）。
    /// </summary>
    private void KeepPanelsVisible()
    {
        if (_split == null) return;
        int span = _split.Orientation == Orientation.Vertical ? _split.Width : _split.Height;
        int avail = span - _split.SplitterWidth;
        int maxP1 = avail - _split.Panel2MinSize;
        int minP1 = _split.Panel1MinSize;
        if (maxP1 < minP1) return; // 过小则不强行
        if (_split.SplitterDistance > maxP1) _split.SplitterDistance = maxP1;
        else if (_split.SplitterDistance < minP1) _split.SplitterDistance = minP1;
    }

    private static Button MakeToolBtn(string text)
    {
        var btn = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Theme.Text,
            Font = Theme.FontBase(9F),
            BackColor = Theme.Surface,
            Margin = new Padding(4, 2, 4, 2),
            Size = new Size(88, 30),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderColor = Theme.Border;
        btn.FlatAppearance.MouseOverBackColor = Theme.FillHover;
        return btn;
    }

    private static DataGridView BuildGrid((string Name, string Header, int Width)[] cols, string? fillColumn = null)
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            ReadOnly = false,
            RowHeadersVisible = false,
            BackgroundColor = Theme.Surface,
            BorderStyle = BorderStyle.FixedSingle,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            Font = Theme.FontBase(9F)
        };
        Theme.StyleDataGridView(grid);
        foreach (var (name, header, width) in cols)
        {
            if (name.EndsWith("ChkA") || name.EndsWith("ChkH"))
            {
                var chk = new DataGridViewCheckBoxColumn { Name = name, HeaderText = header, Width = width, ReadOnly = false };
                grid.Columns.Add(chk);
            }
            else if (name == fillColumn)
            {
                // 填充列：吸收网格剩余宽度，消除右侧留白
                var col = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, ReadOnly = true };
                col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                col.FillWeight = 1;
                col.MinimumWidth = Math.Min(width, 120);
                grid.Columns.Add(col);
            }
            else
            {
                var col = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, Width = width, ReadOnly = true };
                grid.Columns.Add(col);
            }
        }
        return grid;
    }

    // ---------- 数据刷新 ----------

    private void RefreshAll()
    {
        RefreshApps();
        RefreshHistory();
    }

    private void RefreshApps()
    {
        try
        {
            _apps = AppScanner.Scan();
        }
        catch (Exception ex)
        {
            Logger.Error("扫描应用失败", ex);
            _apps = new List<InstalledApp>();
        }
        BuildDriveFilters();
        RenderApps();
        SetStatus($"扫描到 {_apps.Count} 个已安装应用");
    }

    /// <summary>
    /// 依据扫描结果动态生成盘符筛选按钮（全部 / C盘 / D盘 / X盘…）。
    /// </summary>
    private void BuildDriveFilters()
    {
        // 清除除首个「安装位置：」标签外的旧按钮
        for (int i = _filterBar.Controls.Count - 1; i >= 1; i--)
            _filterBar.Controls.RemoveAt(i);

        // 统计各盘符应用数量
        var counts = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in _apps)
        {
            var d = GetDriveLetter(app.InstallLocation);
            if (d == null) continue;
            counts[d] = counts.TryGetValue(d, out var c) ? c + 1 : 1;
        }

        // 若当前筛选的盘已不存在，重置为全部
        if (_driveFilter != null && !counts.ContainsKey(_driveFilter))
            _driveFilter = null;

        _filterBar.Controls.Add(MakeFilterBtn("全部", null, _apps.Count));
        foreach (var kv in counts)
            _filterBar.Controls.Add(MakeFilterBtn($"{kv.Key}盘", kv.Key, kv.Value));
    }

    private Button MakeFilterBtn(string text, string? drive, int count)
    {
        bool active = _driveFilter == drive;
        var btn = new Button
        {
            Text = count > 0 ? $"{text} ({count})" : text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlatStyle = FlatStyle.Flat,
            Font = Theme.FontBase(9F),
            Margin = new Padding(3, 2, 3, 2),
            Padding = new Padding(8, 2, 8, 2),
            BackColor = active ? Theme.Primary : Theme.Surface,
            ForeColor = active ? Color.White : Theme.Text,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderColor = active ? Theme.Primary : Theme.Border;
        btn.FlatAppearance.BorderSize = 1;
        btn.Click += (_, _) =>
        {
            _driveFilter = drive;
            BuildDriveFilters();   // 刷新按钮高亮
            RenderApps();
        };
        return btn;
    }

    /// <summary>
    /// 依据当前盘符筛选渲染应用列表。
    /// </summary>
    private void RenderApps()
    {
        _appGrid.Rows.Clear();
        int shown = 0;
        foreach (var app in _apps)
        {
            if (_driveFilter != null && !string.Equals(GetDriveLetter(app.InstallLocation), _driveFilter, StringComparison.OrdinalIgnoreCase))
                continue;
            bool migrated = _store.IsActiveOriginal(app.InstallLocation);
            var row = new DataGridViewRow();
            row.CreateCells(_appGrid, false, app.Name, app.Publisher, app.InstallLocation,
                FormatSize(app.EstimatedSize), migrated ? "已迁移" : "可迁移");
            row.Tag = app;
            if (migrated) row.DefaultCellStyle.ForeColor = Theme.TextTertiary;
            _appGrid.Rows.Add(row);
            shown++;
        }
        if (_driveFilter != null)
            SetStatus($"{_driveFilter} 盘：显示 {shown} / {_apps.Count} 个应用");
    }

    /// <summary>
    /// 提取安装路径的盘符（大写字母，如 "C"）；无法识别返回 null。
    /// </summary>
    private static string? GetDriveLetter(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || root.Length < 2 || root[1] != ':') return null;
            return char.ToUpperInvariant(root[0]).ToString();
        }
        catch { return null; }
    }

    private void RefreshHistory()
    {
        _histGrid.Rows.Clear();
        foreach (var r in _store.GetAll())
        {
            var row = new DataGridViewRow();
            row.CreateCells(_histGrid, false, r.Name, r.OriginalPath, r.TargetPath,
                FormatSize(r.SizeBytes), r.MigratedAt.ToString("yyyy-MM-dd HH:mm"),
                r.Active ? "活跃" : "已恢复");
            row.Tag = r;
            if (!r.Active) row.DefaultCellStyle.ForeColor = Theme.TextTertiary;
            _histGrid.Rows.Add(row);
        }
    }

    // ---------- 操作 ----------

    private void MigrateSelected()
    {
        var targets = new List<InstalledApp>();
        foreach (DataGridViewRow row in _appGrid.Rows)
        {
            if (row.Cells["colChkA"].Value is true && row.Tag is InstalledApp app &&
                !_store.IsActiveOriginal(app.InstallLocation))
                targets.Add(app);
        }
        if (targets.Count == 0)
        {
            MessageBox.Show("请勾选要迁移的、且尚未迁移的应用。", "软件迁移", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (string.IsNullOrWhiteSpace(_config.RelocationPath) && !PickRelocationPath())
            return;

        var res = MessageBox.Show(
            $"将把选中的 {targets.Count} 个应用迁移到：\n{_config.RelocationPath}\n\n原安装位置将建立 Junction 透明指回，程序无需重装。是否继续？",
            "软件迁移", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (res != DialogResult.Yes) return;

        SetBusy(true);
        Task.Run(() =>
        {
            foreach (var app in targets)
            {
                var svc = new AppMigrationService();
                svc.Progress += OnProgress;
                svc.Completed += OnOneCompleted;
                try { svc.Migrate(app.Name, app.InstallLocation, _config.RelocationPath, CancellationToken.None); }
                catch (Exception ex) { Logger.Error("迁移线程异常", ex); }
                finally { svc.Progress -= OnProgress; svc.Completed -= OnOneCompleted; }
            }
            Invoke(() => { SetBusy(false); RefreshAll(); });
        });
    }

    private void RestoreSelected()
    {
        var recs = new List<MigrationRecord>();
        foreach (DataGridViewRow row in _histGrid.Rows)
        {
            if (row.Cells["colChkH"].Value is true && row.Tag is MigrationRecord r && r.Active)
                recs.Add(r);
        }
        if (recs.Count == 0)
        {
            MessageBox.Show("请勾选要恢复的活跃迁移记录。", "恢复迁移", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var res = MessageBox.Show(
            $"将把选中的 {recs.Count} 个应用恢复回原安装位置（删除 Junction + 移回数据）。是否继续？",
            "恢复迁移", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (res != DialogResult.Yes) return;

        SetBusy(true);
        Task.Run(() =>
        {
            foreach (var rec in recs)
            {
                var svc = new AppMigrationService();
                svc.Progress += OnProgress;
                svc.Completed += OnOneCompleted;
                try { svc.Restore(rec, CancellationToken.None); }
                catch (Exception ex) { Logger.Error("恢复线程异常", ex); }
                finally { svc.Progress -= OnProgress; svc.Completed -= OnOneCompleted; }
            }
            Invoke(() => { SetBusy(false); RefreshAll(); });
        });
    }

    private bool PickRelocationPath()
    {
        using var dlg = new FolderBrowserDialog { Description = "选择软件迁移的目标根路径（建议非系统盘）" };
        if (!string.IsNullOrWhiteSpace(_config.RelocationPath)) dlg.SelectedPath = _config.RelocationPath;
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        _config.RelocationPath = dlg.SelectedPath;
        ConfigManager.Save(_config);
        SetStatus($"迁移目标已设置为：{_config.RelocationPath}");
        return true;
    }

    private void OpenTarget()
    {
        if (string.IsNullOrWhiteSpace(_config.RelocationPath)) { PickRelocationPath(); return; }
        try { Process.Start("explorer.exe", _config.RelocationPath); }
        catch (Exception ex) { Logger.Warn($"打开目标盘失败: {ex.Message}"); }
    }

    // ---------- 进度/状态 ----------

    private void OnProgress(string current, long copied, long total, string message)
    {
        if (InvokeRequired) { Invoke(() => OnProgress(current, copied, total, message)); return; }
        _progress.Visible = true;
        _progress.Value = total <= 0 ? 0 : (int)Math.Min(100, copied * 100 / total);
        _lblStatus.Text = message;
    }

    private void OnOneCompleted(string message, bool success)
    {
        if (InvokeRequired) { Invoke(() => OnOneCompleted(message, success)); return; }
        _lblStatus.Text = message;
        _progress.Visible = false;
        _progress.Value = 0;
    }

    private void SetBusy(bool busy)
    {
        if (InvokeRequired) { Invoke(() => SetBusy(busy)); return; }
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
    }

    private void SetStatus(string text)
    {
        if (InvokeRequired) { Invoke(() => SetStatus(text)); return; }
        _lblStatus.Text = text;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "-";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int i = 0; double v = bytes;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return $"{v:F1} {units[i]}";
    }
}
