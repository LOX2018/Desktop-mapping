namespace DesktopStorageManager.UI;

/// <summary>
/// 批量操作进度对话框（统一手写主题风格，标准 WinForms 控件）。
/// </summary>
public class ProgressDialog : Form
{
    private readonly Label _lblStatus;
    private readonly ProgressBar _progressBar;
    private readonly Label _lblDetail;
    private bool _completed = false;

    public ProgressDialog()
    {
        Theme.Apply(this);
        Text = "桌面搬家进度";
        Size = new Size(420, 190);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;

        _lblStatus = new Label
        {
            Text = "准备中...",
            AutoSize = true,
            Location = new Point(24, 22),
            Font = Theme.FontSection,
            ForeColor = Theme.Text
        };

        _progressBar = new ProgressBar
        {
            Location = new Point(24, 56),
            Size = new Size(372, 22),
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Style = ProgressBarStyle.Continuous
        };

        _lblDetail = new Label
        {
            Text = "",
            AutoSize = true,
            Location = new Point(24, 92),
            Font = Theme.FontSubtitle,
            ForeColor = Theme.TextTertiary
        };

        Controls.Add(_lblStatus);
        Controls.Add(_progressBar);
        Controls.Add(_lblDetail);
    }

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
        _lblStatus.ForeColor = success ? Theme.Success : Theme.Danger;
        _lblDetail.Text = "";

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
