using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Ordexa.App;

/// <summary>The notification-area icon: open, start with Windows, keep running when the window closes, exit; and notices.</summary>
internal sealed class Tray : IDisposable
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "Ordexa"; // the uninstaller removes it too (installer\Ordexa.iss)
    private readonly Forms.NotifyIcon _icon;

    public Tray(Action open, Action exit, Func<bool> keepRunning, Action<bool> keepRunningChanged)
    {
        var startWithWindows = new Forms.ToolStripMenuItem(L.Get("Tray_StartWithWindows")) { CheckOnClick = true };
        var keep = new Forms.ToolStripMenuItem(L.Get("Tray_KeepRunning")) { CheckOnClick = true };
        var menu = new Forms.ContextMenuStrip();
        // read when opened: the Settings window may have changed them (set before the handlers below see a change)
        menu.Opening += (_, _) => (startWithWindows.Checked, keep.Checked) = (StartsWithWindows, keepRunning());
        startWithWindows.Click += (_, _) => StartsWithWindows = startWithWindows.Checked;
        keep.Click += (_, _) => keepRunningChanged(keep.Checked);
        menu.Items.Add(L.Get("Tray_Open"), null, (_, _) => open());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(startWithWindows);
        menu.Items.Add(keep);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L.Get("Tray_Exit"), null, (_, _) => exit());

        using var iconFile = Application.GetResourceStream(new Uri("pack://application:,,,/Ordexa.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(iconFile, Forms.SystemInformation.SmallIconSize),
            Text = L.Get("AppTitle"),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                open();
        };
        _icon.BalloonTipClicked += (_, _) => open();
    }

    /// <summary>A Windows notification from Ordexa; clicking it opens the window.</summary>
    public void Notify(string text) => _icon.ShowBalloonTip(5000, L.Get("AppTitle"), text, Forms.ToolTipIcon.None);

    /// <summary>Ordexa starts hidden at sign-in (the Run entry in the registry).</summary>
    public static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value)
                key.SetValue(RunValue, $"\"{Environment.ProcessPath}\" {App.TrayArgument}");
            else
                key.DeleteValue(RunValue, throwOnMissingValue: false);
        }
    }

    public void Dispose()
    {
        _icon.Visible = false; // otherwise the icon lingers until the mouse passes over it
        _icon.Dispose();
    }
}
