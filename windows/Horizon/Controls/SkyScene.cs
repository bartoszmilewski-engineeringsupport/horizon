using System.Windows;
using System.Windows.Media;
using Horizon.Design;

namespace Horizon.Controls;

/// <summary>
/// The sky above the glass.
///
/// A plain disc only ever says "sun". This paints what the sky is actually
/// doing: the disc stays for clear weather, clouds roll in and thicken as
/// conditions worsen, rain and snow fall behind the glass, and a storm lights
/// the whole sky. Everything is drawn from the condition colours in
/// design-tokens.json, so the scene and the palette of the card can never
/// disagree, and everything is clipped to the disc, so the weather never
/// bleeds across the card.
/// </summary>
public sealed class SkyScene
{
    private sealed class Particle
    {
        public double X, Y, Speed, Length, Sway, Phase, Size;

        public Particle(Random random, double width, double height, bool snow) =>
            Reset(random, width, height, snow, first: true);

        public void Reset(Random random, double width, double height, bool snow,
            bool first = false)
        {
            X = Between(random, -10, width + 10);
            Y = first ? Between(random, 0, height) : Between(random, -24, -4);
            if (snow)
            {
                Speed = Between(random, 9, 20);
                Size = Between(random, 1.0, 2.2);
                Length = 0.0;
            }
            else
            {
                Speed = Between(random, 70, 118);
                Length = Between(random, 7, 15);
                Size = Between(random, 0.7, 1.25);
            }
            Sway = Between(random, 0.4, 1.6);
            Phase = Between(random, 0, Math.Tau);
        }

        private static double Between(Random random, double low, double high) =>
            low + random.NextDouble() * (high - low);
    }

    private readonly Random _random = new();
    private readonly List<Particle> _particles = [];
    private double _width, _height;
    private double _drift;
    private double _flash;
    private double _nextFlash;

    public string Condition { get; set; } = "sunny";

    public SkyScene() => _nextFlash = 2.5 + _random.NextDouble() * 3.5;

    /// <summary>The porthole. Everything the weather does is drawn inside it.</summary>
    public static (double CenterX, double CenterY, double Radius) DiscGeometry(
        double width, double glassY, double rise)
    {
        double radius = glassY * 0.52;
        double restY = glassY * 0.93;
        double centerY = restY + (1 - rise) * (glassY + radius - restY);
        return (width / 2, centerY, radius);
    }

    // -- simulation --------------------------------------------------------

    public void Update(double dt, string condition, double width, double height)
    {
        dt = Math.Min(dt, 0.05);
        Condition = condition;
        bool resized = Math.Abs(width - _width) > 1 || Math.Abs(height - _height) > 1;
        _width = width;
        _height = height;

        bool snow = condition == "snow";
        bool wants = condition is "rain" or "storm" or "snow";
        int target = !wants ? 0 : snow ? 54 : 90;
        if (condition == "storm") target = 120;

        if (resized) _particles.Clear();
        while (_particles.Count > target) _particles.RemoveAt(_particles.Count - 1);
        while (_particles.Count < target)
            _particles.Add(new Particle(_random, width, height, snow));

        _drift += dt;
        foreach (Particle particle in _particles)
        {
            particle.Phase += dt * 1.4;
            particle.Y += particle.Speed * dt;
            particle.X += Math.Sin(particle.Phase) * particle.Sway * (snow ? 2.4 : 0.6);
            if (particle.Y - particle.Length > height + 8)
                particle.Reset(_random, width, height, snow);
        }

        if (condition == "storm")
        {
            _nextFlash -= dt;
            if (_nextFlash <= 0)
            {
                _flash = 1.0;
                _nextFlash = 3.0 + _random.NextDouble() * 4.5;
            }
            _flash = Math.Max(0.0, _flash - dt * 3.2);
        }
        else
        {
            _flash = 0.0;
        }
    }

    // -- painting ----------------------------------------------------------

    public void Draw(DrawingContext dc, double width, double glassY, Color top,
        Color bottom, double rise, double opacity, bool dark)
    {
        (double centerX, double centerY, double radius) = DiscGeometry(width, glassY, rise);
        if (radius <= 0) return;

        // 1. the disc itself - the sky behind whatever weather is staged on it
        Disc(dc, centerX, centerY, radius, top, bottom, opacity);

        // 2. everything else is clipped to the disc, so clouds, rain and
        //    lightning stay inside the circle instead of bleeding across the card
        dc.PushClip(new EllipseGeometry(new Point(centerX, centerY), radius, radius));
        dc.PushTransform(new TranslateTransform(centerX - radius, centerY - radius));
        double span = radius * 2;

        if (Condition is "partly" or "cloudy" or "rain" or "storm" or "snow" or "fog")
            Clouds(dc, span, top, bottom, opacity, Condition, dark);

        if (_particles.Count > 0)
            Precipitation(dc, bottom, opacity);

        if (Condition == "storm" && _flash > 0.01)
            Lightning(dc, span, opacity);

        if (Condition == "fog")
            Fog(dc, span, top, opacity);

        dc.Pop();
        dc.Pop();

        // 3. sheen over the whole disc, so the staging reads as one object
        Sheen(dc, centerX, centerY, radius, opacity);
    }

    private static void Disc(DrawingContext dc, double centerX, double centerY,
        double radius, Color top, Color bottom, double opacity)
    {
        var gradient = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(centerX - radius * 0.6, centerY - radius),
            EndPoint = new Point(centerX + radius * 0.5, centerY + radius),
            GradientStops =
            {
                new GradientStop(Palette.WithAlpha(top, opacity), 0.0),
                new GradientStop(Palette.WithAlpha(bottom, opacity), 1.0),
            },
        };
        gradient.Freeze();
        dc.DrawEllipse(gradient, null, new Point(centerX, centerY), radius, radius);
    }

    private static void Sheen(DrawingContext dc, double centerX, double centerY,
        double radius, double opacity)
    {
        var highlight = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = new Point(centerX, centerY),
            GradientOrigin = new Point(centerX - radius * 0.34, centerY - radius * 0.42),
            RadiusX = radius * 1.15,
            RadiusY = radius * 1.15,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(
                    (byte)Math.Round(0.26 * opacity * 255), 255, 255, 255), 0.0),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0),
            },
        };
        highlight.Freeze();
        dc.DrawEllipse(highlight, null, new Point(centerX, centerY), radius, radius);
    }

    /// <summary>
    /// One soft lobe of a cloud - a radial gradient, so the edge dissolves
    /// instead of drawing a hard circle. The colour is held most of the way out
    /// and then falls off fast: a long soft falloff makes a cloud look like an
    /// out-of-focus smudge.
    /// </summary>
    private static void Puff(DrawingContext dc, double x, double y, double r,
        Color color, double alpha)
    {
        if (r <= 0 || alpha <= 0.002) return;
        var gradient = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = new Point(x, y),
            GradientOrigin = new Point(x, y - r * 0.15),
            RadiusX = r,
            RadiusY = r,
            GradientStops =
            {
                new GradientStop(Palette.WithAlpha(color, alpha), 0.0),
                new GradientStop(Palette.WithAlpha(color, alpha * 0.96), 0.78),
                new GradientStop(Palette.WithAlpha(color, 0.0), 1.0),
            },
        };
        gradient.Freeze();
        dc.DrawEllipse(gradient, null, new Point(x, y), r, r);
    }

    private static readonly (double Dx, double Dy, double R)[] Lobes =
    [
        (-1.15, 0.18, 0.62), (-0.45, -0.22, 0.86), (0.35, -0.34, 0.95),
        (1.10, 0.02, 0.70), (0.15, 0.30, 0.78), (-0.75, 0.34, 0.62),
    ];

    private static void Cloud(DrawingContext dc, double cx, double cy, double scale,
        Color color, double alpha, double opacity)
    {
        // Shaded belly first, so the cloud has a lit top and a heavy underside
        // instead of being one flat tone.
        Color belly = Palette.Shade(color, 0.72);
        foreach ((double dx, double dy, double r) in Lobes)
            Puff(dc, cx + dx * scale, cy + (dy + 0.26) * scale, r * scale * 0.94,
                belly, alpha * 0.55 * opacity);
        foreach ((double dx, double dy, double r) in Lobes)
            Puff(dc, cx + dx * scale, cy + dy * scale, r * scale, color, alpha * opacity);
    }

    /// <summary>
    /// Clouds staged inside the disc. Coordinates are 0..span, the bounding box
    /// of the disc, and the caller has already clipped to the circle.
    /// </summary>
    private void Clouds(DrawingContext dc, double span, Color top, Color bottom,
        double opacity, string condition, bool dark)
    {
        bool heavy = condition is "rain" or "storm" or "snow";
        Color baseColor = Palette.Shade(bottom, heavy ? 0.80 : 0.92);
        Color light = Palette.Shade(top, 1.12);
        if (dark) baseColor = Palette.Shade(baseColor, 0.82);

        double back = Math.Sin(_drift * 0.055) * span * 0.07;
        double front = Math.Sin(_drift * 0.085 + 1.3) * span * 0.10;

        var layers = new List<(double Cx, double Cy, double Scale, Color Color, double Alpha)>
        {
            (span * 0.34 + back, span * 0.40, span * 0.20, light, 0.72),
        };
        if (condition != "partly")
            layers.Add((span * 0.70 + back * 0.7, span * 0.34, span * 0.16, light, 0.62));

        layers.Add((span * 0.50 + front, span * 0.56, span * 0.24, baseColor,
            heavy ? 0.95 : 0.88));
        if (heavy)
        {
            layers.Add((span * 0.22 + front * 0.8, span * 0.62, span * 0.19,
                Palette.Shade(baseColor, 0.90), 0.86));
            layers.Add((span * 0.80 + front * 0.6, span * 0.60, span * 0.18,
                Palette.Shade(baseColor, 0.95), 0.84));
        }

        foreach ((double cx, double cy, double scale, Color color, double alpha) in layers)
            Cloud(dc, cx, cy, scale, color, alpha, opacity);
    }

    private void Precipitation(DrawingContext dc, Color bottom, double opacity)
    {
        bool snow = Condition == "snow";
        Color color = snow ? Colors.White : Palette.Shade(bottom, 1.45);

        if (snow)
        {
            SolidColorBrush brush = Palette.Brush(Palette.WithAlpha(color, 0.55 * opacity));
            foreach (Particle particle in _particles)
                dc.DrawEllipse(brush, null, new Point(particle.X, particle.Y),
                    particle.Size, particle.Size);
            return;
        }

        Color stroke = Palette.WithAlpha(color, 0.30 * opacity);
        foreach (Particle particle in _particles)
        {
            var pen = new Pen(Palette.Brush(stroke), particle.Size);
            pen.Freeze();
            dc.DrawLine(pen, new Point(particle.X, particle.Y),
                new Point(particle.X - particle.Length * 0.16, particle.Y + particle.Length));
        }
    }

    private void Lightning(DrawingContext dc, double span, double opacity)
    {
        var wash = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, span),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(
                    (byte)Math.Round(_flash * 0.55 * opacity * 255), 255, 255, 255), 0.0),
                new GradientStop(Color.FromArgb(
                    (byte)Math.Round(_flash * 0.10 * opacity * 255), 255, 255, 255), 1.0),
            },
        };
        wash.Freeze();
        dc.DrawRectangle(wash, null, new Rect(0, 0, span, span));
    }

    private void Fog(DrawingContext dc, double span, Color top, double opacity)
    {
        for (int index = 0; index < 4; index++)
        {
            double slide = Math.Sin(_drift * 0.3 + index * 1.1) * span * 0.05;
            double y = span * (0.30 + index * 0.17);
            var band = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0, y - 6),
                EndPoint = new Point(0, y + 6),
                GradientStops =
                {
                    new GradientStop(Palette.WithAlpha(top, 0.0), 0.0),
                    new GradientStop(Palette.WithAlpha(top, 0.42 * opacity), 0.5),
                    new GradientStop(Palette.WithAlpha(top, 0.0), 1.0),
                },
            };
            band.Freeze();
            dc.DrawRectangle(band, null,
                new Rect(slide - span * 0.1, y - 6, span * 1.2, 12));
        }
    }
}
