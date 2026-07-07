using DesktopStorageManager.Config;
using Microsoft.Win32;

namespace DesktopStorageManager.UI;

public partial class SettingsForm : Form
{
    private readonly AppConfig _config;
    private readonly ConfigManager _configManager;
    private bool _saved;
    public bool Saved => _saved;

    // 类型显示名称映射（用于常见类型的友好显示）
    private static readonly Dictionary<string, string> TypeDisplayNames = new()
    {
        ["folder"] = "文件夹",
        [".docx"] = "Word 文档 (.docx)",
        [".doc"] = "Word 文档 (.doc)",
        [".xlsx"] = "Excel 表格 (.xlsx)",
        [".xls"] = "Excel 表格 (.xls)",
        [".pptx"] = "PPT 演示 (.pptx)",
        [".ppt"] = "PPT 演示 (.ppt)",
        [".pdf"] = "PDF 文档 (.pdf)",
        [".txt"] = "文本文件 (.txt)",
        [".md"] = "Markdown (.md)",
        [".jpg"] = "图片 (.jpg)",
        [".jpeg"] = "图片 (.jpeg)",
        [".png"] = "图片 (.png)",
        [".gif"] = "图片 (.gif)",
        [".bmp"] = "图片 (.bmp)",
        [".mp3"] = "音频 (.mp3)",
        [".wav"] = "音频 (.wav)",
        [".flac"] = "音频 (.flac)",
        [".mp4"] = "视频 (.mp4)",
        [".avi"] = "视频 (.avi)",
        [".mkv"] = "视频 (.mkv)",
        [".mov"] = "视频 (.mov)",
        [".exe"] = "程序 (.exe)",
        [".msi"] = "安装包 (.msi)",
        [".zip"] = "压缩包 (.zip)",
        [".rar"] = "压缩包 (.rar)",
        [".7z"] = "压缩包 (.7z)",
    };

    // 内置类型库 - 按类别分组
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

    public SettingsForm(AppConfig config, ConfigManager configManager)
    {
        _config = config;
        _configManager = configManager;
        InitializeComponent();
        Load += SettingsForm_Load;
        dgvPaths.CellDoubleClick += DgvPaths_CellDoubleClick;
        btnAddType.Click += BtnAddType_Click;
    }

    private void SettingsForm_Load(object? sender, EventArgs e)
    {
        chkEnabled.Checked = _config.IsEnabled;
        chkAutoStart.Checked = _config.AutoStart;
        nudRetries.Value = _config.MaxRetries;
        txtDefaultPath.Text = _config.DefaultPath;

        // 填充类型路径表（按目标路径分组显示）
        var grouped = _config.TypePaths
            .Where(k => !string.IsNullOrWhiteSpace(k.Value))
            .GroupBy(kvp => kvp.Value)
            .OrderBy(g => g.Any(x => x.Key == "folder") ? "!" : g.First().Key);

        foreach (var group in grouped)
        {
            var displayNames = group
                .Select(kvp => TypeDisplayNames.GetValueOrDefault(kvp.Key, kvp.Key))
                .OrderBy(n => n);
            var combinedDisplay = string.Join(", ", displayNames);
            dgvPaths.Rows.Add(combinedDisplay, group.Key);
        }

        // 填充排除列表（横向排列）
        foreach (var ext in _config.ExcludedExtensions.OrderBy(x => x))
        {
            AddExcludeTag(ext);
        }
    }

    // ========== 类型路径相关 ==========

    private void DgvPaths_CellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;

        // 如果点击的是类型列，打开类型选择对话框
        if (e.ColumnIndex == colType.Index)
        {
            ShowTypeSelectorDialog(e.RowIndex);
        }
        // 如果点击的是路径列，打开文件夹选择对话框
        else if (e.ColumnIndex == colPath.Index)
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "选择目标路径",
                ShowNewFolderButton = true
            };

            var currentPath = dgvPaths.Rows[e.RowIndex].Cells[colPath.Index].Value?.ToString();
            if (!string.IsNullOrWhiteSpace(currentPath))
                dialog.SelectedPath = currentPath;

            if (dialog.ShowDialog() == DialogResult.OK)
                dgvPaths.Rows[e.RowIndex].Cells[colPath.Index].Value = dialog.SelectedPath;
        }
    }

    /// <summary>
    /// 显示类型选择对话框
    /// </summary>
    private void ShowTypeSelectorDialog(int rowIndex)
    {
        // 解析当前行已配置的类型，用于保持勾选状态
        var alreadySelectedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var currentDisplay = dgvPaths.Rows[rowIndex].Cells[colType.Index].Value?.ToString();
        if (!string.IsNullOrWhiteSpace(currentDisplay) && currentDisplay != "双击选择类型")
        {
            var parts = currentDisplay.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var part in parts)
            {
                var key = GetKeyFromDisplay(part.Trim());
                alreadySelectedTypes.Add(key);
            }
        }

        var form = new Form
        {
            Text = "选择文件类型",
            Size = new Size(600, 450),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false
        };

        // TabControl 用于切换模板选择和自定义输入
        var tabControl = new TabControl
        {
            Location = new Point(15, 15),
            Size = new Size(550, 320)
        };

        // ========== Tab 1: 从模板选择 ==========
        var tabPageTemplate = new TabPage("从模板选择")
        {
            Padding = new Padding(10)
        };

        var lblHint = new Label
        {
            Text = "从左侧选择类别，然后勾选要添加的文件类型：",
            AutoSize = true,
            Location = new Point(5, 10)
        };

        var lstCategories = new ListBox
        {
            Location = new Point(5, 40),
            Size = new Size(150, 240),
            SelectionMode = SelectionMode.One
        };

        var clbTypes = new CheckedListBox
        {
            Location = new Point(170, 40),
            Size = new Size(360, 240),
            CheckOnClick = true
        };

        tabPageTemplate.Controls.Add(lblHint);
        tabPageTemplate.Controls.Add(lstCategories);
        tabPageTemplate.Controls.Add(clbTypes);

        // 填充类别列表
        foreach (var category in BuiltInTypeLibrary.Keys.OrderBy(x => x))
        {
            lstCategories.Items.Add(category);
        }

        // 当选择类别时，更新复选框列表（已配置的类型保持勾选）
        lstCategories.SelectedIndexChanged += (s, e) =>
        {
            clbTypes.Items.Clear();
            if (lstCategories.SelectedIndex >= 0)
            {
                var selectedCategory = lstCategories.SelectedItem?.ToString();
                if (!string.IsNullOrEmpty(selectedCategory) && BuiltInTypeLibrary.TryGetValue(selectedCategory, out var types))
                {
                    foreach (var type in types.OrderBy(x => x))
                    {
                        var displayName = TypeDisplayNames.GetValueOrDefault(type, type);
                        var isChecked = alreadySelectedTypes.Contains(type);
                        clbTypes.Items.Add(new KeyValuePair<string, string>(type, displayName), isChecked);
                    }
                }
            }
        };

        // ========== Tab 2: 自定义输入 ==========
        var tabPageCustom = new TabPage("自定义输入")
        {
            Padding = new Padding(10)
        };

        var lblCustomHint = new Label
        {
            Text = "输入文件扩展名（多个用逗号分隔），例如：.pdf, .docx, .xlsx",
            AutoSize = true,
            Location = new Point(5, 10)
        };

        var txtCustomTypes = new TextBox
        {
            Location = new Point(5, 40),
            Size = new Size(520, 23),
            PlaceholderText = ".pdf, .docx, .txt, folder"
        };

        var lblExample = new Label
        {
            Text = "示例：\n• 单个扩展名：.pdf\n• 多个扩展名：.pdf, .docx, .txt\n• 文件夹：folder\n• 支持带点或不带点：pdf 或 .pdf 都可以",
            AutoSize = true,
            Location = new Point(5, 75),
            ForeColor = Color.Gray
        };

        tabPageCustom.Controls.Add(lblCustomHint);
        tabPageCustom.Controls.Add(txtCustomTypes);
        tabPageCustom.Controls.Add(lblExample);

        // 添加两个 Tab 页
        tabControl.TabPages.Add(tabPageTemplate);
        tabControl.TabPages.Add(tabPageCustom);

        // 按钮
        var btnOK = new Button
        {
            Text = "确定",
            DialogResult = DialogResult.OK,
            Location = new Point(380, 350),
            Size = new Size(80, 30)
        };

        var btnCancel = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            Location = new Point(470, 350),
            Size = new Size(80, 30)
        };

        form.Controls.Add(tabControl);
        form.Controls.Add(btnOK);
        form.Controls.Add(btnCancel);
        form.AcceptButton = btnOK;
        form.CancelButton = btnCancel;

        if (form.ShowDialog() == DialogResult.OK)
        {
            List<string> selectedTypes = new List<string>();

            // 根据当前激活的 Tab 获取选择的类型
            if (tabControl.SelectedTab == tabPageTemplate)
            {
                // 从模板选择
                if (lstCategories.SelectedIndex >= 0)
                {
                    for (int i = 0; i < clbTypes.CheckedItems.Count; i++)
                    {
                        if (clbTypes.CheckedItems[i] is KeyValuePair<string, string> kvp)
                        {
                            selectedTypes.Add(kvp.Key);
                        }
                    }
                }
            }
            else if (tabControl.SelectedTab == tabPageCustom)
            {
                // 自定义输入
                var customInput = txtCustomTypes.Text.Trim();
                if (!string.IsNullOrWhiteSpace(customInput))
                {
                    // 按逗号分割
                    var parts = customInput.Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var part in parts)
                    {
                        var type = part.Trim().ToLowerInvariant();
                        if (string.IsNullOrEmpty(type)) continue;

                        // 如果是文件夹
                        if (type == "folder" || type == "文件夹")
                        {
                            selectedTypes.Add("folder");
                            continue;
                        }

                        // 确保以 . 开头
                        if (!type.StartsWith("."))
                        {
                            type = "." + type;
                        }

                        selectedTypes.Add(type);
                    }
                }
            }

            if (selectedTypes.Count > 0)
            {
                // 将所有选中类型合并显示在同一行
                var displayNames = selectedTypes
                    .Select(t => TypeDisplayNames.GetValueOrDefault(t, t))
                    .ToList();
                var combinedDisplay = string.Join(", ", displayNames);
                dgvPaths.Rows[rowIndex].Cells[colType.Index].Value = combinedDisplay;
            }
        }
    }

    private void BtnDefaultBrowse_Click(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择默认存储路径",
            ShowNewFolderButton = true
        };
        if (!string.IsNullOrWhiteSpace(txtDefaultPath.Text))
            dialog.SelectedPath = txtDefaultPath.Text;
        if (dialog.ShowDialog() == DialogResult.OK)
            txtDefaultPath.Text = dialog.SelectedPath;
    }

    private void BtnAddType_Click(object? sender, EventArgs e)
    {
        // 创建新的空行
        var rowIndex = dgvPaths.Rows.Add("双击选择类型", "");
        
        // 自动打开类型选择器
        ShowTypeSelectorDialog(rowIndex);
    }

    private void BtnRemoveType_Click(object? sender, EventArgs e)
    {
        if (dgvPaths.SelectedRows.Count == 0) return;
        foreach (var row in dgvPaths.SelectedRows.Cast<DataGridViewRow>())
        {
            if (!row.IsNewRow)
                dgvPaths.Rows.Remove(row);
        }
    }

    // ========== 排除列表相关 ==========

    private void BtnAddExclude_Click(object? sender, EventArgs e)
    {
        var input = Microsoft.VisualBasic.Interaction.InputBox(
            "输入要排除的文件扩展名（如 .exe、.lnk）",
            "添加排除类型", ".exe");

        if (string.IsNullOrWhiteSpace(input)) return;

        var ext = input.Trim().ToLowerInvariant();
        if (!ext.StartsWith('.'))
            ext = "." + ext;

        // 检查是否已存在
        foreach (Control control in flowExcludes.Controls)
        {
            if (control is TagLabel tag && tag.Text == ext)
            {
                MessageBox.Show($"{ext} 已在排除列表中", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        AddExcludeTag(ext);
    }

    private void BtnRemoveExclude_Click(object? sender, EventArgs e)
    {
        // 移除所有选中的标签
        var toRemove = new List<TagLabel>();
        foreach (Control control in flowExcludes.Controls)
        {
            if (control is TagLabel tag && tag.IsSelected)
            {
                toRemove.Add(tag);
            }
        }
        
        foreach (var tag in toRemove)
        {
            flowExcludes.Controls.Remove(tag);
            tag.Dispose();
        }
    }

    /// <summary>
    /// 添加排除标签到 FlowLayoutPanel
    /// </summary>
    private void AddExcludeTag(string text)
    {
        var tag = new TagLabel(text)
        {
            Margin = new Padding(3)
        };
        flowExcludes.Controls.Add(tag);
    }

    // ========== 保存/取消 ==========

    private void BtnSave_Click(object? sender, EventArgs e)
    {
        _config.IsEnabled = chkEnabled.Checked;
        _config.AutoStart = chkAutoStart.Checked;
        _config.MaxRetries = (int)nudRetries.Value;
        _config.DefaultPath = txtDefaultPath.Text.Trim();

        // 从 DataGridView 读取类型路径
        _config.TypePaths.Clear();
        foreach (var row in dgvPaths.Rows.Cast<DataGridViewRow>())
        {
            var display = row.Cells[colType.Index].Value?.ToString();
            var path = row.Cells[colPath.Index].Value?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(display)) continue;

            // 支持一行包含多个类型（逗号分隔）
            var displayParts = display.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var part in displayParts)
            {
                var key = GetKeyFromDisplay(part.Trim());
                _config.TypePaths[key] = path;
            }
        }

        // 从 FlowLayoutPanel 读取排除列表
        var excludedList = new List<string>();
        foreach (Control control in flowExcludes.Controls)
        {
            if (control is TagLabel tag)
            {
                excludedList.Add(tag.Text);
            }
        }
        _config.ExcludedExtensions = excludedList.Distinct().ToList();

        _configManager.Save(_config);
        UpdateAutoStart(_config.AutoStart);
        _saved = true;
        Close();
    }

    private void BtnCancel_Click(object? sender, EventArgs e)
    {
        _saved = false;
        Close();
    }

    // ========== 辅助方法 ==========

    private static string GetKeyFromDisplay(string displayName)
    {
        foreach (var kvp in TypeDisplayNames)
        {
            if (kvp.Value == displayName) return kvp.Key;
        }
        return displayName;
    }

    private static void UpdateAutoStart(bool enable)
    {
        const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string appName = "DesktopStorageManager";
        using var key = Registry.CurrentUser.CreateSubKey(runKey);
        if (enable)
            key.SetValue(appName, $"\"{Application.ExecutablePath}\"");
        else
            key.DeleteValue(appName, false);
    }
}
