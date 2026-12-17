using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using Forms = System.Windows.Forms;

namespace MouseCore.Services;

/// <summary>
/// Manages the Windows system tray icon and context menu for background operation.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _toggleHookItem;
    private readonly Forms.ToolStripMenuItem _profilesMenu;
    private Icon? _activeIcon;
    private Icon? _pausedIcon;
    private IntPtr _activeHIcon;
    private IntPtr _pausedHIcon;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? ToggleHookRequested;
    public event Action<string>? SwitchProfileRequested;
    public event Action? ExitRequested;

    public TrayService()
    {
        (_activeIcon, _activeHIcon) = CreateMouseIcon(isActive: true);
        (_pausedIcon, _pausedHIcon) = CreateMouseIcon(isActive: false);

        var menu = new Forms.ContextMenuStrip();
        var openItem = new Forms.ToolStripMenuItem("Open Xinmeng M1 Mouse Control", null, (_, _) => OpenRequested?.Invoke());
        openItem.Font = new Font(openItem.Font, System.Drawing.FontStyle.Bold);

        _toggleHookItem = new Forms.ToolStripMenuItem("Pause Hook", null, (_, _) => ToggleHookRequested?.Invoke());
        _profilesMenu = new Forms.ToolStripMenuItem("Profiles");
        var exitItem = new Forms.ToolStripMenuItem("Exit", null, (_, _) => ExitRequested?.Invoke());

        menu.Items.Add(openItem);
        menu.Items.Add(_toggleHookItem);
        menu.Items.Add(_profilesMenu);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Text = "Xinmeng M1 Mouse Control",
            Icon = _activeIcon,
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke();
    }

    public void UpdateHookState(bool active, string profileName)
    {
        if (_disposed)
            return;

        _notifyIcon.Icon = active ? _activeIcon : _pausedIcon;
        _toggleHookItem.Text = active ? "Pause Hook" : "Enable Hook";
        string status = active ? "Active" : "Paused";
        string tip = $"Xinmeng M1 Mouse Control ({status}) - {profileName}";
        _notifyIcon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    public void UpdateProfiles(IEnumerable<string> profileNames, string activeProfile)
    {
        if (_disposed)
            return;

        _profilesMenu.DropDownItems.Clear();
        foreach (var name in profileNames)
        {
            var item = new Forms.ToolStripMenuItem(name)
            {
                Checked = name.Equals(activeProfile, StringComparison.OrdinalIgnoreCase)
            };
            string captured = name;
            item.Click += (_, _) => SwitchProfileRequested?.Invoke(captured);
            _profilesMenu.DropDownItems.Add(item);
        }
    }

    private static (Icon icon, IntPtr hIcon) CreateMouseIcon(bool isActive)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(Color.Transparent);

        try
        {
            var streamInfo = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/logo.png"));
            if (streamInfo != null)
            {
                using var stream = streamInfo.Stream;
                using var logo = new Bitmap(stream);
                g.DrawImage(logo, 0, 0, 32, 32);
            }
        }
        catch
        {
            using var fallbackBrush = new SolidBrush(Color.FromArgb(239, 68, 68));
            g.FillEllipse(fallbackBrush, 4, 2, 24, 28);
        }

        // Subtle status dot in the bottom-right corner
        using var dotBorder = new SolidBrush(Color.FromArgb(15, 17, 21));
        using var dotBrush = new SolidBrush(isActive ? Color.FromArgb(34, 197, 94) : Color.FromArgb(245, 158, 11));
        g.FillEllipse(dotBorder, 20, 20, 11, 11);
        g.FillEllipse(dotBrush, 22, 22, 7, 7);

        IntPtr hIcon = bmp.GetHicon();
        return (Icon.FromHandle(hIcon), hIcon);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _activeIcon?.Dispose();
        _pausedIcon?.Dispose();
        if (_activeHIcon != IntPtr.Zero) DestroyIcon(_activeHIcon);
        if (_pausedHIcon != IntPtr.Zero) DestroyIcon(_pausedHIcon);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
