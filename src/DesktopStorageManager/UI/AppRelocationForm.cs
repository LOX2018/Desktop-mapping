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
    private Button _btnMigrate = null!;
    private Button _btnRestore = null!;
    private Panel _adminPanel = null!;
    private Label _lblStatus = null!;
    private FlowLayoutPanel _filterBar = null!;
    private Label _subTitle = null!;
    private SplitContainer _split = null!;
    private bool _userMovedSplitter;
    private bool _suppressSplitterMoved;   // 程序自动设定分隔条时抑制「用户拖动」判定
    private readonly List<(string Msg, bool Ok)> _batchResults = new();  // 批量操作的结果，用于结束弹窗汇总
    private readonly Dictionary<DataGridView, bool> _gridSelectAll = new(); // 各表格的全选复选框状态

    /// <summary>点击"返回主页面"按钮时触发</summary>
    public event EventHandler? RequestReturn;

    public AppRelocationForm(AppConfig config)
    {
        _config = config;
        InitializeComponent();
        Load += (_, _) =>
        {
            Logger.Info("[迁移] Load 事件触发");
            // 关键修复：本窗体既可作为独立窗体（托盘「软件迁移」）打开，
            // 也作为 LinkageRecordsForm 的内嵌子页（TopLevel=false）打开。
            // 内嵌子窗体的 Shown 事件【不会触发】，故初始化放 Load（两种宿主都触发）。
            // 迁移记录刷新【最优先且独立】，不依赖布局/扫描；即便 InitChrome/RefreshApps
            // 异常，记录表格也必然渲染，避免「表格空白」。
            try { RefreshHistory(); }
            catch (Exception ex) { Logger.Error("[迁移] Load-RefreshHistory 异常", ex); }
            try { InitChrome(); }
            catch (Exception ex) { Logger.Error("[迁移] Load-InitChrome 异常", ex); }
            try { RefreshApps(); }
            catch (Exception ex) { Logger.Error("[迁移] Load-RefreshApps 异常", ex); }

            // 防御：部分宿主（如内嵌 TopLevel=false 子窗体）在 Load 时控件尚未完成布局，
            // 此时添加的网格行可能未及时绘制、且后续无重绘而长期空白。
            // BeginInvoke 把刷新推迟到本帧布局完成后执行，确保记录行真正可见。
            this.BeginInvoke(new Action(() =>
            {
                try { RefreshHistory(); }
                catch (Exception ex) { Logger.Error("[迁移] BeginInvoke-RefreshHistory 异常", ex); }
            }));
        };
        // 独立窗体在 Load 时尺寸可能尚未最终确定，Shown 阶段再补一次（幂等）。
        // 内嵌子窗体 Shown 不触发，已由 Load 覆盖，无妨。
        Shown += (_, _) =>
        {
            try { InitChrome(); }
            catch (Exception ex) { Logger.Error("[迁移] Shown-InitChrome 异常", ex); }
            // 布局稳定后再确保记录渲染一次（防御 Load 阶段控件尚未就绪导致未绘制）
            try { RefreshHistory(); }
            catch (Exception ex) { Logger.Error("[迁移] Shown-RefreshHistory 异常", ex); }
        };
        // 每次窗体被激活/切入前台都刷新一次历史：覆盖内嵌子窗体切回、独立窗体重新聚焦等
        // 场景，确保「软件迁移」页任何一次可见都必然刷新记录，杜绝空白。
        this.Activated += (_, _) =>
        {
            try { RefreshHistory(); }
            catch (Exception ex) { Logger.Error("[迁移] Activated-RefreshHistory 异常", ex); }
        };
    }

    /// <summary>
    /// 布局与权限初始化：设定主次面板比例、按窗口状态决定「发布商」列显隐、按管理员权限决定提示条。
    /// 原先仅挂在 Shown 上，内嵌（TopLevel=false）子窗体不会触发 Shown，故移到 Load 也调用。
    /// </summary>
    private void InitChrome()
    {
        ApplyDefaultSplit();
        UpdatePublisherColumn(); // 小窗首次打开即按宽度决定「发布商」列显隐
        ApplyAdminState();       // 依据管理员权限决定提示条与按钮可用性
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
        // 副标题说明 Junction 透明性，避免用户误以为「原路径还有文件 = 没迁走」
        _subTitle = new Label
        {
            Text = "数据搬到目标盘后，原路径变为 Junction（看起来仍像文件夹，实为指向目标）。列表「已迁移记录」可一键恢复",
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
        _btnMigrate = MakeToolBtn("迁移选中");
        _btnMigrate.Click += (_, _) => MigrateSelected();
        _btnRestore = MakeToolBtn("恢复选中");
        _btnRestore.Click += (_, _) => RestoreSelected();
        var btnTarget = MakeToolBtn("设置迁移目标…");
        btnTarget.Click += (_, _) => PickRelocationPath();
        btnTarget.Width = 130; // 完整显示按钮功能描述
        var btnOpen = MakeToolBtn("打开目标盘");
        btnOpen.Click += (_, _) => OpenTarget();
        var btnDeleteRecord = MakeToolBtn("删除记录");
        Theme.StyleDangerButton(btnDeleteRecord);
        btnDeleteRecord.Click += (_, _) => DeleteSelected();
        toolFlow.Controls.AddRange(new Control[] { btnReturnReloc, btnScan, _btnMigrate, _btnRestore, btnTarget, btnOpen, btnDeleteRecord });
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

        // 为两个表格的复选框列表头添加全选复选框
        SetupSelectAllHeader(_appGrid);
        SetupSelectAllHeader(_histGrid);

        // ===== 底部状态 + 进度 =====
        var statusPanel = new Panel { Dock = DockStyle.Bottom, Height = 40, BackColor = Theme.Surface, Padding = new Padding(12, 6, 12, 6) };
        _progress = new ProgressBar { Dock = DockStyle.Top, Height = 6, Style = ProgressBarStyle.Continuous, Visible = false };
        _lblStatus = new Label { Text = "就绪", Dock = DockStyle.Fill, Font = Theme.FontSubtitle, ForeColor = Theme.TextSecondary, AutoSize = false };
        statusPanel.Controls.Add(_lblStatus);
        statusPanel.Controls.Add(_progress);
        // 进度条覆盖在状态栏顶部
        _progress.Dock = DockStyle.Top;

        // ===== 管理员权限提示条（非管理员时显示，禁用迁移/恢复）=====
        _adminPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 42,
            BackColor = Color.FromArgb(255, 244, 206),
            Padding = new Padding(10, 0, 10, 0),
            Visible = false
        };
        var adminFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = Padding.Empty
        };
        var adminLbl = new Label
        {
            Text = "⚠ 软件迁移需管理员权限（移动系统目录并创建软链接）。当前为普通权限，迁移/恢复已禁用。",
            Font = Theme.FontBase(9F),
            ForeColor = Color.FromArgb(120, 80, 0),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 11, 8, 0)
        };
        var btnElevate = new Button
        {
            Text = "以管理员身份运行",
            Size = new Size(132, 26),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(22, 119, 255),
            ForeColor = Color.White,
            Margin = new Padding(0, 8, 0, 0),
            Cursor = Cursors.Hand
        };
        btnElevate.FlatAppearance.BorderSize = 0;
        btnElevate.Click += (_, _) => ElevateAndRestart();
        adminFlow.Controls.Add(adminLbl);
        adminFlow.Controls.Add(btnElevate);
        _adminPanel.Controls.Add(adminFlow);

        // Dock 布局顺序关键：必须先 Add Fill，再 Add Bottom/Top。
        // WinForms 按 z-order 从前到后布局，后 Add 的控件先处理并缩小剩余区域；
        // 若先 Add statusPanel 再 Add _split，Fill 会占满整块剩余区，Bottom 状态栏会叠在
        // SplitContainer 底部，把两个表格的末行永久挡住。
        Controls.Add(_split);
        Controls.Add(statusPanel);
        Controls.Add(_filterBar);
        Controls.Add(_adminPanel);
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

    /// <summary>
    /// 依据当前进程是否管理员，决定是否显示「需要管理员权限」提示条并启用迁移/恢复按钮。
    /// 软件迁移必须管理员：移动系统目录 + 创建 NTFS 重解析点（Junction）都要求提权，
    /// 否则会在移动源目录时抛 Access is denied 而根本无法迁移。
    /// </summary>
    private void ApplyAdminState()
    {
        bool admin = AdminHelper.IsRunningAsAdmin();
        _adminPanel.Visible = !admin;
        _btnMigrate.Enabled = admin;
        _btnRestore.Enabled = admin;
    }

    /// <summary>
    /// 以管理员身份重启本程序并打开「软件迁移」页。重启前先释放单实例互斥锁，
    /// 确保提权后的新进程能正常获取锁；随后退出当前（非管理员）实例。
    /// </summary>
    private void ElevateAndRestart()
    {
        if (AdminHelper.RestartAsAdmin("--migrate"))
        {
            Program.ReleaseSingleInstance();
            Application.Exit();
        }
        else
        {
            MessageBox.Show("无法以管理员身份启动。请手动右键「藏宝鼠」程序，选择「以管理员身份运行」，再使用软件迁移。",
                "软件迁移", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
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
            Font = Theme.FontBase(9F),
            // 只保留垂直滚动条：避免出现水平滚动条遮挡表格末行。
            // 原因为：行数多→垂直滚动条出现→挤占客户区宽度→固定列总宽超限→水平滚动条冒出并压住末行底部。
            ScrollBars = ScrollBars.Vertical
        };
        Theme.StyleDataGridView(grid);
        foreach (var (name, header, width) in cols)
        {
            DataGridViewColumn col;
            if (name.EndsWith("ChkA") || name.EndsWith("ChkH"))
            {
                col = new DataGridViewCheckBoxColumn { Name = name, HeaderText = header, ReadOnly = false };
            }
            else
            {
                col = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, ReadOnly = true };
            }
            // 全部列采用 Fill 模式，以传入的 width 作为相对权重（FillWeight），
            // 保证列间比例稳定且列总宽始终等于网格客户区宽度（含垂直滚动条占用的宽度也会自动扣减），
            // 因此无论窗口宽窄、是否出现垂直滚动条，都不会再触发水平滚动条遮挡末行。
            col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            col.FillWeight = Math.Max(width, 1);
            grid.Columns.Add(col);
        }
        return grid;
    }

    // ---------- 表头全选复选框 ----------
    /// <summary>
    /// 为指定表格的复选框列表头挂接绘制与点击事件，实现表头复选框全选/取消全选所有行。
    /// </summary>
    private void SetupSelectAllHeader(DataGridView grid)
    {
        _gridSelectAll[grid] = false;
        grid.Paint += (_, e) => PaintSelectAllHeader(grid, e.Graphics);
        grid.CellMouseClick += (_, e) => OngridSelectAllHeaderMouseClick(grid, e);
    }
    private void PaintSelectAllHeader(DataGridView grid, Graphics g)
    {
        if (!_gridSelectAll.TryGetValue(grid, out var all) || grid.Columns.Count == 0) return;
        var col = grid.Columns[0];
        var rect = grid.GetCellDisplayRectangle(col.Index, -1, false);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        const int boxSize = 14;
        int x = rect.X + (rect.Width - boxSize) / 2;
        int y = rect.Y + (rect.Height - boxSize) / 2;
        g.FillRectangle(new SolidBrush(Color.FromArgb(250, 250, 250)), x, y, boxSize, boxSize);
        using var pen = new Pen(Theme.Border);
        g.DrawRectangle(pen, x, y, boxSize, boxSize);
        if (all)
        {
            // 绘制对勾
            using var checkPen = new Pen(Theme.Primary, 2);
            g.DrawLine(checkPen, x + 3, y + 7, x + 6, y + 10);
            g.DrawLine(checkPen, x + 6, y + 10, x + 11, y + 4);
        }
    }
    private void OngridSelectAllHeaderMouseClick(DataGridView grid, DataGridViewCellMouseEventArgs e)
    {
        if (e.RowIndex != -1 || e.ColumnIndex != 0) return;
        var rect = grid.GetCellDisplayRectangle(e.ColumnIndex, -1, false);
        if (!rect.Contains(e.Location)) return;
        // 取出各行原本勾选的复选框状态，只要有一行未勾选就视为「全选」；
        // 只有全部都勾了才「取消全选」。
        bool currentlyAll = true;
        foreach (DataGridViewRow row in grid.Rows)
        {
            if (row.Cells[0].Value is not true) { currentlyAll = false; break; }
        }
        bool target = !currentlyAll;
        _gridSelectAll[grid] = target;
        grid.InvalidateCell(0, -1);
        SuspendLayout();
        foreach (DataGridViewRow row in grid.Rows)
        {
            row.Cells[0].Value = target;
        }
        ResumeLayout();
    }

    // ---------- 数据刷新 ----------

    private void RefreshAll()
    {
        // 先渲染迁移记录：只依赖本地 JSON，稳定且快速。原先 RefreshApps 排在前面，
        // 而 RefreshApps 中的 BuildDriveFilters/RenderApps/SetStatus 不在 try/catch 内，
        // 开机后 AppScanner.Scan() 若因环境异常抛错会中断整个 RefreshAll，
        // 导致 RefreshHistory 不执行、迁移记录表格空白。现改为记录优先且各自独立 try/catch。
        try { RefreshHistory(); }
        catch (Exception ex) { Logger.Error("刷新迁移记录失败", ex); }

        try { RefreshApps(); }
        catch (Exception ex) { Logger.Error("刷新已安装应用失败", ex); }
    }

    private void RefreshApps()
    {
        _store.Reload(); // 同步「已迁移」状态标记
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
        _store.Reload(); // 与 Migrate/Restore 侧独立 Store 写盘对齐
        var all = _store.GetAll();
        Logger.Info($"[迁移] RefreshHistory 读到记录数={all.Count}");
        _histGrid.Rows.Clear();
        foreach (var r in all)
        {
            var row = new DataGridViewRow();
            row.CreateCells(_histGrid, false, r.Name, r.OriginalPath, r.TargetPath,
                FormatSize(r.SizeBytes), r.MigratedAt.ToString("yyyy-MM-dd HH:mm"),
                r.Active ? "活跃" : "已恢复");
            row.Tag = r;
            if (!r.Active) row.DefaultCellStyle.ForeColor = Theme.TextTertiary;
            _histGrid.Rows.Add(row);
        }
        Logger.Info($"[迁移] RefreshHistory 已添加行数={_histGrid.Rows.Count}");
    }

    // ---------- 操作 ----------

    /// <summary>
    /// 删除「已迁移记录」中勾选的历史记录（仅移除记录，不触碰磁盘数据）。
    /// </summary>
    private void DeleteSelected()
    {
        var recs = new List<MigrationRecord>();
        foreach (DataGridViewRow row in _histGrid.Rows)
        {
            if (row.Cells["colChkH"].Value is true && row.Tag is MigrationRecord r)
                recs.Add(r);
        }
        if (recs.Count == 0)
        {
            MessageBox.Show("请勾选要删除的迁移记录。", "删除记录", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var res = MessageBox.Show(
            $"确定要删除选中的 {recs.Count} 条迁移记录吗？\n\n仅删除记录条目，不会删除磁盘上的文件或 Junction。",
            "删除记录", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (res != DialogResult.Yes) return;
        foreach (var r in recs) _store.Remove(r.Id);
        RefreshHistory();
        SetStatus($"已删除 {recs.Count} 条迁移记录");
    }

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

        // ---- 迁移前危险路径预检（对应 viap 的 check_dangerous_path）----
        // BLOCKED 绝对拦截（系统/驱动/浏览器核心）；WARNING 弹确认，用户可取消跳过。
        _batchResults.Clear();
        var toMigrate = new List<InstalledApp>();
        foreach (var app in targets)
        {
            var (lvl, reason) = AppMigrationService.CheckDangerousPath(app.InstallLocation, app.Name);
            if (lvl == DangerLevel.Blocked)
            {
                RecordResult($"已跳过（{reason}）：{app.Name}", false);
                continue;
            }
            if (lvl == DangerLevel.Warning)
            {
                var wr = MessageBox.Show(
                    $"「{app.Name}」{reason}，仍要迁移吗？\n建议在确认该软件已关闭、数据可重新指向后再继续。",
                    "高危路径确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (wr != DialogResult.Yes)
                {
                    RecordResult($"已跳过（用户取消高危迁移）：{app.Name}", false);
                    continue;
                }
            }
            toMigrate.Add(app);
        }
        if (toMigrate.Count == 0)
        {
            ShowBatchSummary();
            return;
        }

        SetBusy(true);
        Task.Run(() =>
        {
            foreach (var app in toMigrate)
            {
                var svc = new AppMigrationService();
                svc.Progress += OnProgress;
                svc.Completed += OnOneCompleted;
                try { svc.Migrate(app.Name, app.InstallLocation, _config.RelocationPath, CancellationToken.None); }
                catch (Exception ex) { Logger.Error("迁移线程异常", ex); RecordResult($"迁移异常：{app.Name}（{ex.Message}）", false); }
                finally { svc.Progress -= OnProgress; svc.Completed -= OnOneCompleted; }
            }
            Invoke(() => { SetBusy(false); RefreshAll(); ShowBatchSummary(); });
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

        _batchResults.Clear();
        SetBusy(true);
        Task.Run(() =>
        {
            foreach (var rec in recs)
            {
                var svc = new AppMigrationService();
                svc.Progress += OnProgress;
                svc.Completed += OnOneCompleted;
                try { svc.Restore(rec, CancellationToken.None); }
                catch (Exception ex) { Logger.Error("恢复线程异常", ex); RecordResult($"恢复异常：{rec.Name}（{ex.Message}）", false); }
                finally { svc.Progress -= OnProgress; svc.Completed -= OnOneCompleted; }
            }
            Invoke(() => { SetBusy(false); RefreshAll(); ShowBatchSummary(); });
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
        RecordResult(message, success);
    }

    /// <summary>线程安全地记录一条迁移/恢复结果（供结束时的汇总弹窗使用）。</summary>
    private void RecordResult(string message, bool success)
    {
        lock (_batchResults) _batchResults.Add((message, success));
    }

    /// <summary>
    /// 批量操作结束后，用弹窗清晰告知用户成功/失败汇总，避免只看一闪而过的状态栏而不知结果。
    /// </summary>
    private void ShowBatchSummary()
    {
        List<(string Msg, bool Ok)> results;
        lock (_batchResults)
        {
            results = _batchResults.ToList();
            _batchResults.Clear();
        }
        if (results.Count == 0)
        {
            MessageBox.Show("未执行任何迁移/恢复操作。", "软件迁移", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        int ok = results.Count(r => r.Ok);
        int fail = results.Count - ok;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"本次共处理 {results.Count} 个：成功 {ok} 个，失败 {fail} 个。");
        sb.AppendLine();
        foreach (var r in results)
            sb.AppendLine($"{(r.Ok ? "✔ " : "✘ ")}{r.Msg}");
        if (fail > 0)
            sb.AppendLine("\n失败项通常因文件被占用/无权限（请关闭占用程序后重试），或源正在被其它进程使用。");
        MessageBox.Show(sb.ToString(), fail == 0 ? "软件迁移完成" : "软件迁移结果",
            MessageBoxButtons.OK, fail == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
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
