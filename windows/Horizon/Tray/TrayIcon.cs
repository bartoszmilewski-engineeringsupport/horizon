using System.IO;
using System.Drawing;
using System.Windows.Forms;
using Horizon.Services;

namespace Horizon.Tray;

/// <summary>
/// The tray icon owns the lifetime of the app: left click shows or hides the
/// card, right click opens the menu.
///
/// The Linux port needs two processes and a hand-rolled StatusNotifierItem to
/// get that split, because libayatana always hands the shell a menu. Windows
/// has no GTK3/GTK4 divide and NotifyIcon separates the two clicks for free.
/// What Windows does *not* have is a text label beside the icon, so the
/// temperature is drawn into the icon itself and the tooltip carries the rest.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _toggleItem;
    private readonly ToolStripMenuItem _placesItem;
    private Icon? _current;

    public event Action? ToggleRequested;
    public event Action? WeekRequested;
    public event Action? RefreshRequested;
    public event Action? StatsRequested;
    public event Action? SettingsRequested;
    public event Action? QuitRequested;
    public event Action<SavedPlace>? PlaceChosen;

    public TrayIcon()
    {
        _toggleItem = new ToolStripMenuItem("Hide card", null, (_, _) => ToggleRequested?.Invoke());
        _placesItem = new ToolStripMenuItem("Place") { Visible = false };

        var menu = new ContextMenuStrip();
        menu.Items.Add(_toggleItem);
        menu.Items.Add(new ToolStripMenuItem("7-day forecast", null, (_, _) => WeekRequested?.Invoke()));
        menu.Items.Add(_placesItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("System stats", null, (_, _) => StatsRequested?.Invoke()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Refresh", null, (_, _) => RefreshRequested?.Invoke()));
        menu.Items.Add(new ToolStripMenuItem("Settings...", null, (_, _) => SettingsRequested?.Invoke()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Quit", null, (_, _) => QuitRequested?.Invoke()));

        // Icon before Visible, for the same reason as the meters.
        _icon = new NotifyIcon
        {
            Text = "Horizon",
            ContextMenuStrip = menu,
            Icon = Render(null, null),
            Visible = true,
        };
        _current = _icon.Icon;
        _icon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left) ToggleRequested?.Invoke();
        };
    }

    public void SetCardVisible(bool visible) =>
        _toggleItem.Text = visible ? "Hide card" : "Show card";

    /// <summary>
    /// The saved places, with the one on screen ticked. Hidden entirely while
    /// there is only one place to choose from - a submenu with a single item
    /// in it is just a longer way to say nothing.
    /// </summary>
    public void SetPlaces(IReadOnlyList<SavedPlace> places, SavedPlace? active)
    {
        _placesItem.DropDownItems.Clear();
        _placesItem.Visible = places.Count > 1;
        if (!_placesItem.Visible) return;

        foreach (SavedPlace place in places)
        {
            SavedPlace chosen = place;
            _placesItem.DropDownItems.Add(new ToolStripMenuItem(place.Label, null,
                (_, _) => PlaceChosen?.Invoke(chosen))
            {
                Checked = active is not null &&
                          place.SameAs(active.Latitude, active.Longitude),
            });
        }
    }

    /// <summary>
    /// The current reading, in the icon and in the tooltip. NotifyIcon.Text is
    /// capped at 63 characters by the shell, so the place name is trimmed
    /// rather than risking the whole tooltip being dropped.
    /// </summary>
    public void Publish(string? temperature, string tooltip, double? load = null)
    {
        Icon rendered = Render(temperature, load);
        _icon.Icon = rendered;
        Dispose(_current);
        _current = rendered;
        _icon.Text = tooltip.Length > 63 ? tooltip[..60] + "..." : tooltip;
    }

    public void ShowBalloon(string title, string message) =>
        _icon.ShowBalloonTip(4000, title, message, ToolTipIcon.None);

    // -- drawing -----------------------------------------------------------

    /// <summary>
    /// One icon for both halves of the app: the temperature, with the
    /// processor load as a strip along the foot when the dashboard is being
    /// sampled. Four separate icons said the same thing and cost four slots in
    /// a notification area that is already crowded.
    /// </summary>
    private static Icon Render(string? temperature, double? load)
    {
        using Bitmap bitmap = TrayPaint.Canvas();
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            Color ink = TrayPaint.Ink();
            float height = load is null ? TrayPaint.Size : TrayPaint.Size - 6;

            if (string.IsNullOrEmpty(temperature))
            {
                // No reading yet: the dome on its own, as the launcher icon.
                using var pen = new Pen(ink, 2.4f);
                graphics.DrawEllipse(pen, 5, 4, TrayPaint.Size - 10, height - 8);
            }
            else
            {
                // Shrink to fit: "-12" needs more room than "7".
                float size = temperature.Length >= 4 ? 15f : temperature.Length == 3 ? 18f : 21f;
                if (load is not null) size -= 2f;
                TrayPaint.DrawNumber(graphics, temperature, ink,
                    new RectangleF(0, 0, TrayPaint.Size, height), size);
            }

            if (load is double percent)
            {
                float track = TrayPaint.Size - 3f;
                using var empty = new SolidBrush(Color.FromArgb(70, ink));
                graphics.FillRectangle(empty, 2, track, TrayPaint.Size - 4, 3);
                using var filled = new SolidBrush(LoadColour(percent));
                graphics.FillRectangle(filled, 2, track,
                    (TrayPaint.Size - 4) * (float)Math.Clamp(percent / 100.0, 0, 1), 3);
            }
        }
        return TrayPaint.ToIcon(bitmap);
    }

    /// <summary>The same thresholds the gauges on the dashboard use.</summary>
    private static Color LoadColour(double percent) => percent switch
    {
        >= 90 => Color.FromArgb(0xE3, 0x63, 0x3D),
        >= 70 => Color.FromArgb(0xED, 0x9C, 0x4F),
        >= 40 => Color.FromArgb(0xF0, 0xC4, 0x6B),
        _ => Color.FromArgb(0x87, 0xC9, 0xAD),
    };

    private static void Dispose(Icon? icon) => icon?.Dispose();

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        Dispose(_current);
        _current = null;
    }
}
