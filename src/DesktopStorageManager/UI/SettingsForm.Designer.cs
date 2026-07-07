using System.Drawing;

namespace DesktopStorageManager.UI;

partial class SettingsForm
{
    private System.ComponentModel.IContainer components = null;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
            components.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        chkEnabled = new CheckBox();
        chkAutoStart = new CheckBox();
        lblRetries = new Label();
        nudRetries = new NumericUpDown();
        grpGeneral = new GroupBox();
        grpPaths = new GroupBox();
        dgvPaths = new DataGridView();
        colType = new DataGridViewTextBoxColumn();
        colPath = new DataGridViewTextBoxColumn();
        lblDefaultPath = new Label();
        txtDefaultPath = new TextBox();
        btnDefaultBrowse = new Button();
        btnAddType = new Button();
        btnRemoveType = new Button();
        grpExcludes = new GroupBox();
        flowExcludes = new FlowLayoutPanel();
        btnAddExclude = new Button();
        btnRemoveExclude = new Button();
        lblExcludeHint = new Label();
        btnSave = new Button();
        btnCancel = new Button();
        ((System.ComponentModel.ISupportInitialize)nudRetries).BeginInit();
        ((System.ComponentModel.ISupportInitialize)dgvPaths).BeginInit();
        grpGeneral.SuspendLayout();
        grpPaths.SuspendLayout();
        grpExcludes.SuspendLayout();
        SuspendLayout();

        // 加载自定义图标
        var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "app.ico");
        if (File.Exists(iconPath))
        {
            Icon = new Icon(iconPath);
        }

        // chkEnabled
        chkEnabled.AutoSize = true;
        chkEnabled.Location = new Point(15, 25);
        chkEnabled.Text = "启用自动归档";
        chkEnabled.Checked = true;

        // chkAutoStart
        chkAutoStart.AutoSize = true;
        chkAutoStart.Location = new Point(15, 52);
        chkAutoStart.Text = "开机自启动";

        // lblRetries
        lblRetries.AutoSize = true;
        lblRetries.Location = new Point(180, 26);
        lblRetries.Text = "最大重试:";

        // nudRetries
        nudRetries.Location = new Point(260, 23);
        nudRetries.Size = new Size(55, 23);
        nudRetries.Minimum = 1;
        nudRetries.Maximum = 10;
        nudRetries.Value = 3;

        // grpGeneral
        grpGeneral.Location = new Point(12, 12);
        grpGeneral.Size = new Size(576, 85);
        grpGeneral.Text = "常规设置";
        grpGeneral.Controls.Add(chkEnabled);
        grpGeneral.Controls.Add(chkAutoStart);
        grpGeneral.Controls.Add(lblRetries);
        grpGeneral.Controls.Add(nudRetries);

        // dgvPaths
        dgvPaths.Location = new Point(15, 25);
        dgvPaths.Size = new Size(546, 160);
        dgvPaths.AllowUserToAddRows = false;
        dgvPaths.AllowUserToDeleteRows = false;
        dgvPaths.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        dgvPaths.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        dgvPaths.RowHeadersVisible = false;
        dgvPaths.Columns.AddRange(new DataGridViewColumn[] { colType, colPath });

        // colType
        colType.HeaderText = "类型";
        colType.ReadOnly = true;
        colType.FillWeight = 30;

        // colPath
        colPath.HeaderText = "目标路径（留空则使用默认路径）";
        colPath.FillWeight = 70;

        // lblDefaultPath
        lblDefaultPath.AutoSize = true;
        lblDefaultPath.Location = new Point(15, 195);
        lblDefaultPath.Text = "默认存储路径:";

        // txtDefaultPath
        txtDefaultPath.Location = new Point(120, 192);
        txtDefaultPath.Size = new Size(340, 23);
        txtDefaultPath.ReadOnly = true;

        // btnDefaultBrowse
        btnDefaultBrowse.Location = new Point(470, 190);
        btnDefaultBrowse.Size = new Size(80, 27);
        btnDefaultBrowse.Text = "浏览...";
        btnDefaultBrowse.Click += BtnDefaultBrowse_Click;

        // btnAddType
        btnAddType.Location = new Point(15, 225);
        btnAddType.Size = new Size(100, 28);
        btnAddType.Text = "添加类型...";
        btnAddType.Click += BtnAddType_Click;

        // btnRemoveType
        btnRemoveType.Location = new Point(125, 225);
        btnRemoveType.Size = new Size(100, 28);
        btnRemoveType.Text = "移除选中";
        btnRemoveType.Click += BtnRemoveType_Click;

        // grpPaths
        grpPaths.Location = new Point(12, 105);
        grpPaths.Size = new Size(576, 263);
        grpPaths.Text = "按类型单独设置目标路径（可选）";
        grpPaths.Controls.Add(dgvPaths);
        grpPaths.Controls.Add(lblDefaultPath);
        grpPaths.Controls.Add(txtDefaultPath);
        grpPaths.Controls.Add(btnDefaultBrowse);
        grpPaths.Controls.Add(btnAddType);
        grpPaths.Controls.Add(btnRemoveType);

        // lblExcludeHint
        lblExcludeHint.AutoSize = true;
        lblExcludeHint.Location = new Point(15, 22);
        lblExcludeHint.Text = "以下扩展名的文件将不会被处理：";

        // flowExcludes - 横向排列的排除列表
        flowExcludes.Location = new Point(15, 48);
        flowExcludes.Size = new Size(440, 100);
        flowExcludes.FlowDirection = FlowDirection.LeftToRight;
        flowExcludes.WrapContents = true;
        flowExcludes.AutoScroll = true;
        flowExcludes.BorderStyle = BorderStyle.FixedSingle;

        // btnAddExclude
        btnAddExclude.Location = new Point(465, 48);
        btnAddExclude.Size = new Size(100, 28);
        btnAddExclude.Text = "添加...";
        btnAddExclude.Click += BtnAddExclude_Click;

        // btnRemoveExclude
        btnRemoveExclude.Location = new Point(465, 84);
        btnRemoveExclude.Size = new Size(100, 28);
        btnRemoveExclude.Text = "移除选中";
        btnRemoveExclude.Click += BtnRemoveExclude_Click;

        // grpExcludes
        grpExcludes.Location = new Point(12, 376);
        grpExcludes.Size = new Size(576, 162);
        grpExcludes.Text = "排除的文件类型";
        grpExcludes.Controls.Add(lblExcludeHint);
        grpExcludes.Controls.Add(flowExcludes);
        grpExcludes.Controls.Add(btnAddExclude);
        grpExcludes.Controls.Add(btnRemoveExclude);

        // btnSave
        btnSave.Location = new Point(420, 548);
        btnSave.Size = new Size(80, 30);
        btnSave.Text = "保存";
        btnSave.Click += BtnSave_Click;

        // btnCancel
        btnCancel.Location = new Point(508, 548);
        btnCancel.Size = new Size(80, 30);
        btnCancel.Text = "取消";
        btnCancel.Click += BtnCancel_Click;

        // SettingsForm
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(600, 590);
        Controls.Add(grpGeneral);
        Controls.Add(grpPaths);
        Controls.Add(grpExcludes);
        Controls.Add(btnSave);
        Controls.Add(btnCancel);
        btnSave.BringToFront();
        btnCancel.BringToFront();
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimumSize = new Size(550, 580);
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Text = "藏宝鼠 - 设置";
        grpGeneral.ResumeLayout(false);
        grpGeneral.PerformLayout();
        grpPaths.ResumeLayout(false);
        grpPaths.PerformLayout();
        grpExcludes.ResumeLayout(false);
        grpExcludes.PerformLayout();
        flowExcludes.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)nudRetries).EndInit();
        ((System.ComponentModel.ISupportInitialize)dgvPaths).EndInit();
        ResumeLayout(false);
    }

    private CheckBox chkEnabled;
    private CheckBox chkAutoStart;
    private Label lblRetries;
    private NumericUpDown nudRetries;
    private GroupBox grpGeneral;
    private GroupBox grpPaths;
    private DataGridView dgvPaths;
    private DataGridViewTextBoxColumn colType;
    private DataGridViewTextBoxColumn colPath;
    private Label lblDefaultPath;
    private TextBox txtDefaultPath;
    private Button btnDefaultBrowse;
    private Button btnAddType;
    private Button btnRemoveType;
    private GroupBox grpExcludes;
    private FlowLayoutPanel flowExcludes;
    private Button btnAddExclude;
    private Button btnRemoveExclude;
    private Label lblExcludeHint;
    private Button btnSave;
    private Button btnCancel;
}
