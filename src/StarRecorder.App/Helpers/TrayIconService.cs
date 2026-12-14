using System;
using System.Drawing;
using System.Windows.Forms;

namespace StarRecorder.App.Helpers;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private bool _disposed;
    private bool _ownsIcon;
    private Icon? _currentIcon;

    public event EventHandler? ShowWindowRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Star Recorder",
            Visible = true
        };

        _notifyIcon.DoubleClick += NotifyIcon_DoubleClick;

        ContextMenuStrip menu = new();

        ToolStripMenuItem showItem = new("Show Star Recorder");
        showItem.Click += ShowItem_Click;

        ToolStripMenuItem exitItem = new("Exit");
        exitItem.Click += ExitItem_Click;

        menu.Items.Add(showItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon.ContextMenuStrip = menu;
    }

    public void SetText(string text)
    {
        if (_disposed)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            text = "Star Recorder";
        }

        _notifyIcon.Text = text.Length > 63 ? text.Substring(0, 63) : text;
    }

    public void SetIconFromFile(string iconPath)
    {
        if (_disposed || string.IsNullOrWhiteSpace(iconPath))
        {
            return;
        }

        try
        {
            Icon newIcon = new(iconPath);

            _notifyIcon.Icon = newIcon;

            if (_ownsIcon)
            {
                _currentIcon?.Dispose();
            }

            _currentIcon = newIcon;
            _ownsIcon = true;
        }
        catch
        {
            // Keep the current icon if the file cannot be loaded.
        }
    }

    public void ShowMessage(string title, string text)
    {
        if (_disposed)
        {
            return;
        }

        string safeText = text.Length > 220 ? text.Substring(0, 220) : text;

        _notifyIcon.ShowBalloonTip(
            4000,
            title,
            safeText,
            ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _notifyIcon.DoubleClick -= NotifyIcon_DoubleClick;
        _notifyIcon.Visible = false;

        if (_notifyIcon.ContextMenuStrip is not null)
        {
            foreach (ToolStripItem item in _notifyIcon.ContextMenuStrip.Items)
            {
                if (item is ToolStripMenuItem menuItem)
                {
                    if (menuItem.Text == "Show Star Recorder")
                    {
                        menuItem.Click -= ShowItem_Click;
                    }
                    else if (menuItem.Text == "Exit")
                    {
                        menuItem.Click -= ExitItem_Click;
                    }
                }
            }

            _notifyIcon.ContextMenuStrip.Dispose();
        }

        _notifyIcon.Dispose();

        if (_ownsIcon)
        {
            _currentIcon?.Dispose();
        }
    }

    private void NotifyIcon_DoubleClick(object? sender, EventArgs e)
    {
        ShowWindowRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ShowItem_Click(object? sender, EventArgs e)
    {
        ShowWindowRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ExitItem_Click(object? sender, EventArgs e)
    {
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }
}
