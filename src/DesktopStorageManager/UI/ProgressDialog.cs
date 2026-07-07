namespace DesktopStorageManager.UI;

/// <summary>
/// 批量操作进度对话框
/// </summary>
public partial class ProgressDialog : Form
{
    private readonly Label _lblStatus;
    private readonly ProgressBar _progressBar;
    private readonly Label _lblDetail;
    private bool _completed = false;

    public ProgressDialog()
    {
        Text = "桌面搬家进度";
        Size = new Size(400, 180);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;

        // 状态标签
        _lblStatus = new Label
        {
            Text = "准备中...",
            AutoSize = true,
            Location = new Point(20, 20),
            Font = new Font(Font.FontFamily, 10F, FontStyle.Bold)
        };

        // 进度条
        _progressBar = new ProgressBar
        {
            Location = new Point(20, 50),
            Size = new Size(340, 25),
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Style = ProgressBarStyle.Continuous
        };

        // 详细信息标签
        _lblDetail = new Label
        {
            Text = "",
            AutoSize = true,
            Location = new Point(20, 85),
            ForeColor = Color.Gray
        };

        Controls.Add(_lblStatus);
        Controls.Add(_progressBar);
        Controls.Add(_lblDetail);
    }

    /// <summary>
    /// 更新进度
    /// </summary>
    public void UpdateProgress(string currentItem, int completed, int total, string message)
    {
        if (InvokeRequired)
        {
            Invoke(() => UpdateProgress(currentItem, completed, total, message));
            return;
        }

        var percent = total > 0 ? (int)((double)(completed + 1) / total * 100) : 0;
        _progressBar.Value = Math.Min(percent, 100);
        _lblStatus.Text = $"{message} ({completed + 1}/{total})";
        _lblDetail.Text = $"当前项: {currentItem}";
    }

    /// <summary>
    /// 完成操作
    /// </summary>
    public void Complete(string finalMessage, bool success)
    {
        if (InvokeRequired)
        {
            Invoke(() => Complete(finalMessage, success));
            return;
        }

        _completed = true;
        _progressBar.Value = 100;
        _lblStatus.Text = finalMessage;
        _lblStatus.ForeColor = success ? Color.Green : Color.Red;
        _lblDetail.Text = "";
        
        // 2秒后自动关闭
        Task.Delay(2000).ContinueWith(_ => 
        {
            if (!_completed) return;
            if (InvokeRequired)
                Invoke(Close);
            else
                Close();
        });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _completed = true;
        base.OnFormClosing(e);
    }
}
