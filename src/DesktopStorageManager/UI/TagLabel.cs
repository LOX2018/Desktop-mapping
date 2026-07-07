using System.Drawing;
using System.Windows.Forms;

namespace DesktopStorageManager.UI;

/// <summary>
/// 可选择的标签控件，用于显示排除的文件类型
/// </summary>
public class TagLabel : Panel
{
    private readonly Label _label;
    private bool _isSelected;

    public new string Text => _label.Text;
    
    public bool IsSelected 
    { 
        get => _isSelected;
        set 
        {
            _isSelected = value;
            UpdateAppearance();
        }
    }

    public TagLabel(string text)
    {
        AutoSize = true;
        Cursor = Cursors.Hand;
        
        // 创建内部标签
        _label = new Label
        {
            Text = text,
            AutoSize = true,
            Margin = new Padding(8, 4, 8, 4),
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Color.Transparent,
            ForeColor = Color.White
        };
        
        this.Controls.Add(_label);
        
        // 设置默认样式
        UpdateAppearance();
        
        // 添加点击事件
        this.Click += (s, e) => IsSelected = !IsSelected;
        _label.Click += (s, e) => IsSelected = !IsSelected;
    }

    private void UpdateAppearance()
    {
        if (_isSelected)
        {
            // 选中状态：红色背景
            this.BackColor = Color.FromArgb(220, 53, 69);
            this.Padding = new Padding(0);
        }
        else
        {
            // 未选中状态：蓝色背景
            this.BackColor = Color.FromArgb(0, 123, 255);
            this.Padding = new Padding(0);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        
        // 绘制圆角矩形背景
        using var path = new System.Drawing.Drawing2D.GraphicsPath();
        int radius = 8;
        path.AddArc(0, 0, radius, radius, 180, 90);
        path.AddArc(this.Width - radius, 0, radius, radius, 270, 90);
        path.AddArc(this.Width - radius, this.Height - radius, radius, radius, 0, 90);
        path.AddArc(0, this.Height - radius, radius, radius, 90, 90);
        path.CloseFigure();
        
        using var brush = new SolidBrush(this.BackColor);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.FillPath(brush, path);
    }
}
