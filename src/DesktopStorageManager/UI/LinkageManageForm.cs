using DesktopStorageManager.Services;
using DesktopStorageManager.Utils;
using DesktopStorageManager.Watcher;

namespace DesktopStorageManager.UI;

/// <summary>
/// 联动记录批量管理：勾选多条记录后一次性删除索引。
/// </summary>
public class LinkageManageForm : Form
{
    private readonly ShortcutIndexStore _store;
    private readonly Action? _onChanged;
    /// <summary>内嵌到主窗体时，点「关闭」触发此事件切回主页面（取代独立窗体的 Close）。</summary>
    public event EventHandler? RequestReturn;
    private readonly OperationService _op = new();
    private readonly string _desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private DataGridView _dgv = null!;

    public LinkageManageForm(ShortcutIndexStore store, Action? onChanged = null)
    {
        _store = store;
        _onChanged = onChanged;
        InitializeComponent();
        Load += (_, _) => RefreshGrid();
    }

    private void InitializeComponent()
    {
        Theme.Apply(this);
        Text = "管理联动记录";
        Size = new Size(1000, 700);
        StartPosition = FormStartPosition.CenterParent;
        var icon = Theme.LoadAppIconBitmap();
        if (icon != null) Icon = Icon.FromHandle(((Bitmap)icon).GetHicon());

        // 工具栏
        var toolStrip = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 48,
            BackColor = Theme.Surface,
            Padding = new Padding(12, 8, 12, 8),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        var btnSelectAll = MakeBtn("全选");
        btnSelectAll.Click += (_, _) => SetChecked(true);
        var btnInvert = MakeBtn("反选");
        btnInvert.Click += (_, _) => InvertChecked();
        var btnDelete = MakeBtn("删除选中", true);
        btnDelete.Click += (_, _) => DeleteSelected();
        var btnUndo = MakeBtn("撤销选中", false);
        btnUndo.Click += (_, _) => UndoSelected();
        var btnCleanupMissing = MakeBtn("清理离线缺失", false);
        btnCleanupMissing.Click += (_, _) => CleanupMissingShortcuts();
        var btnRefresh = MakeBtn("刷新");
        btnRefresh.Click += (_, _) => RefreshGrid();
        var btnClose = MakeBtn("关闭", true);
        btnClose.Click += (_, _) => RequestReturn?.Invoke(this, EventArgs.Empty);
        toolStrip.Controls.AddRange(new Control[] { btnSelectAll, btnInvert, btnDelete, btnUndo, btnCleanupMissing, btnRefresh, btnClose });

        // 表格（首列为勾选列，其余只读）
        _dgv = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoGenerateColumns = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = true,
            BorderStyle = BorderStyle.None,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };
        Theme.StyleDataGridView(_dgv);
        // 勾选列、状态列保持固定宽度；其余列按比例填满整行
        var colSel = new DataGridViewCheckBoxColumn { Name = "colSel", HeaderText = "", MinimumWidth = 36 };
        colSel.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        var colShortcut = new DataGridViewTextBoxColumn { Name = "colShortcut", HeaderText = "快捷方式", DataPropertyName = "ShortcutName", ReadOnly = true, FillWeight = 22 };
        var colTarget = new DataGridViewTextBoxColumn { Name = "colTarget", HeaderText = "联动目录", DataPropertyName = "TargetPath", ReadOnly = true, FillWeight = 56 };
        var colStatus = new DataGridViewTextBoxColumn { Name = "colStatus", HeaderText = "状态", DataPropertyName = "Status", ReadOnly = true, MinimumWidth = 90 };
        colStatus.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        _dgv.Columns.Add(colSel);
        _dgv.Columns.Add(colShortcut);
        _dgv.Columns.Add(colTarget);
        _dgv.Columns.Add(colStatus);
        _dgv.Columns.Add(new DataGridViewTextBoxColumn { Name = "colShortcutPath", DataPropertyName = "ShortcutPath", Visible = false });

        var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgApp, Padding = new Padding(12) };
        content.Controls.Add(_dgv);

        Controls.Add(content);
        Controls.Add(toolStrip);
    }

    private Button MakeBtn(string text, bool primary = false)
    {
        var btn = new Button
        {
            Text = text,
            Size = new Size(Math.Max(80, text.Length * 14 + 28), 32),
            Margin = new Padding(0, 0, 8, 0),
            Cursor = Cursors.Hand
        };
        if (primary) Theme.StylePrimaryButton(btn);
        else Theme.StyleDefaultButton(btn);
        return btn;
    }

    private void RefreshGrid()
    {
        _store.Load();
        var rows = _store.GetEntries()
            .OrderByDescending(r => r.CreatedAt)
            .Select(r =>
            {
                bool lnkExists = File.Exists(r.ShortcutPath);
                bool exists = File.Exists(r.TargetPath) || Directory.Exists(r.TargetPath);
                string status = !lnkExists ? "快捷方式缺失" : exists ? "有效" : "目标缺失";
                return new ManageRow
                {
                    ShortcutName = Path.GetFileName(r.ShortcutPath),
                    TargetPath = r.TargetPath,
                    Status = status,
                    ShortcutPath = r.ShortcutPath
                };
            }).ToList();
        _dgv.DataSource = rows;
    }

    private static bool IsChecked(DataGridViewRow row) => row.Cells["colSel"].Value is true;

    private void SetChecked(bool value)
    {
        foreach (DataGridViewRow row in _dgv.Rows)
            row.Cells["colSel"].Value = value;
        _dgv.Refresh();
    }

    private void InvertChecked()
    {
        foreach (DataGridViewRow row in _dgv.Rows)
            row.Cells["colSel"].Value = !IsChecked(row);
        _dgv.Refresh();
    }

    private void DeleteSelected()
    {
        // 提交当前正在编辑的勾选单元格，避免焦点未离开导致取值滞后
        _dgv.EndEdit();

        var targets = new List<string>();
        foreach (DataGridViewRow row in _dgv.Rows)
        {
            if (IsChecked(row) && row.Cells["colShortcutPath"].Value is string sp && !string.IsNullOrEmpty(sp))
                targets.Add(sp);
        }

        if (targets.Count == 0)
        {
            MessageBox.Show("请先勾选要删除的联动记录。", "批量删除", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var result = MessageBox.Show(
            $"将删除选中的 {targets.Count} 条联动记录索引（仅清除索引，不影响实际文件和快捷方式），是否继续？",
            "批量删除", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (result != DialogResult.Yes) return;

        foreach (var sp in targets)
            _store.Remove(sp);

        RefreshGrid();
        _onChanged?.Invoke();
        MessageBox.Show($"已删除 {targets.Count} 条联动记录。", "批量删除", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>
    /// 撤销选中：把勾选且目标数据仍存在的记录移回桌面，并删除归档快捷方式。
    /// </summary>
    private void UndoSelected()
    {
        _dgv.EndEdit();

        var rows = new List<(string ShortcutPath, string TargetPath)>();
        foreach (DataGridViewRow row in _dgv.Rows)
        {
            if (!IsChecked(row)) continue;
            var sp = row.Cells["colShortcutPath"].Value as string;
            var tp = row.Cells["colTarget"].Value as string;
            if (!string.IsNullOrEmpty(sp) && !string.IsNullOrEmpty(tp))
                rows.Add((sp, tp));
        }

        if (rows.Count == 0)
        {
            MessageBox.Show("请先勾选要撤销的联动记录。", "撤销归档", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        int ok = 0, skip = 0, fail = 0;
        foreach (var (sp, tp) in rows)
        {
            // 仅处理目标数据仍在的记录
            if (!File.Exists(tp) && !Directory.Exists(tp)) { skip++; continue; }
            var (success, _) = _op.UndoArchive(_desktopPath, sp, tp);
            if (success)
            {
                _store.Remove(sp);
                ok++;
            }
            else fail++;
        }

        RefreshGrid();
        _onChanged?.Invoke();
        var msg = $"撤销完成：成功 {ok}，跳过（目标已缺失）{skip}，失败 {fail}。";
        MessageBox.Show(msg, "撤销归档", MessageBoxButtons.OK,
            ok > 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    /// <summary>
    /// 清理“离线缺失”的联动记录：快捷方式已不在桌面（离线删除/移走），但其目标仍留在磁盘。
    /// 必须先经用户确认，避免误删“被移到别处”的真实数据。
    /// </summary>
    private void CleanupMissingShortcuts()
    {
        _dgv.EndEdit();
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
        RefreshGrid();
        _onChanged?.Invoke();
        MessageBox.Show(
            $"清理完成：删除目标 {deleted} 项，仅清理索引 {indexOnly} 项，失败 {failed} 项。",
            "清理离线缺失", MessageBoxButtons.OK,
            failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private class ManageRow
    {
        public string ShortcutName { get; set; } = "";
        public string TargetPath { get; set; } = "";
        public string Status { get; set; } = "";
        public string ShortcutPath { get; set; } = "";
    }
}
