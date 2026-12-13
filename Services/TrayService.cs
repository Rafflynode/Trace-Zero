using System.Drawing;
using System.Drawing.Drawing2D;
using DrawingColor = System.Drawing.Color;
using Forms = System.Windows.Forms;

namespace LNX.Services;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _openItem;
    private readonly Forms.ToolStripMenuItem _autoClearItem;
    private readonly Forms.ToolStripMenuItem _exitItem;
    private readonly Icon _icon;

    public event Action? OpenRequested;
    public event Action<bool>? AutoClearToggled;
    public event Action? ExitRequested;

    public TrayService(bool autoClearEnabled)
    {
        _icon = CreateTrayIcon();

        var menu = new Forms.ContextMenuStrip();
        _openItem = new Forms.ToolStripMenuItem(Loc.T("Открыть Trace Zero", "Open Trace Zero"));
        _openItem.Click += (_, _) => OpenRequested?.Invoke();

        _autoClearItem = new Forms.ToolStripMenuItem(FormatAutoClearText(autoClearEnabled))
        {
            Checked = autoClearEnabled
        };
        _autoClearItem.Click += (_, _) =>
        {
            bool next = !_autoClearItem.Checked;
            UpdateAutoClearState(next);
            AutoClearToggled?.Invoke(next);
        };

        _exitItem = new Forms.ToolStripMenuItem(Loc.T("Выход", "Exit"));
        _exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(_openItem);
        menu.Items.Add(_autoClearItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "Trace Zero",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke();
    }

    public void UpdateAutoClearState(bool enabled)
    {
        _autoClearItem.Checked = enabled;
        _autoClearItem.Text = FormatAutoClearText(enabled);
    }

    public void UpdateLocalization()
    {
        _openItem.Text = Loc.T("Открыть Trace Zero", "Open Trace Zero");
        _autoClearItem.Text = FormatAutoClearText(_autoClearItem.Checked);
        _exitItem.Text = Loc.T("Выход", "Exit");
    }

    private static string FormatAutoClearText(bool enabled)
        => enabled
            ? Loc.T("Выключить AC", "Disable AC")
            : Loc.T("Включить AC", "Enable AC");

    public void ShowMinimizedBalloon()
    {
        _notifyIcon.ShowBalloonTip(
            1500,
            "Trace Zero",
            Loc.T("Приложение свёрнуто в трей.", "Minimized to system tray."),
            Forms.ToolTipIcon.Info);
    }

    private static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var bgBrush = new SolidBrush(DrawingColor.FromArgb(0, 103, 192));
            using var path = new GraphicsPath();
            int r = 8;
            path.AddArc(0, 0, r, r, 180, 90);
            path.AddArc(32 - r, 0, r, r, 270, 90);
            path.AddArc(32 - r, 32 - r, r, r, 0, 90);
            path.AddArc(0, 32 - r, r, r, 90, 90);
            path.CloseFigure();
            g.FillPath(bgBrush, path);

            using var font = new Font("Segoe UI", 12, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("TZ", font, System.Drawing.Brushes.White, new RectangleF(0, 1, 32, 31), sf);
        }

        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _icon.Dispose();
    }
}
