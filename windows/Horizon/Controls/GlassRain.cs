using System.Windows;
using System.Windows.Media;
using Horizon.Design;

namespace Horizon.Controls;

/// <summary>
/// Rain on the glass.
///
/// Modelled on what actually happens on a window: most drops cling where they
/// land and never move; new drops keep hitting and merging into them; and once
/// a drop grows past what surface tension can hold it breaks loose and runs
/// down, shedding most of its mass as a wet track behind it.
///
/// That track, not a smooth fading streak, is what reads as rain. Deliberately
/// no specular highlight: a white pin on each drop is what makes them look like
/// bubbles instead of water.
///
/// Drawn over the whole card rather than only the sky, because the card is one
/// sheet of glass and the water runs the full height of it. Hit testing is off,
/// so it never swallows a click meant for the card underneath.
/// </summary>
public sealed class GlassRain : FrameworkElement
{
    private sealed class Bead(double x, double y, double radius, double wobble, double phase)
    {
        public double X = x;
        public double Y = y;
        public double R = radius;
        public double Vy;
        public bool Running;
        public double Impact = 1.0;     // 1 just landed, decays to 0
        public double Phase = phase;
        public bool Gone;

        /// <summary>
        /// Where it has been, drawn as one continuous wet streak. Discrete
        /// residue dots on their own just look like more speckle.
        /// </summary>
        public List<Point> Track = [];

        /// <summary>
        /// The radius at which surface tension gives up, jittered so the drops
        /// do not all start running at the same size.
        /// </summary>
        public double Breakaway => 2.35 + wobble;
    }

    private readonly Random _random = new();
    private readonly List<Bead> _drops = [];
    private double _width, _height;
    private double _spawnCredit;
    private double _intensity = 1.0;

    private readonly double _glassLine;
    private readonly double _radius;
    private Color _tint = Color.FromRgb(158, 168, 184);
    private double _opacity;
    private bool _dark;
    private bool _roundRight = true;

    public GlassRain(Tokens tokens, string theme, double opacity)
    {
        _glassLine = tokens.Layout.GlassLine;
        _radius = tokens.Card.Radius;
        _opacity = opacity;
        _dark = theme == "dark";

        IsHitTestVisible = false;
        Focusable = false;
        SizeChanged += (_, _) => Reclip();
    }

    public bool Active { get; private set; }

    public void SetActive(bool active, double intensity = 1.0)
    {
        Active = active;
        _intensity = intensity;
        if (!active) InvalidateVisual();
    }

    public void SetTint(Color tint)
    {
        _tint = tint;
        InvalidateVisual();
    }

    public void SetOpacityLevel(double opacity) => _opacity = opacity;

    public void SetDark(bool dark) => _dark = dark;

    /// <summary>Square off the right corners while the dashboard is open beside it.</summary>
    public void SetRoundRight(bool rounded)
    {
        _roundRight = rounded;
        Reclip();
    }

    private void Reclip()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        double right = _roundRight ? _radius : 0;
        Clip = CardShapes.RoundedRect(new Rect(0, 0, ActualWidth, ActualHeight),
            _radius, right, right, _radius);
    }

    // -- simulation --------------------------------------------------------

    /// <summary>Advance one frame. Returns true while there is anything to draw.</summary>
    public bool Tick(double dt)
    {
        if (!Active || !IsVisible)
        {
            return false;
        }

        Resize(ActualWidth, Math.Max(0, ActualHeight - _glassLine));
        if (_width <= 0 || _height <= 0) return false;

        Update(Math.Min(dt, 0.05));
        InvalidateVisual();
        return true;
    }

    private void Resize(double width, double height)
    {
        if (Math.Abs(width - _width) < 1 && Math.Abs(height - _height) < 1) return;
        bool grew = height > _height;
        _width = width;
        _height = height;

        if (_drops.Count == 0) Seed(false);
        else if (grew) Seed(true);
    }

    /// <summary>Pre-populate, so the glass never starts bone dry.</summary>
    private void Seed(bool extra)
    {
        int count = (int)(_width * _height / 4200);
        if (!extra) _drops.Clear(); else count /= 3;

        for (int index = 0; index < count; index++)
        {
            _drops.Add(NewDrop(Between(2, _width - 2), Between(2, _height - 2),
                Triangular(0.35, 2.6, 0.75), landed: false));
        }
    }

    private Bead NewDrop(double x, double y, double radius, bool landed) =>
        new(x, y, radius, Between(-0.35, 0.35), Between(0, Math.Tau))
        {
            Impact = landed ? 1.0 : 0.0,
        };

    private void Update(double dt)
    {
        Spawn(dt);
        Promote();

        // A snapshot, because Absorb and Shed both change the list while it is
        // being walked. Python rebinds the list and carries on; C# throws, and
        // the first frame of rain took the whole process with it.
        foreach (Bead drop in _drops.ToArray())
        {
            if (drop.Impact > 0) drop.Impact = Math.Max(0, drop.Impact - dt * 4.0);

            if (!drop.Running)
            {
                if (drop.R >= drop.Breakaway)
                {
                    drop.Running = true;
                    drop.Vy = 6.0;
                    drop.Track = [new Point(drop.X, drop.Y)];
                }
                continue;
            }

            // Gravity, heavily damped by drag on the glass, so the drop crawls
            // rather than falls.
            drop.Vy = Math.Min(52.0, drop.Vy + 34.0 * dt * (drop.R / 3.4));
            drop.Y += drop.Vy * dt * _intensity;
            drop.Phase += dt * 1.6;
            drop.X += Math.Sin(drop.Phase) * 3.4 * dt;

            if (drop.Track.Count == 0 || Math.Abs(drop.Y - drop.Track[^1].Y) > 1.6)
            {
                drop.Track.Add(new Point(drop.X, drop.Y));
                if (drop.Track.Count > 90) drop.Track.RemoveAt(0);
            }

            Absorb(drop);
            Shed(drop, dt);

            if (drop.Y - drop.R > _height + 4 || drop.R < 1.0)
            {
                if (drop.R >= 1.0)
                {
                    drop.Gone = true;               // ran off the bottom
                    continue;
                }
                drop.Running = false;               // too little mass left to move
                drop.Vy = 0.0;
            }
        }

        _drops.RemoveAll(drop => drop.Gone);
    }

    /// <summary>
    /// Sparse on purpose: a uniform speckle reads as noise, not as rain. A few
    /// dozen drops, with the tracks doing the talking.
    /// </summary>
    private int Cap() =>
        Math.Max(18, (int)(_width * _height / 3800 * Math.Clamp(_intensity, 0.7, 2.0)));

    /// <summary>
    /// Keep a few drops actually running. Waiting for accumulation alone leaves
    /// the glass static for a long time on a card this small.
    /// </summary>
    private void Promote()
    {
        int running = _drops.Count(drop => drop.Running);
        int target = 4 + (int)(_height / 170);
        if (running >= target) return;

        Bead? biggest = null;
        foreach (Bead drop in _drops)
        {
            if (drop.Running || drop.Y >= _height * 0.7) continue;
            if (biggest is null || drop.R > biggest.R) biggest = drop;
        }
        if (biggest is null || biggest.R <= 1.2) return;

        biggest.R = Math.Max(biggest.R, 2.6);     // it broke loose because it is heavy
        biggest.Running = true;
        biggest.Vy = 4.0;
        biggest.Track = [new Point(biggest.X, biggest.Y)];
    }

    /// <summary>
    /// New drops landing. A hit either starts a drop or feeds one already
    /// there, and that feeding is what eventually pushes one past breakaway -
    /// so at the population cap it must keep feeding rather than stop spawning,
    /// or the glass freezes into a static speckle and nothing ever runs.
    /// </summary>
    private void Spawn(double dt)
    {
        double rate = _width * _height / 3200 * _intensity;
        _spawnCredit += rate * dt;

        while (_spawnCredit >= 1.0)
        {
            _spawnCredit -= 1.0;
            double x = Between(2, _width - 2);
            double y = Between(2, _height - 2);

            Bead? landedOn = null;
            foreach (Bead drop in _drops)
            {
                double dx = drop.X - x, dy = drop.Y - y;
                if (dx * dx + dy * dy < (drop.R + 2.4) * (drop.R + 2.4))
                {
                    landedOn = drop;
                    break;
                }
            }
            if (landedOn is null && _drops.Count >= Cap() && _drops.Count > 0)
                landedOn = _drops[_random.Next(_drops.Count)];

            if (landedOn is not null)
            {
                // Volumes add, so the radius grows as the root of the sum.
                landedOn.R = Math.Min(5.2, Math.Sqrt(landedOn.R * landedOn.R + 1.35 * 1.35));
                landedOn.Impact = 1.0;
            }
            else
            {
                _drops.Add(NewDrop(x, y, Triangular(0.35, 2.0, 0.7), landed: true));
            }
        }
    }

    /// <summary>A running drop sweeps up whatever is in its path and grows.</summary>
    private void Absorb(Bead runner)
    {
        foreach (Bead other in _drops.ToArray())
        {
            if (ReferenceEquals(other, runner) || other.Running) continue;
            if (Math.Abs(other.X - runner.X) < runner.R * 1.15 &&
                other.Y - runner.Y > -runner.R * 1.4 && other.Y - runner.Y < runner.R * 2.2)
            {
                double absorbed = other.R * 0.92;
                runner.R = Math.Min(5.4, Math.Sqrt(runner.R * runner.R + absorbed * absorbed));
                other.R = 0.0;
            }
        }
        _drops.RemoveAll(drop => drop.R <= 0.12 && !drop.Running);
    }

    /// <summary>Leave residue behind, the wet track a real drop draws.</summary>
    private void Shed(Bead runner, double dt)
    {
        if (_random.NextDouble() >= dt * 13) return;

        double radius = runner.R * Between(0.13, 0.24);
        _drops.Add(NewDrop(runner.X + Between(-0.55, 0.55),
            runner.Y - runner.R * Between(0.7, 1.6), radius, landed: false));
        runner.R = Math.Max(0.9, runner.R - radius * 0.55);
    }

    private double Between(double low, double high) =>
        low + _random.NextDouble() * (high - low);

    private double Triangular(double low, double high, double mode)
    {
        double u = _random.NextDouble();
        double c = (mode - low) / (high - low);
        return u < c
            ? low + Math.Sqrt(u * (high - low) * (mode - low))
            : high - Math.Sqrt((1 - u) * (high - low) * (high - mode));
    }

    // -- drawing -----------------------------------------------------------

    protected override void OnRender(DrawingContext dc)
    {
        if (!Active || _drops.Count == 0) return;
        if (ActualWidth <= 0 || ActualHeight <= _glassLine) return;

        dc.PushTransform(new TranslateTransform(0, _glassLine));

        foreach (Bead drop in _drops)
        {
            if (drop.Running && drop.Track.Count > 1) PaintTrack(dc, drop);
        }
        foreach (Bead drop in _drops)
        {
            if (drop.R >= 0.2) Paint(dc, drop);
        }

        dc.Pop();
    }

    /// <summary>
    /// The damp streak behind a running drop. On a pale card a "clearer"
    /// streak is invisible - white on white - so wet has to read as slightly
    /// darker there, and only on a dark card does it read as lighter.
    /// </summary>
    private void PaintTrack(DrawingContext dc, Bead drop)
    {
        (double Factor, Color Colour)[] passes = _dark
            ?
            [
                (1.7, Color.FromArgb((byte)(0.07 * 255), 255, 255, 255)),
                (0.8, Color.FromArgb((byte)(0.16 * 255), 255, 255, 255)),
            ]
            :
            [
                (1.8, Color.FromArgb((byte)(0.055 * 255), 82, 92, 107)),
                (0.85, Color.FromArgb((byte)(0.115 * 255), 61, 71, 89)),
            ];

        var path = new StreamGeometry();
        using (StreamGeometryContext context = path.Open())
        {
            context.BeginFigure(drop.Track[0], false, false);
            for (int index = 1; index < drop.Track.Count; index++)
                context.LineTo(drop.Track[index], true, false);
            context.LineTo(new Point(drop.X, drop.Y), true, false);
        }
        path.Freeze();

        foreach ((double factor, Color colour) in passes)
        {
            var pen = new Pen(Palette.Brush(Palette.ScaleAlpha(colour, _opacity)),
                Math.Max(0.7, drop.R * factor))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round,
            };
            pen.Freeze();
            dc.DrawGeometry(null, pen, path);
        }
    }

    private void Paint(DrawingContext dc, Bead drop)
    {
        double r = drop.R;
        double alpha = Math.Min(0.68, 0.06 + r * 0.17) * _opacity;

        dc.PushTransform(new TranslateTransform(drop.X, drop.Y));

        Geometry body;
        if (drop.Running && r > 1.2)
        {
            // Pulled into a teardrop: round at the bottom, drawn out behind.
            double tail = Math.Min(3.4, r * 1.25);
            var shape = new StreamGeometry();
            using (StreamGeometryContext context = shape.Open())
            {
                context.BeginFigure(new Point(-r * 0.32, -tail), true, true);
                context.BezierTo(new Point(-r, -tail * 0.2), new Point(-r, r * 0.55),
                    new Point(0, r), true, false);
                context.BezierTo(new Point(r, r * 0.55), new Point(r, -tail * 0.2),
                    new Point(r * 0.32, -tail), true, false);
            }
            shape.Freeze();
            body = shape;
        }
        else
        {
            body = new EllipseGeometry(new Point(0, 0), r, r);
            body.Freeze();
        }

        // The lens: what is behind the glass, but clearer, and a touch brighter
        // at the bottom where the drop focuses.
        double shade = _dark ? 0.72 : 0.55;
        var lens = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, -r),
            EndPoint = new Point(0, r),
            GradientStops =
            {
                new GradientStop(Palette.WithAlpha(Palette.Shade(_tint, shade), alpha * 0.85), 0.0),
                new GradientStop(Palette.WithAlpha(Palette.Shade(_tint, 1.25), alpha), 1.0),
            },
        };
        lens.Freeze();

        // A soft rim, and no bright pin anywhere: that is what made them bubbles.
        var rim = new Pen(
            Palette.Brush(Color.FromArgb((byte)(alpha * (_dark ? 0.16 : 0.26) * 255), 0, 0, 0)),
            Math.Max(0.35, r * 0.15));
        rim.Freeze();
        dc.DrawGeometry(lens, rim, body);

        if (!_dark && r > 1.0)
        {
            // A hint of shadow under the drop, so it sits on the glass.
            dc.DrawEllipse(
                Palette.Brush(Color.FromArgb((byte)(alpha * 0.16 * 255), 46, 54, 69)),
                null, new Point(0, r * 0.42), r * 0.82, r * 0.82);
        }

        if (drop.Impact > 0.05)
        {
            var ring = new Pen(
                Palette.Brush(Color.FromArgb(
                    (byte)(drop.Impact * 0.18 * _opacity * 255), 255, 255, 255)), 0.8);
            ring.Freeze();
            double spread = r + (1 - drop.Impact) * 5.0;
            dc.DrawEllipse(null, ring, new Point(0, 0), spread, spread);
        }

        dc.Pop();
    }
}
