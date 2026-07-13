using System.Drawing.Drawing2D;

namespace DesktopStorageManager.UI;

/// <summary>
/// 统一设计令牌（Design Token）与样式助手（手写主题，不依赖任何第三方组件库）。
/// 配色对齐 Ant Design：主色 #1677ff、成功 #52c41a、警告 #faad14、危险 #ff4d4f，
/// 文字/边框/背景分层；字体统一 Microsoft YaHei UI。
/// </summary>
public static class Theme
{
    // ===== 品牌 / 主色 =====
    public static readonly Color Primary       = Color.FromArgb(22, 119, 255);   // #1677ff
    public static readonly Color PrimaryHover  = Color.FromArgb(64, 150, 255);   // #4096ff
    public static readonly Color PrimaryActive = Color.FromArgb(9, 88, 217);      // #0958d9
    public static readonly Color PrimaryLight  = Color.FromArgb(230, 244, 255);  // #e6f4ff

    // ===== 状态色 =====
    public static readonly Color Success = Color.FromArgb(82, 196, 26);    // #52c41a
    public static readonly Color Warning = Color.FromArgb(250, 173, 20);    // #faad14
    public static readonly Color Danger  = Color.FromArgb(255, 77, 79);    // #ff4d4f

    // ===== 文字色 =====
    public static readonly Color Text           = Color.FromArgb(31, 31, 31);     // rgba(0,0,0,.88)
    public static readonly Color TextSecondary = Color.FromArgb(89, 89, 89);     // rgba(0,0,0,.65)
    public static readonly Color TextTertiary  = Color.FromArgb(140, 140, 140);   // rgba(0,0,0,.45)
    public static readonly Color TextOnPrimary = Color.White;

    // ===== 表面 / 背景 =====
    public static readonly Color BgApp     = Color.FromArgb(245, 245, 245); // #f5f5f5
    public static readonly Color Surface  = Color.White;
    public static readonly Color Border   = Color.FromArgb(217, 217, 217); // #d9d9d9
    public static readonly Color CardBorder = Color.FromArgb(102, 102, 102); // #666666  卡片边框专用，明显可见
    public static readonly Color FillHover = Color.FromArgb(242, 242, 242); // #fafafa
    public static readonly Color HeaderBg = Primary;

    public const int Radius = 8;
    public const int Spacing = 16;

    // ===== 字体 =====
    public static Font FontBase(float emSize = 9F, FontStyle style = FontStyle.Regular)
        => new("Microsoft YaHei UI", emSize, style);

    public static readonly Font FontTitle    = new("Microsoft YaHei UI", 15F, FontStyle.Bold);
    public static readonly Font FontSubtitle = new("Microsoft YaHei UI", 9F, FontStyle.Regular);
    public static readonly Font FontSection = new("Microsoft YaHei UI", 11F, FontStyle.Bold);
    public static readonly Font FontStat    = new("Microsoft YaHei UI", 22F, FontStyle.Bold);

    /// <summary>
    /// 应用窗体级基础样式（字体 / 背景 / 前景）。标准 WinForms 无需全局主题引擎，
    /// 各窗体在 InitializeComponent 开头调用一次即可。
    /// </summary>
    public static void Apply(Form form)
    {
        form.Font = FontBase();
        form.BackColor = BgApp;
        form.ForeColor = Text;
    }

    /// <summary>
    /// 全局样式钩子（保留以备兼容调用，无第三方主题引擎时为空实现）。
    /// </summary>
    public static void ApplyGlobal() { }

    // ===== 标准按钮变体（Flat 风格模拟 Ant Design 主/次/危险按钮）=====
    public static void StylePrimaryButton(Button b)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.BackColor = Primary;
        b.ForeColor = TextOnPrimary;
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = PrimaryHover;
        b.FlatAppearance.MouseDownBackColor = PrimaryActive;
        b.Cursor = Cursors.Hand;
    }

    public static void StyleDefaultButton(Button b)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.BackColor = Surface;
        b.ForeColor = Text;
        b.FlatAppearance.BorderColor = Border;
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.MouseOverBackColor = FillHover;
        b.FlatAppearance.MouseDownBackColor = Border;
        b.Cursor = Cursors.Hand;
    }

    public static void StyleDangerButton(Button b)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.BackColor = Danger;
        b.ForeColor = Color.White;
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 100, 102);
        b.FlatAppearance.MouseDownBackColor = Color.FromArgb(217, 48, 51);
        b.Cursor = Cursors.Hand;
    }

    // ===== 表格（标准 DataGridView 按 Design Token 主题化）=====
    public static void StyleDataGridView(DataGridView dgv)
    {
        dgv.BackgroundColor = Surface;
        dgv.BorderStyle = BorderStyle.FixedSingle;
        dgv.Font = FontBase(9F);
        dgv.ForeColor = Text;
        dgv.EnableHeadersVisualStyles = false;
        dgv.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(250, 250, 250);
        dgv.ColumnHeadersDefaultCellStyle.ForeColor = Text;
        dgv.ColumnHeadersDefaultCellStyle.Font = FontBase(9F, FontStyle.Bold);
        dgv.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
        dgv.ColumnHeadersHeight = 40;
        dgv.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        dgv.RowTemplate.Height = 38;
        dgv.DefaultCellStyle.BackColor = Surface;
        dgv.DefaultCellStyle.ForeColor = Text;
        // 选中效果：使用系统默认（统一三页面样式）
        dgv.DefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
        dgv.DefaultCellStyle.SelectionForeColor = SystemColors.HighlightText;
        dgv.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(252, 252, 252);
        dgv.RowHeadersVisible = false;
        dgv.GridColor = Border;
        dgv.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
    }

    /// <summary>
    /// 生成圆角矩形路径。
    /// </summary>
    public static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }
        int d = radius * 2;
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Image? LoadAppIconBitmap()
    {
        try
        {
            var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "app.ico");
            if (File.Exists(iconPath))
                return Icon.ExtractAssociatedIcon(iconPath)?.ToBitmap();
        }
        catch { }
        return null;
    }
}

/// <summary>
/// 卡片容器：白色圆角卡片 + 细边框，对应 Ant Design 的 Card 组件观感（手写绘制）。
/// </summary>
public class CardPanel : Panel
{
    public CardPanel()
    {
        BackColor = Theme.Surface;
        Padding = new Padding(Theme.Spacing);
        DoubleBuffered = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var w = Width;
        var h = Height;
        if (w <= 1 || h <= 1) return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        int bw = 2; // 边框宽度（像素）
        var outerRect = new Rectangle(0, 0, w - 1, h - 1);
        var innerRect = new Rectangle(bw, bw, w - 1 - bw * 2, h - 1 - bw * 2);

        // 1) 整块填充边框色（实心，不再用描边，避免抗锯齿稀释）
        using var outerPath = Theme.RoundedRect(outerRect, Theme.Radius);
        using var borderBrush = new SolidBrush(Theme.CardBorder);
        e.Graphics.FillPath(borderBrush, outerPath);

        // 2) 内部填充白色（Surface），留出 bw 宽边框
        using var innerPath = Theme.RoundedRect(innerRect, Math.Max(0, Theme.Radius - bw));
        using var surfaceBrush = new SolidBrush(Theme.Surface);
        e.Graphics.FillPath(surfaceBrush, innerPath);
    }
}
