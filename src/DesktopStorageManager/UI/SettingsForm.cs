using DesktopStorageManager.Config;
using DesktopStorageManager.Utils;

namespace DesktopStorageManager.UI;

public class SettingsForm : Form
{
    private readonly AppConfig _config;
    private bool _saved;
    public bool Saved => _saved;

    /// <summary>保存并关闭时触发（内嵌模式使用）</summary>
    public event EventHandler? SettingsSaved;

    /// <summary>点击"返回主页面"按钮时触发</summary>
    public event EventHandler? RequestReturn;

    private CheckBox chkEnabled = null!;
    private CheckBox chkAutoStart = null!;
    private Label lblRetries = null!;
    private NumericUpDown nudRetries = null!;
    private DataGridView dgvPaths = null!;
    private DataGridViewTextBoxColumn colType = null!;
    private DataGridViewTextBoxColumn colPath = null!;
    private Label lblDefaultPath = null!;
    private TextBox txtDefaultPath = null!;
    private Button btnDefaultBrowse = null!;
    private Button btnAddType = null!;
    private Button btnRemoveType = null!;
    private Label lblExcludeHint = null!;
    private FlowLayoutPanel flowExcludes = null!;
    private Button btnAddExclude = null!;
    private Button btnRemoveExclude = null!;
    private Button btnSave = null!;
    private Button btnCancel = null!;

    // 内容面板引用（用于动态计算卡片宽度）
    private Panel? _content;

    // 卡片引用（用于动态调整宽度）
    private CardPanel? _cardGeneral;
    private CardPanel? _cardPaths;
    private CardPanel? _cardExcludes;
    private Panel? _buttonRow;

    private static readonly Dictionary<string, string> TypeDisplayNames = new()
    {
        ["folder"] = "文件夹",
        [".docx"] = "Word 文档 (.docx)", [".doc"] = "Word 文档 (.doc)",
        [".xlsx"] = "Excel 表格 (.xlsx)", [".xls"] = "Excel 表格 (.xls)",
        [".pptx"] = "PPT 演示 (.pptx)", [".ppt"] = "PPT 演示 (.ppt)",
        [".pdf"] = "PDF 文档 (.pdf)", [".txt"] = "文本文件 (.txt)", [".md"] = "Markdown (.md)",
        [".jpg"] = "图片 (.jpg)", [".jpeg"] = "图片 (.jpeg)", [".png"] = "图片 (.png)",
        [".gif"] = "图片 (.gif)", [".bmp"] = "图片 (.bmp)",
        [".mp3"] = "音频 (.mp3)", [".wav"] = "音频 (.wav)", [".flac"] = "音频 (.flac)",
        [".mp4"] = "视频 (.mp4)", [".avi"] = "视频 (.avi)", [".mkv"] = "视频 (.mkv)", [".mov"] = "视频 (.mov)",
        [".exe"] = "程序 (.exe)", [".msi"] = "安装包 (.msi)",
        [".zip"] = "压缩包 (.zip)", [".rar"] = "压缩包 (.rar)", [".7z"] = "压缩包 (.7z)",
    };

    private static readonly Dictionary<string, List<string>> BuiltInTypeLibrary = new()
    {
        ["文档类"] = new() { ".docx", ".doc", ".xlsx", ".xls", ".pptx", ".ppt", ".pdf", ".txt", ".md" },
        ["图片类"] = new() { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".svg", ".ico" },
        ["视频类"] = new() { ".mp4", ".avi", ".mkv", ".mov", ".wmv", ".flv", ".webm" },
        ["音频类"] = new() { ".mp3", ".wav", ".flac", ".aac", ".ogg", ".wma", ".m4a" },
        ["压缩类"] = new() { ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2" },
        ["程序类"] = new() { ".exe", ".msi", ".bat", ".cmd", ".ps1" },
        ["文件夹"] = new() { "folder" }
    };

    private static readonly char[] CustomTypeSeparators = [',', '，'];

    public SettingsForm(AppConfig config)
    {
        _config = config;
        InitializeComponent();
        Load += SettingsForm_Load;
       Shown += (_, _) => UpdateCardLayout();
        Resize += (_, _) => UpdateCardLayout();
        dgvPaths.CellDoubleClick += DgvPaths_CellDoubleClick;
        btnAddType.Click += BtnAddType_Click;
    }

    /// <summary>
    /// 按当前内容区宽度重新计算卡片宽度，并调整内部控件位置。
    /// </summary>
    private void UpdateCardLayout()
    {
        if (_content == null) return;
        int cardW = Math.Max(580, _content.ClientSize.Width - 40);
        // 调整卡片宽度
        if (_cardGeneral != null) _cardGeneral.Width = cardW;
        if (_cardPaths != null) _cardPaths.Width = cardW;
        if (_cardExcludes != null) _cardExcludes.Width = cardW;
        if (_buttonRow != null) _buttonRow.Width = cardW;
        // 调整内部控件位置（右侧对齐的按钮）
        if (btnDefaultBrowse != null) btnDefaultBrowse.Left = cardW - 106;
        if (flowExcludes != null) flowExcludes.Width = cardW - 32 - 140;
        if (btnAddExclude != null) btnAddExclude.Left = cardW - 136;
        if (btnRemoveExclude != null) btnRemoveExclude.Left = cardW - 136;
        if (btnCancel != null) btnCancel.Left = cardW - 100;
        if (btnSave != null) btnSave.Left = cardW - 200;
        if (dgvPaths != null) dgvPaths.Width = cardW - 32;
        if (txtDefaultPath != null) txtDefaultPath.Width = cardW - 120 - 106;
        // 最大重试区域居中
        if (lblRetries != null && nudRetries != null)
        {
            int retriesWidth = lblRetries.Width + 6 + nudRetries.Width;
            int centerX = (cardW - retriesWidth) / 2;
            lblRetries.Left = centerX;
            nudRetries.Left = centerX + lblRetries.Width + 6;
        }
    }

    private void InitializeComponent()
    {
        Theme.Apply(this);
        Text = "藏宝鼠 - 设置";
        Size = new Size(1000, 700);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimumSize = new Size(620, 480);
        MaximizeBox = false;
        MinimizeBox = false;
        var icon = Theme.LoadAppIconBitmap();
        if (icon != null) Icon = Icon.FromHandle(((Bitmap)icon).GetHicon());

        _content = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.BgApp, Padding = new Padding(20) };
        var content = _content;
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = false, BackColor = Theme.BgApp };
        int cardW = Math.Max(580, content.ClientSize.Width - 40);

        // ===== 常规设置卡片 =====
        _cardGeneral = new CardPanel { Size = new Size(cardW, 76), Margin = new Padding(0, 0, 0, 16) };
        var cardGeneral = _cardGeneral;
        var lblGeneralTitle = SectionTitle("常规设置");
        chkEnabled = new CheckBox { Text = "启用自动归档", AutoSize = true, Location = new Point(16, 44) };
        chkAutoStart = new CheckBox { Text = "开机自启动", AutoSize = true, Location = new Point(200, 44) };
        lblRetries = new Label { Text = "最大重试:", AutoSize = true, Location = new Point(360, 46), ForeColor = Theme.TextSecondary };
        nudRetries = new NumericUpDown { Location = new Point(430, 43), Size = new Size(90, 28), Minimum = 1, Maximum = 10, Value = 3, TextAlign = HorizontalAlignment.Center };
        cardGeneral.Controls.AddRange(new Control[] { lblGeneralTitle, chkEnabled, chkAutoStart, lblRetries, nudRetries });

        // ===== 类型路径卡片 =====
        _cardPaths = new CardPanel { Size = new Size(cardW, 312), Margin = new Padding(0, 0, 0, 16) };
        var cardPaths = _cardPaths;
        var lblPathsTitle = SectionTitle("按类型单独设置目标路径（可选）");
        dgvPaths = new DataGridView
        {
            Location = new Point(16, 44), Size = new Size(cardW - 32, 150),
            AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };
        colType = new DataGridViewTextBoxColumn { HeaderText = "类型", ReadOnly = true, FillWeight = 30 };
        colPath = new DataGridViewTextBoxColumn { HeaderText = "目标路径（留空则使用默认路径）", FillWeight = 70 };
        dgvPaths.Columns.AddRange(new DataGridViewColumn[] { colType, colPath });
        Theme.StyleDataGridView(dgvPaths);

        lblDefaultPath = new Label { Text = "默认存储路径:", AutoSize = true, Location = new Point(16, 210), ForeColor = Theme.TextSecondary };
        txtDefaultPath = new TextBox { Location = new Point(120, 207), Size = new Size(320, 28), ReadOnly = true, PlaceholderText = "未设置默认路径" };
        btnDefaultBrowse = new Button { Text = "浏览...", Size = new Size(90, 30), Location = new Point(cardW - 106, 205) };
        Theme.StyleDefaultButton(btnDefaultBrowse);
        btnDefaultBrowse.Click += BtnDefaultBrowse_Click;

        btnAddType = new Button { Text = "添加类型...", Size = new Size(110, 30), Location = new Point(16, 250) };
        btnRemoveType = new Button { Text = "移除选中", Size = new Size(110, 30), Location = new Point(136, 250) };
        Theme.StyleDefaultButton(btnAddType);
        Theme.StyleDefaultButton(btnRemoveType);
        btnRemoveType.Click += BtnRemoveType_Click;

        cardPaths.Controls.AddRange(new Control[] { lblPathsTitle, dgvPaths, lblDefaultPath, txtDefaultPath, btnDefaultBrowse, btnAddType, btnRemoveType });

        // ===== 排除类型卡片 =====
        _cardExcludes = new CardPanel { Size = new Size(cardW, 196), Margin = new Padding(0, 0, 0, 16) };
        var cardExcludes = _cardExcludes;
        lblExcludeHint = new Label { Text = "以下扩展名的文件将不会被处理：", AutoSize = true, Location = new Point(16, 14), ForeColor = Theme.TextSecondary };
        flowExcludes = new FlowLayoutPanel
        {
            Location = new Point(16, 44), Size = new Size(cardW - 32 - 140, 110),
            FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoScroll = true,
            BackColor = Theme.Surface, BorderStyle = BorderStyle.FixedSingle
        };
        btnAddExclude = new Button { Text = "添加...", Size = new Size(120, 30), Location = new Point(cardW - 136, 44) };
        btnRemoveExclude = new Button { Text = "移除选中", Size = new Size(120, 30), Location = new Point(cardW - 136, 82) };
        Theme.StyleDefaultButton(btnAddExclude);
        Theme.StyleDefaultButton(btnRemoveExclude);
        btnAddExclude.Click += BtnAddExclude_Click;
        btnRemoveExclude.Click += BtnRemoveExclude_Click;
        cardExcludes.Controls.AddRange(new Control[] { lblExcludeHint, flowExcludes, btnAddExclude, btnRemoveExclude });

        // ===== 底部按钮行（独立于滚动区域，始终可见）=====
        var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Theme.Surface, Padding = new Padding(12, 10, 12, 10) };
        _buttonRow = new Panel { Size = new Size(cardW, 36), Anchor = AnchorStyles.Left | AnchorStyles.Top, Location = new Point(12, 10) };
        var buttonRow = _buttonRow;
        var btnReturn = new Button { Text = "返回主页面", Size = new Size(100, 34), Location = new Point(0, 0) };
        Theme.StylePrimaryButton(btnReturn);
        btnReturn.Click += (_, _) => RequestReturn?.Invoke(this, EventArgs.Empty);
        btnCancel = new Button { Text = "取消", Size = new Size(90, 34), Location = new Point(cardW - 100, 0) };
        btnSave = new Button { Text = "保存", Size = new Size(90, 34), Location = new Point(cardW - 200, 0) };
        Theme.StyleDefaultButton(btnCancel);
        Theme.StylePrimaryButton(btnSave);
        btnSave.Click += BtnSave_Click;
        btnCancel.Click += BtnCancel_Click;
        buttonRow.Controls.AddRange(new Control[] { btnReturn, btnCancel, btnSave });
        bottomBar.Controls.Add(buttonRow);

        flow.Controls.AddRange(new Control[] { cardGeneral, cardPaths, cardExcludes });
        content.Controls.Add(flow);
        Controls.Add(content);
        Controls.Add(bottomBar);
    }

    private static Label SectionTitle(string text) => new()
    {
        Text = text, Font = Theme.FontSection, ForeColor = Theme.Text, Location = new Point(16, 14), AutoSize = true
    };

    private void SettingsForm_Load(object? sender, EventArgs e)
    {
        chkEnabled.Checked = _config.IsEnabled;
        // 自启实际由任务计划程序控制，勾选框以任务真实状态为准，避免与 config 默认值脱节
        chkAutoStart.Checked = AutoStartHelper.IsEnabled();
        nudRetries.Value = _config.MaxRetries;
        txtDefaultPath.Text = _config.DefaultPath;

        var grouped = _config.TypePaths.Where(k => !string.IsNullOrWhiteSpace(k.Value))
            .GroupBy(kvp => kvp.Value).OrderBy(g => g.Any(x => x.Key == "folder") ? "!" : g.First().Key);
        foreach (var group in grouped)
        {
            var displayNames = group.Select(kvp => TypeDisplayNames.GetValueOrDefault(kvp.Key, kvp.Key)).OrderBy(n => n);
            dgvPaths.Rows.Add(string.Join(", ", displayNames), group.Key);
        }
        foreach (var ext in _config.ExcludedExtensions.OrderBy(x => x))
            AddExcludeTag(ext);
    }

    private void DgvPaths_CellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;
        if (e.ColumnIndex == colType.Index) ShowTypeSelectorDialog(e.RowIndex);
        else if (e.ColumnIndex == colPath.Index)
        {
            using var dialog = new FolderBrowserDialog { Description = "选择目标路径", ShowNewFolderButton = true };
            var currentPath = dgvPaths.Rows[e.RowIndex].Cells[colPath.Index].Value?.ToString();
            if (!string.IsNullOrWhiteSpace(currentPath)) dialog.SelectedPath = currentPath;
            if (dialog.ShowDialog() == DialogResult.OK)
                dgvPaths.Rows[e.RowIndex].Cells[colPath.Index].Value = dialog.SelectedPath;
        }
    }

    private void ShowTypeSelectorDialog(int rowIndex)
    {
        var alreadySelectedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var currentDisplay = dgvPaths.Rows[rowIndex].Cells[colType.Index].Value?.ToString();
        if (!string.IsNullOrWhiteSpace(currentDisplay) && currentDisplay != "双击选择类型")
        {
            foreach (var part in currentDisplay.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                alreadySelectedTypes.Add(GetKeyFromDisplay(part.Trim()));
        }

        var form = new Form
        {
            Text = "选择文件类型", Size = new Size(600, 450),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            BackColor = Theme.BgApp, Font = Theme.FontBase()
        };
        var tabControl = new TabControl { Location = new Point(15, 15), Size = new Size(550, 320) };
        var tabPageTemplate = new TabPage("从模板选择") { Padding = new Padding(10), BackColor = Theme.Surface };
        var lblHint = new Label { Text = "从左侧选择类别，然后勾选要添加的文件类型：", AutoSize = true, Location = new Point(5, 10), ForeColor = Theme.TextSecondary };
        var lstCategories = new ListBox { Location = new Point(5, 40), Size = new Size(150, 240), SelectionMode = SelectionMode.One };
        var clbTypes = new CheckedListBox { Location = new Point(170, 40), Size = new Size(360, 240), CheckOnClick = true };
        tabPageTemplate.Controls.AddRange(new Control[] { lblHint, lstCategories, clbTypes });
        foreach (var category in BuiltInTypeLibrary.Keys.OrderBy(x => x)) lstCategories.Items.Add(category);
        lstCategories.SelectedIndexChanged += (s, e) =>
        {
            clbTypes.Items.Clear();
            if (lstCategories.SelectedIndex >= 0 && BuiltInTypeLibrary.TryGetValue(lstCategories.SelectedItem?.ToString() ?? "", out var types))
            {
                foreach (var type in types.OrderBy(x => x))
                    clbTypes.Items.Add(new KeyValuePair<string, string>(type, TypeDisplayNames.GetValueOrDefault(type, type)), alreadySelectedTypes.Contains(type));
            }
        };
        var tabPageCustom = new TabPage("自定义输入") { Padding = new Padding(10), BackColor = Theme.Surface };
        var lblCustomHint = new Label { Text = "输入文件扩展名（多个用逗号分隔），例如：.pdf, .docx, .xlsx", AutoSize = true, Location = new Point(5, 10), ForeColor = Theme.TextSecondary };
        var txtCustomTypes = new TextBox { Location = new Point(5, 40), Size = new Size(520, 23), PlaceholderText = ".pdf, .docx, .txt, folder" };
        var lblExample = new Label { Text = "示例：\n• 单个扩展名：.pdf\n• 多个扩展名：.pdf, .docx, .txt\n• 文件夹：folder", AutoSize = true, Location = new Point(5, 75), ForeColor = Theme.TextTertiary };
        tabPageCustom.Controls.AddRange(new Control[] { lblCustomHint, txtCustomTypes, lblExample });
        tabControl.TabPages.Add(tabPageTemplate);
        tabControl.TabPages.Add(tabPageCustom);
        var btnOK = new Button { Text = "确定", DialogResult = DialogResult.OK, Location = new Point(380, 350), Size = new Size(80, 30) };
        var btnCancel2 = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(470, 350), Size = new Size(80, 30) };
        Theme.StylePrimaryButton(btnOK);
        Theme.StyleDefaultButton(btnCancel2);
        form.Controls.AddRange(new Control[] { tabControl, btnOK, btnCancel2 });
        form.AcceptButton = btnOK;
        form.CancelButton = btnCancel2;

        if (form.ShowDialog() == DialogResult.OK)
        {
            List<string> selectedTypes = new();
            if (tabControl.SelectedTab == tabPageTemplate)
            {
                if (lstCategories.SelectedIndex >= 0)
                    for (int i = 0; i < clbTypes.CheckedItems.Count; i++)
                        if (clbTypes.CheckedItems[i] is KeyValuePair<string, string> kvp) selectedTypes.Add(kvp.Key);
            }
            else if (tabControl.SelectedTab == tabPageCustom)
            {
                var customInput = txtCustomTypes.Text.Trim();
                if (!string.IsNullOrWhiteSpace(customInput))
                    foreach (var part in customInput.Split(CustomTypeSeparators, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var type = part.Trim().ToLowerInvariant();
                        if (string.IsNullOrEmpty(type)) continue;
                        if (type == "folder" || type == "文件夹") { selectedTypes.Add("folder"); continue; }
                        if (!type.StartsWith('.')) type = "." + type;
                        selectedTypes.Add(type);
                    }
            }
            if (selectedTypes.Count > 0)
                dgvPaths.Rows[rowIndex].Cells[colType.Index].Value = string.Join(", ", selectedTypes.Select(t => TypeDisplayNames.GetValueOrDefault(t, t)));
        }
    }

    private void BtnDefaultBrowse_Click(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog { Description = "选择默认存储路径", ShowNewFolderButton = true };
        if (!string.IsNullOrWhiteSpace(txtDefaultPath.Text)) dialog.SelectedPath = txtDefaultPath.Text;
        if (dialog.ShowDialog() == DialogResult.OK) txtDefaultPath.Text = dialog.SelectedPath;
    }

    private void BtnAddType_Click(object? sender, EventArgs e) => ShowTypeSelectorDialog(dgvPaths.Rows.Add("双击选择类型", ""));

    private void BtnRemoveType_Click(object? sender, EventArgs e)
    {
        if (dgvPaths.SelectedRows.Count == 0) return;
        foreach (var row in dgvPaths.SelectedRows.Cast<DataGridViewRow>())
            if (!row.IsNewRow) dgvPaths.Rows.Remove(row);
    }

    private void BtnAddExclude_Click(object? sender, EventArgs e)
    {
        var input = Microsoft.VisualBasic.Interaction.InputBox("输入要排除的文件扩展名（如 .exe、.lnk）", "添加排除类型", ".exe");
        if (string.IsNullOrWhiteSpace(input)) return;
        var ext = input.Trim().ToLowerInvariant();
        if (!ext.StartsWith('.')) ext = "." + ext;
        foreach (Control control in flowExcludes.Controls)
            if (control is TagLabel tag && tag.Text == ext) { MessageBox.Show($"{ext} 已在排除列表中", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        AddExcludeTag(ext);
    }

    private void BtnRemoveExclude_Click(object? sender, EventArgs e)
    {
        var toRemove = new List<TagLabel>();
        foreach (Control control in flowExcludes.Controls)
            if (control is TagLabel tag && tag.IsSelected) toRemove.Add(tag);
        foreach (var tag in toRemove) { flowExcludes.Controls.Remove(tag); tag.Dispose(); }
    }

    private void AddExcludeTag(string text) => flowExcludes.Controls.Add(new TagLabel(text) { Margin = new Padding(4) });

    private void BtnSave_Click(object? sender, EventArgs e)
    {
        _config.IsEnabled = chkEnabled.Checked;
        _config.AutoStart = chkAutoStart.Checked;
        _config.MaxRetries = (int)nudRetries.Value;
        _config.DefaultPath = txtDefaultPath.Text.Trim();
        _config.TypePaths.Clear();
        foreach (var row in dgvPaths.Rows.Cast<DataGridViewRow>())
        {
            var display = row.Cells[colType.Index].Value?.ToString();
            var path = row.Cells[colPath.Index].Value?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(display)) continue;
            foreach (var part in display.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                _config.TypePaths[GetKeyFromDisplay(part.Trim())] = path;
        }
        var excludedList = new List<string>();
        foreach (Control control in flowExcludes.Controls)
            if (control is TagLabel tag) excludedList.Add(tag.Text);
        _config.ExcludedExtensions = excludedList.Distinct().ToList();
        ConfigManager.Save(_config);
        UpdateAutoStart(_config.AutoStart);
        _saved = true;
        SettingsSaved?.Invoke(this, EventArgs.Empty);
        // 保存后留在设置页面，不自动返回主页；按钮显示短暂确认反馈
        FlashSaveButton();
    }

    private void BtnCancel_Click(object? sender, EventArgs e) { _saved = false; Close(); }

    /// <summary>保存按钮短暂显示"已保存"确认反馈</summary>
    private void FlashSaveButton()
    {
        if (btnSave == null) return;
        var originalText = btnSave.Text;
        btnSave.Text = "✓ 已保存";
        btnSave.Enabled = false;
        var timer = new System.Windows.Forms.Timer { Interval = 1500 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            if (!btnSave.IsDisposed)
            {
                btnSave.Text = originalText;
                btnSave.Enabled = true;
            }
        };
        timer.Start();
    }

    private static string GetKeyFromDisplay(string displayName)
    {
        foreach (var kvp in TypeDisplayNames) if (kvp.Value == displayName) return kvp.Key;
        return displayName;
    }

    private static void UpdateAutoStart(bool enable)
    {
        // 走 Windows 任务计划程序（登录时/最高权限），免 UAC 无感自启；
        // 不再写 HKCU\Run（管理员程序从 Run 启动必弹 UAC，开机那一瞬没点"是"就静默失败）。
        var exePath = Application.ExecutablePath;
        var tempHot = Path.Combine(Path.GetTempPath(), "TreasureMouseHot");
        if (enable)
        {
            // 关键防护：Debug 热加载临时副本路径一律不写入自启（v2.48 前真实事故）
            if (exePath.StartsWith(tempHot, StringComparison.OrdinalIgnoreCase))
            {
                Logger.Info($"[自启] 当前运行于热加载临时副本，跳过写入自启任务: {exePath}");
                return;
            }
            AutoStartHelper.Enable(exePath);
        }
        else
        {
            AutoStartHelper.Disable();
        }
    }
}
