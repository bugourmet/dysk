using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Dysk.App.Tray;

/// <summary>WinForms NotifyIcon with generated coloured-dot icons (no asset files).</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Dictionary<TrayState, Icon> _icons;
    private readonly ToolStripMenuItem _pause;
    private TrayState? _state;

    public TrayIcon(Action open, Action togglePause, Func<bool> isPaused, Action exit)
    {
        _icons = new()
        {
            [TrayState.Ok] = Dot(Color.FromArgb(46, 160, 67)),
            [TrayState.Warning] = Dot(Color.FromArgb(219, 154, 4)),
            [TrayState.Alert] = Dot(Color.FromArgb(218, 54, 51)),
        };
        _pause = new ToolStripMenuItem("Pause monitoring", null, (_, _) => { togglePause(); _pause!.Checked = isPaused(); });
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Dysk", null, (_, _) => open());
        menu.Items.Add(_pause);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exit());

        _icon = new NotifyIcon { Icon = _icons[TrayState.Ok], Text = "Dysk", Visible = true, ContextMenuStrip = menu };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) open(); };
    }

    public void Update(TrayState state, string tooltip)
    {
        if (_state != state) { _icon.Icon = _icons[state]; _state = state; }
        _icon.Text = tooltip;
    }

    private static Icon Dot(Color c)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var ring = new SolidBrush(Color.FromArgb(230, 30, 30, 30));
            using var fill = new SolidBrush(c);
            g.FillEllipse(ring, 2, 2, 28, 28);
            g.FillEllipse(fill, 5, 5, 22, 22);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        foreach (var i in _icons.Values) i.Dispose();
    }
}
