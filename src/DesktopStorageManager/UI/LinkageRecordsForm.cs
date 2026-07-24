using System.Diagnostics;
using DesktopStorageManager.Config;
using DesktopStorageManager.Services;
using DesktopStorageManager.Utils;
using DesktopStorageManager.Watcher;

namespace DesktopStorageManager.UI;

/// <summary>
/// 联动记录可视化主界面（双击托盘后的主界面）：手写统一主题，标准 WinForms 控件构建。
/// 品牌头部 + 统计卡片 + 工具栏 + 表格 + 状态栏。
/// </summary>
public class LinkageRecordsForm : Form
{
    private DataGridView _dgv = null!;
    private Panel _content = null!;
    private Panel _hostPanel = null!;      // 内容宿主面板
    private Panel _statPanel = null!;      // 统计卡片
    private FlowLayoutPanel _toolStrip = null!;  // 工具栏
    private Panel _diskPanel = null!;      // 磁盘使用率
    private Panel _statusBar = null!;      // 底部状态栏
    private Label _lblStatus = null!;     // 底部状态栏（完整统计文本）

    // 内嵌子页面
    private SettingsForm? _embeddedSettings;
    private AppRelocationForm? _embeddedRelocation;
    private readonly ShortcutIndexStore _store = new();
    private readonly AppConfig _config;
    private readonly ConfigManager _configManager;
    private readonly Action? _onSettingsApplied;
    private readonly OperationService _op = new();
    private readonly string _desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private LinkageManageForm? _embeddedManage; // 内嵌的「管理联动记录」页：切换显示，不弹独立窗体

    private Label _statTotal = null!;
    private Label _statValid = null!;
    private Label _statInvalid = null!;
    private Label _statShortcutMissing = null!;

    // 统计卡片引用（数字 + 标签），用于按卡片宽度自适应缩放数字字号，避免窄宽度溢出
    private readonly List<(CardPanel card, Label num, Label cap)> _statCards = new();

    // 品牌头部（由欢迎页融入）：图标 / 名称 / 版本 + 状态与配置摘要
    private Panel _headerPanel = null!;
    private PictureBox _picIcon = null!;
    private Label _lblAppName = null!;
    private Label _lblVersion = null!;
    private Label _lblHeaderStatus = null!;
    private Label _lblHeaderStatusDesc = null!;
    private Label _lblHeaderConfig = null!;     // 配置摘要：显示在底部状态栏右侧

    public LinkageRecordsForm(AppConfig config, ConfigManager configManager, Action? onSettingsApplied = null)
    {
        _config = config;
        _configManager = configManager;
        _onSettingsApplied = onSettingsApplied;
        InitializeComponent();
        Load += (_, _) => RefreshData();
    }

    private void InitializeComponent()
    {
        Theme.Apply(this);
        Text = "清新C盘体验";
        Size = new Size(1000, 700);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(680, 420);
        var icon = Theme.LoadAppIconBitmap();
        if (icon != null) Icon = Icon.FromHandle(((Bitmap)icon).GetHicon());

        // ===== 统计卡片区 =====
        _statPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 108,
            BackColor = Theme.BgApp,
            Padding = new Padding(Theme.Spacing, 12, Theme.Spacing, 12)
        };
        var statPanel = _statPanel;
        var statTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = Theme.BgApp
        };
        statTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        statTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        statTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        statTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        statTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var (totalNum, totalCard) = MakeStatCard("总联动记录", Theme.Text);
        var (validNum, validCard) = MakeStatCard("有效", Theme.Success);
        var (invalidNum, invalidCard) = MakeStatCard("目标缺失", Theme.Danger);
        var (missingNum, missingCard) = MakeStatCard("快捷方式缺失", Theme.Warning);
        _statTotal = totalNum;
        _statValid = validNum;
        _statInvalid = invalidNum;
        _statShortcutMissing = missingNum;
        statTable.Controls.Add(totalCard, 0, 0);
        statTable.Controls.Add(validCard, 1, 0);
        statTable.Controls.Add(invalidCard, 2, 0);
        statTable.Controls.Add(missingCard, 3, 0);
        statPanel.Controls.Add(statTable);

        // ===== 品牌头部（由欢迎页融入：图标 / 名称 / 版本 + 状态与配置摘要）=====
        _headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 84,
            BackColor = Theme.Primary
        };

        var brandPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = 360,   // 加宽以容纳完整版本文本（避免被右边界裁切遮挡）
            BackColor = Theme.Primary
        };
        _picIcon = new PictureBox
        {
            Size = new Size(48, 48),
            Location = new Point(20, 18),
            SizeMode = PictureBoxSizeMode.StretchImage,
            Image = icon
        };
        _lblAppName = new Label
        {
            Text = "藏宝鼠",
            Font = Theme.FontTitle,
            ForeColor = Color.White,
            Location = new Point(80, 16),
            AutoSize = true
        };
        _lblVersion = new Label
        {
            Text = "v2.56 · 洛克斯个人开发",
            Font = Theme.FontSubtitle,
            ForeColor = Color.FromArgb(210, 224, 255),
            Location = new Point(80, 54),
            AutoSize = true
        };
        brandPanel.Controls.AddRange(new Control[] { _picIcon, _lblAppName, _lblVersion });

        var infoPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Primary,
            Padding = new Padding(0, 16, 16, 12)
        };
        // 状态 + 描述放进同一右对齐堆叠容器：描述始终位于状态正下方（避免各自绝对定位导致错位）
        var statusStack = new TableLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            BackColor = Theme.Primary,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0)
        };
        // 第一行固定高度 38，使状态(y=16)与描述(y=54)分别对齐左侧的“藏宝鼠”与版本文本
        statusStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        statusStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _lblHeaderStatus = new Label
        {
            AutoSize = true,
            Font = Theme.FontSection,
            ForeColor = Color.White,
            Anchor = AnchorStyles.Right | AnchorStyles.Top
        };
        _lblHeaderStatusDesc = new Label
        {
            AutoSize = true,
            Font = Theme.FontSubtitle,
            ForeColor = Color.FromArgb(224, 232, 255),
            Anchor = AnchorStyles.Right | AnchorStyles.Top
        };
        statusStack.Controls.Add(_lblHeaderStatus, 0, 0);
        statusStack.Controls.Add(_lblHeaderStatusDesc, 0, 1);
        infoPanel.Controls.Add(statusStack);

        _headerPanel.Controls.Add(infoPanel);
        _headerPanel.Controls.Add(brandPanel);

        // ===== 工具栏（按钮）=====
        _toolStrip = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 48,
            BackColor = Theme.Surface,
            Padding = new Padding(12, 8, 12, 8),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        var toolStrip = _toolStrip;

        var btnSettings = MakeToolButton("设置", true);
        btnSettings.Click += (_, _) => OpenSettings();
        var btnRelocation = MakeToolButton("软件迁移", true);
        btnRelocation.Click += (_, _) => OpenRelocation();
        var btnRefresh = MakeToolButton("刷新", false);
        btnRefresh.Click += (_, _) => RefreshData();
        var btnOpenTarget = MakeToolButton("打开目标目录", false);
        btnOpenTarget.Click += (_, _) => OpenTarget();
        var btnCleanup = MakeToolButton("清理失效记录", false);
        btnCleanup.Click += (_, _) => CleanupInvalid();
        var btnCleanupMissing = MakeToolButton("清理离线缺失", false);
        btnCleanupMissing.Click += (_, _) => CleanupMissingShortcuts();
        var btnManage = MakeToolButton("管理", false);
        btnManage.Click += (_, _) => OpenManage();
        var btnUndo = MakeToolButton("撤销归档", false);
        btnUndo.Click += (_, _) => UndoSelected();

        toolStrip.Controls.AddRange(new Control[] { btnSettings, btnRelocation, btnRefresh, btnOpenTarget, btnCleanup, btnCleanupMissing, btnManage, btnUndo });

        // ===== 表格区 =====
        // Dock=Top + 按行数计算的固定高度：表格区随行数弹性伸缩，但不改变窗体整体高度；
        // 行数少时下方留出背景空白，表格下边框自然落在页面内可见。
        _content = new Panel
        {
            Dock = DockStyle.Top,
            BackColor = Theme.BgApp,
            Padding = new Padding(Theme.Spacing, 8, Theme.Spacing, Theme.Spacing)
        };

        _dgv = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            ReadOnly = true,
            AutoGenerateColumns = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BorderStyle = BorderStyle.None
        };
        Theme.StyleDataGridView(_dgv);
        // 禁止调节行高，但允许调节列宽
        _dgv.AllowUserToResizeRows = false;

        _dgv.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "colShortcut", HeaderText = "快捷方式", DataPropertyName = "ShortcutName", FillWeight = 18
        });
        _dgv.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "colTarget", HeaderText = "联动目录", DataPropertyName = "TargetPath", FillWeight = 40
        });
        _dgv.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "colTime", HeaderText = "建立时间", DataPropertyName = "CreatedAt", FillWeight = 22
        });
        _dgv.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "colStatus", HeaderText = "状态", DataPropertyName = "Status", FillWeight = 12
        });
        _dgv.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "colShortcutPath", DataPropertyName = "ShortcutPath", Visible = false
        });
        _dgv.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "colTargetRaw", DataPropertyName = "TargetRaw", Visible = false
        });

        _dgv.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0) OpenTarget();
        };

        // “状态”列自定义绘制：值为“有效”时在文本左侧内嵌绿色双圆圈标识
        _dgv.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (_dgv.Columns[e.ColumnIndex].Name != "colStatus") return;

            string text = e.Value?.ToString() ?? string.Empty;
            bool isValid = text == "有效";

            // 背景与边框走默认绘制
            e.Paint(e.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.Border);

            var g = e.Graphics!;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            // 有效 → 绿；快捷方式缺失 → 琥珀（Warning）；目标缺失 → 红（Danger）。
            Color accent = text == "有效" ? Theme.Success
                : text == "快捷方式缺失" ? Theme.Warning
                : Theme.Danger;
            Color foreColor = accent;
            Color dotColor = accent;

            int dotSize = 12;
            int gap = 6;
            int dotX = e.CellBounds.X + 8;
            int dotY = e.CellBounds.Y + (e.CellBounds.Height - dotSize) / 2;

            bool hasDot = !string.IsNullOrWhiteSpace(text);
            if (hasDot)
            {
                // 双圆圈：外环（空心）+ 内实心，颜色随状态（有效绿 / 失效红）
                using (var pen = new Pen(dotColor, 2))
                    g.DrawEllipse(pen, dotX, dotY, dotSize, dotSize);
                int inner = dotSize - 6;
                int off = (dotSize - inner) / 2;
                using (var brush = new SolidBrush(dotColor))
                    g.FillEllipse(brush, dotX + off, dotY + off, inner, inner);
            }

            // 文本（画圈时留出双圈位置，否则正常左对齐）
            int textX = hasDot ? dotX + dotSize + gap : e.CellBounds.X + 8;
            var textRect = new Rectangle(textX, e.CellBounds.Y,
                e.CellBounds.Right - textX - 4, e.CellBounds.Height);
            TextRenderer.DrawText(g, text, e.CellStyle!.Font, textRect, foreColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

            e.Handled = true;
        };

        // 表格外框（带边框的容器）
        // 关键修复：用自定义绘制边框 + 1px 内边距，避免 DataGridView(Dock=Fill) 铺满父容器、
        // 把父容器下边框盖住，从而保证上/左/右/下四条边都可见。
        var tableWrapper = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            BorderStyle = BorderStyle.None,
            Padding = new Padding(1)
        };
        tableWrapper.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(169, 169, 169), 1);
            var r = tableWrapper.ClientRectangle;
            e.Graphics.DrawRectangle(pen, 0, 0, r.Width - 1, r.Height - 1);
        };
        // 宽度变化时强制重绘，避免自定义边框在拉伸后残留重影
        tableWrapper.Resize += (_, _) => tableWrapper.Invalidate();
        tableWrapper.Controls.Add(_dgv);

        _content.Controls.Add(tableWrapper);

        // ===== 底部状态栏（左侧统计文本 + 右侧配置摘要）=====
        _statusBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            BackColor = Theme.Surface,
            Padding = new Padding(12, 0, 12, 0),
            BorderStyle = BorderStyle.FixedSingle
        };
        _lblStatus = new Label
        {
            Text = "加载中…",
            AutoSize = true,
            Dock = DockStyle.Left,
            Padding = new Padding(0, 6, 0, 0),
            ForeColor = Theme.TextSecondary,
            Font = Theme.FontSubtitle
        };
        _lblHeaderConfig = new Label
        {
            Text = "",
            AutoSize = true,
            Dock = DockStyle.Right,
            Padding = new Padding(0, 6, 0, 0),
            ForeColor = Theme.TextSecondary,
            Font = Theme.FontSubtitle,
            TextAlign = ContentAlignment.MiddleRight
        };
        var statusBar = _statusBar;
        statusBar.Controls.Add(_lblHeaderConfig);
        statusBar.Controls.Add(_lblStatus);

        // 磁盘使用可视化（借鉴 viap B3）：各本地磁盘使用率，按阈值分色；悬浮可见，点击打开
        _diskPanel = BuildDiskUsagePanel();
        var diskPanel = _diskPanel;

        // 宿主面板：容纳主内容区或内嵌子页面
        _hostPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgApp };
        _hostPanel.Controls.Add(_content);

        Controls.Add(statusBar);
        Controls.Add(diskPanel);
        Controls.SetChildIndex(diskPanel, Controls.IndexOf(statusBar)); // 紧贴状态栏上方
        Controls.Add(_hostPanel);
        Controls.Add(toolStrip);
        Controls.Add(statPanel);
        Controls.Add(_headerPanel);

        // 记录主页面全部控件（页面切换时隐藏/显示用）
        _mainPageControls = new Control[] { _headerPanel, _statPanel, _toolStrip, _hostPanel, _diskPanel, _statusBar };
    }

    /// <summary>
    /// 构建磁盘使用率条（B3）：列出本地固定磁盘及其使用率，按阈值分色。
    /// </summary>
    private static Panel BuildDiskUsagePanel()
    {
        var panel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 34,
            BackColor = Theme.Surface,
            Padding = new Padding(12, 4, 12, 4),
            BorderStyle = BorderStyle.FixedSingle
        };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Surface
        };
        try
        {
            foreach (var drive in DriveInfo.GetDrives()
                         .Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                var usedPct = (double)(drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize;
                var pctInt = (int)(usedPct * 100);
                var color = usedPct < 0.7 ? Theme.Success : usedPct < 0.9 ? Theme.Warning : Theme.Danger;
                var label = new Label
                {
                    AutoSize = true,
                    Font = Theme.FontSubtitle,
                    ForeColor = color,
                    Text = $"{drive.Name.TrimEnd('\\')} {pctInt}%",
                    Margin = new Padding(0, 0, 18, 0),
                    Cursor = Cursors.Hand
                };
                var root = drive.RootDirectory.FullName;
                label.Click += (_, _) =>
                {
                    try { Process.Start("explorer.exe", root); }
                    catch (Exception ex) { Logger.Warn($"打开磁盘失败: {root} - {ex.Message}"); }
                };
                flow.Controls.Add(label);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"磁盘信息加载失败: {ex.Message}");
        }
        panel.Controls.Add(flow);
        return panel;
    }

    private (Label number, CardPanel card) MakeStatCard(string caption, Color accent)
    {
        var card = new CardPanel { Dock = DockStyle.Fill };

        // 左右并排：数字 + 标签，整组在卡片内居中。
        // 并排时数字与标签争抢横向空间，因此用 FitStatNumber 让“间隙 + 数字字号”都随卡片宽度自适应，
        // 解决之前“固定间隙导致窄宽度溢出”的问题。
        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            Anchor = AnchorStyles.None, // 在卡片内水平+垂直居中
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var num = new Label
        {
            Text = "0",
            Font = Theme.FontStat,
            ForeColor = accent,
            AutoSize = true,
            Anchor = AnchorStyles.None, // 单元格内水平+垂直居中
            TextAlign = ContentAlignment.MiddleCenter,
            Padding = new Padding(4, 0, 4, 0)
        };
        var cap = new Label
        {
            Text = caption,
            Font = Theme.FontSubtitle,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Anchor = AnchorStyles.None, // 单元格内水平+垂直居中
            TextAlign = ContentAlignment.MiddleCenter
        };

        layout.Controls.Add(num, 0, 0);
        layout.Controls.Add(cap, 1, 0);
        card.Controls.Add(layout);

        // 卡片宽度变化（或字号需重算）时，按可用宽度自适应缩放数字字号，避免窄宽度溢出卡片
        card.Resize += (_, _) => FitStatNumber(card, num, cap);
        _statCards.Add((card, num, cap));
        return (num, card);
    }

    /// <summary>
    /// 左右并排布局下，按卡片实际可用宽度自适应“数字字号 + 数字与标签之间的间隙”，避免窄宽度溢出。
    /// 间隙随可用宽度压缩（最窄 2px、正常 6px），数字字号按剩余预算等比缩放（最小 11px、最大 22px），
    /// 用 TextRenderer.MeasureText(NoPadding) 精确测量，保证整组宽度不超过卡片内容宽度。
    /// </summary>
    private static void FitStatNumber(CardPanel card, Label num, Label cap)
    {
        try
        {
            int avail = card.ClientSize.Width - card.Padding.Horizontal - 8;
            if (avail <= 0) return;

            int capW = TextRenderer.MeasureText(
                cap.Text, cap.Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;

            // 间隙随可用宽度自适应：窄时压缩，最窄 2px、正常 6px（解决“固定间隙导致溢出”）
            int gap = avail < 140 ? 2 : (avail < 220 ? 4 : 6);

            // 数字可用预算 = 卡片可用宽 − 标签宽 − 间隙 − 数字自身左右内边距
            int budget = avail - capW - gap - num.Padding.Horizontal;

            var baseFont = Theme.FontStat;
            int measured = TextRenderer.MeasureText(
                num.Text, baseFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;

            float size = baseFont.Size;
            if (budget <= 0)
            {
                // 极端窄（连标签都快放不下）：数字压到下限，优先保证数字完整可见
                size = 11f;
            }
            else if (measured > budget)
            {
                size = baseFont.Size * budget / measured;
                size = Math.Max(11f, Math.Min(baseFont.Size, size));
            }

            if (Math.Abs(size - num.Font.Size) > 0.5f)
            {
                var old = num.Font;
                num.Font = new Font(baseFont.FontFamily, size, baseFont.Style);
                // 仅释放我们自己创建的副本，绝不释放共享的 Theme.FontStat
                if (!ReferenceEquals(old, Theme.FontStat)) old.Dispose();
            }
        }
        catch { }
    }

    /// <summary>
    /// 数据刷新后重算所有统计卡片的数字字号（数字位数变化时宽度会变）。
    /// </summary>
    private void FitAllStatNumbers()
    {
        foreach (var (card, num, cap) in _statCards)
            FitStatNumber(card, num, cap);
    }

    private Button MakeToolButton(string text, bool primary)
    {
        var btn = new Button
        {
            Text = text,
            Size = new Size(Math.Max(96, text.Length * 14 + 32), 32),
            Margin = new Padding(0, 0, 8, 0),
            Cursor = Cursors.Hand
        };
        if (primary) Theme.StylePrimaryButton(btn);
        else Theme.StyleDefaultButton(btn);
        return btn;
    }

    private void RefreshData()
    {
        ShowMainContent();
        try
        {
            _store.Load();
            var entries = _store.GetEntries()
                .OrderByDescending(r => r.CreatedAt)
                .Select(r =>
                {
                    bool lnkExists = File.Exists(r.ShortcutPath);
                    bool targetExists = File.Exists(r.TargetPath) || Directory.Exists(r.TargetPath);
                    string status = !lnkExists ? "快捷方式缺失" : targetExists ? "有效" : "目标缺失";
                    return new
                    {
                        ShortcutName = Path.GetFileName(r.ShortcutPath),
                        TargetPath = r.TargetPath,
                        CreatedAt = r.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss"),
                        Status = status,
                        ShortcutPath = r.ShortcutPath,
                        TargetRaw = r.TargetPath
                    };
                })
                .ToList();

            _dgv.DataSource = entries;
            int valid = entries.Count(e => e.Status == "有效");
            int invalid = entries.Count(e => e.Status == "目标缺失");
            int missing = entries.Count(e => e.Status == "快捷方式缺失");
            _statTotal.Text = entries.Count.ToString();
            _statValid.Text = valid.ToString();
            _statInvalid.Text = invalid.ToString();
            _statShortcutMissing.Text = missing.ToString();
            _lblStatus.Text = $"共 {entries.Count} 条联动记录（有效 {valid} · 目标缺失 {invalid} · 离线缺失 {missing}）";
            // 延迟到当前消息处理完毕、窗体布局稳定后再调整表格区高度：
            // Load 阶段直接调用时父容器(_hostPanel)的 ClientSize 可能尚未就绪（Release 构建下更明显），
            // 会导致表格区被算成 0 高度、整个表格不可见。BeginInvoke 确保布局完成后再计算。
            this.BeginInvoke(new Action(() => AdjustHeightToRows(entries.Count)));
            FitAllStatNumbers();
            Logger.Info($"联动记录页面刷新：{entries.Count} 条");
        }
        catch (Exception ex)
        {
            Logger.Error("加载联动记录失败", ex);
            _lblStatus.Text = "加载失败，请查看日志";
        }

        // 同步刷新品牌头部的状态与配置摘要（配置信息独立于记录加载，始终更新）
        UpdateHeaderStatus();
    }

    // 由欢迎页融入：根据配置刷新品牌头部的状态与配置摘要
    private void UpdateHeaderStatus()
    {
        if (_config.IsEnabled && _config.HasAnyTarget())
        {
            _lblHeaderStatus.Text = "● 自动归档已启用";
            _lblHeaderStatus.ForeColor = Theme.Success;
            _lblHeaderStatusDesc.Text = "桌面新文件将自动移动，快捷方式删除联动已激活";
        }
        else if (_config.HasAnyTarget())
        {
            _lblHeaderStatus.Text = "○ 自动归档未启用";
            _lblHeaderStatus.ForeColor = Theme.Warning;
            _lblHeaderStatusDesc.Text = "已配置目标路径，但自动归档未开启；快捷方式删除联动已激活";
        }
        else
        {
            _lblHeaderStatus.Text = "○ 尚未配置";
            _lblHeaderStatus.ForeColor = Theme.Danger;
            _lblHeaderStatusDesc.Text = "请先打开设置，配置文件类型和目标路径";
        }

        var typeCount = _config.TypePaths.Count(k => !string.IsNullOrWhiteSpace(k.Value));
        var excludedCount = _config.ExcludedExtensions.Count;
        var defaultPath = string.IsNullOrWhiteSpace(_config.DefaultPath) ? "未设置" : _config.DefaultPath;
        _lblHeaderConfig.Text = $"已配置 {typeCount} 个类型映射 · 排除 {excludedCount} 种扩展名 · 默认路径：{defaultPath}";
    }

    /// <summary>
    /// 根据表格行数弹性调整“表格区”（_content）的高度，不改变窗体整体大小。
    /// 表格区高度 = 列表头 + 行数×行高 + 上下边框 + content 内边距。
    /// 高度上限为窗体内除表格区外其余控件占用后剩余的可用空间；超出时表格自动出现滚动条。
    /// 行数少时表格区变矮，下方留出窗体背景空白。
    /// </summary>
    private void AdjustHeightToRows(int rowCount)
    {
        if (_dgv == null || _content == null) return;

        int rows = Math.Max(rowCount, 1); // 至少留一行高度，空数据时不至于塌陷
        int gridHeight = _dgv.ColumnHeadersHeight + rows * _dgv.RowTemplate.Height + 2;
        int desiredHeight = gridHeight + _content.Padding.Top + _content.Padding.Bottom;

        // 计算表格区可用的最大高度：_content 的父容器（_hostPanel）客户区高度。
        // 注意：_content 是 _hostPanel 的子控件，不能用 this.Controls 遍历（否则会把 _hostPanel 自身高度也算进去）。
        int available = (_content.Parent ?? _hostPanel)?.ClientSize.Height ?? 0;

        // 关键修复：布局尚未完成时（如窗体 Load 阶段、Release 构建冷启动）_hostPanel.ClientSize.Height 可能为 0，
        // 若据此把表格区高度钳制成 0，整个 DataGridView 会不可见。
        // 因此仅当父容器已正确布局（available>0）时才限制为可用空间上限；否则直接使用期望高度，
        // 保证“表头 + 至少一行”始终可见。
        _content.Height = available > 0 ? Math.Min(desiredHeight, available) : desiredHeight;
    }

    // 主页面全部控件（切换页面时隐藏/显示）
    private Control[] _mainPageControls = null!;

    // 当前嵌入的子页面
    private Form? _currentChild;

    /// <summary>
    /// 切换到指定子页面（设置 / 软件迁移），移除主页面所有控件，子窗口占满整个窗体。
    /// </summary>
    private void ShowChildPage(Form child)
    {
        // 如果已有子页面，先清除
        if (_currentChild != null)
        {
            Controls.Remove(_currentChild);
            _currentChild.Dispose();
            _currentChild = null;
        }

        // 移除主页面全部控件（不销毁，仅移除）
        foreach (var c in _mainPageControls) Controls.Remove(c);

        // 嵌入子页面，占满整个窗体
        child.TopLevel = false;
        child.FormBorderStyle = FormBorderStyle.None;
        child.Dock = DockStyle.Fill;
        Controls.Add(child);
        child.Show();
        child.BringToFront();
        _currentChild = child;
    }

    /// <summary>
    /// 恢复显示主页面全部控件。若当前已显示主页面内容（无嵌入子页面），则跳过以避免破坏 Dock 布局。
    /// </summary>
    private void ShowMainContent()
    {
        // 如果当前没有子页面且主页面控件已存在，说明主页面内容已显示，不需要重新添加
        if (_currentChild == null && _headerPanel.Parent == this)
            return;

        // 清除嵌入的子页面
        if (_currentChild != null)
        {
            Controls.Remove(_currentChild);
            _currentChild.Dispose();
            _currentChild = null;
        }

        // 添加主页面全部控件回来，并恢复原始 z-顺序
        Controls.Add(_statusBar);    // z-index 0 (最底)
        Controls.Add(_diskPanel);    // z-index 1
        Controls.Add(_hostPanel);    // z-index 2
        Controls.Add(_toolStrip);    // z-index 3
        Controls.Add(_statPanel);    // z-index 4
        Controls.Add(_headerPanel);  // z-index 5 (最顶)
        // diskPanel 需在 statusBar 之前（紧贴状态栏上方）
        Controls.SetChildIndex(_diskPanel, Controls.IndexOf(_statusBar));
    }

    private void OpenSettings()
    {
        if (_embeddedSettings == null || _embeddedSettings.IsDisposed)
        {
            _embeddedSettings = new SettingsForm(_config);
            _embeddedSettings.SettingsSaved += (_, _) =>
            {
                try { _onSettingsApplied?.Invoke(); } catch (Exception ex) { Logger.Error("应用设置失败", ex); }
                Logger.Info("设置已保存");
            };
            _embeddedSettings.RequestReturn += (_, _) => RefreshData();
        }
        ShowChildPage(_embeddedSettings);
        Logger.Info("切换到设置页面");
    }

    private void OpenRelocation()
    {
        if (_embeddedRelocation == null || _embeddedRelocation.IsDisposed)
        {
            _embeddedRelocation = new AppRelocationForm(_config);
            _embeddedRelocation.RequestReturn += (_, _) => ShowMainContent();
        }
        ShowChildPage(_embeddedRelocation);
        Logger.Info("切换到软件迁移页面");
    }

    /// <summary>
    /// 由托盘菜单「软件迁移」调用：确保主窗体可见并切换/进入到软件迁移页，
    /// 不再在外部弹独立窗体。软件迁移的「已迁移记录」管理界面即此页。
    /// </summary>
    public void ShowRelocationPage()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        if (!Visible) Show();
        BringToFront();
        Activate();
        OpenRelocation();
    }

    private (string? shortcutPath, string? targetPath) GetSelected()
    {
        if (_dgv.SelectedRows.Count == 0) return (null, null);
        var row = _dgv.SelectedRows[0];
        var sp = row.Cells["colShortcutPath"].Value?.ToString();
        var tp = row.Cells["colTargetRaw"].Value?.ToString();
        return (sp, tp);
    }

    private void OpenTarget()
    {
        ShowMainContent();
        var (_, target) = GetSelected();
        if (string.IsNullOrWhiteSpace(target)) return;
        try
        {
            if (Directory.Exists(target))
                Process.Start("explorer.exe", $"\"{target}\"");
            else if (File.Exists(target))
                Process.Start("explorer.exe", $"/select,\"{target}\"");
            else
                MessageBox.Show("目标文件或目录已不存在。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex) { Logger.Error("打开目标目录失败", ex); }
    }

    private void OpenManage()
    {
        // 改为在主窗体内切换显示，不再弹独立窗体（与「软件迁移」按钮一致）
        if (_embeddedManage == null || _embeddedManage.IsDisposed)
        {
            _embeddedManage = new LinkageManageForm(_store, () => RefreshData());
            _embeddedManage.RequestReturn += (_, _) => ShowMainContent();
        }
        ShowChildPage(_embeddedManage);
        Logger.Info("切换到联动记录管理页面");
    }

    /// <summary>
    /// 撤销归档：将选中记录对应的目标数据移回桌面，并删除归档快捷方式（对应 viap 一键恢复）。
    /// </summary>
    private void UndoSelected()
    {
        ShowMainContent();
        var (shortcut, target) = GetSelected();
        if (string.IsNullOrWhiteSpace(shortcut) || string.IsNullOrWhiteSpace(target))
        {
            MessageBox.Show("请先在表格中选择一条联动记录。", "撤销归档", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var name = Path.GetFileName(target);
        var result = MessageBox.Show(
            $"将把「{name}」从归档位置移回桌面，并删除桌面上的归档快捷方式。\n\n是否继续？",
            "撤销归档", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (result != DialogResult.Yes) return;

        var (success, message) = _op.UndoArchive(_desktopPath, shortcut, target);
        if (success)
        {
            _store.Remove(shortcut);
            RefreshData();
        }
        MessageBox.Show(message, "撤销归档", MessageBoxButtons.OK,
            success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void CleanupInvalid()
    {
        ShowMainContent();
        try
        {
            _store.Load();
            var toRemove = _store.GetEntries()
                .Where(r => !File.Exists(r.TargetPath) && !Directory.Exists(r.TargetPath))
                .ToList();

            if (toRemove.Count == 0)
            {
                MessageBox.Show("没有失效的联动记录。", "清理失效记录", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var result = MessageBox.Show(
                $"发现 {toRemove.Count} 条目标已缺失的联动记录，是否从索引中清除？\n（仅清除索引记录，不会影响其它文件）",
                "清理失效记录", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes) return;

            foreach (var r in toRemove)
                _store.Remove(r.ShortcutPath);

            RefreshData();
            MessageBox.Show($"已清除 {toRemove.Count} 条失效记录。", "清理完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { Logger.Error("清理失效记录失败", ex); }
    }

    /// <summary>
    /// 清理“离线缺失”的联动记录：快捷方式已不在桌面（离线删除/移走），但其目标仍留在磁盘。
    /// 必须先经用户确认——因为 lnk 也可能是“被移到别处”，无脑删除会误删真实数据。
    /// </summary>
    private void CleanupMissingShortcuts()
    {
        ShowMainContent();
        try
        {
            _store.Load();
            var missing = _store.GetEntries()
                .Where(r => !File.Exists(r.ShortcutPath))
                .ToList();

            if (missing.Count == 0)
            {
                MessageBox.Show("没有离线缺失的联动记录（所有快捷方式均仍存在）。", "清理离线缺失", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var result = MessageBox.Show(
                $"发现 {missing.Count} 个归档快捷方式已不在桌面（可能已被删除或移走），其联动目标仍保留在磁盘。\n\n是否删除这些目标数据并清理索引？\n（若只是把快捷方式移到了别处，请勿清理，以免误删数据）",
                "清理离线缺失", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (result != DialogResult.Yes) return;

            var (deleted, indexOnly, failed) = ShortcutCleanupHelper.CleanupOfflineMissing(_store);
            RefreshData();
            MessageBox.Show(
                $"清理完成：删除目标 {deleted} 项，仅清理索引 {indexOnly} 项，失败 {failed} 项。",
                "清理离线缺失", MessageBoxButtons.OK,
                failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
        catch (Exception ex) { Logger.Error("清理离线缺失失败", ex); }
    }
}
