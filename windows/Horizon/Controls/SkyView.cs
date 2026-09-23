using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Horizon.Design;

namespace Horizon.Controls;

/// <summary>
/// Dome and glass band: a gradient sky rising behind a frosted panel.
///
/// The glass has to blur *the dome behind it*, which neither GTK CSS nor a
/// translucent WPF rectangle can do. The trick, in both ports, is to draw the
/// sky twice: once sharp above the glass line, and once more blurred and
/// clipped to the band below it. A port that skips the second pass looks flat
/// and wrong (shared/SPEC.md, Rendering notes).
/// </summary>
public sealed class SkyView : Grid
{
    /// <summary>One pass of the sky. Layers exist so the blur can be applied to a whole visual.</summary>
    private sealed class Layer(Action<DrawingContext, Size> paint) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            if (ActualWidth > 0 && ActualHeight > 0)
                paint(dc, new Size(ActualWidth, ActualHeight));
        }
    }

    private static readonly string[] Animated =
        ["partly", "cloudy", "rain", "storm", "snow", "fog"];

    private readonly Tokens _tokens;
    private readonly SkyScene _scene = new();
    private readonly Layer _wash, _sharp, _blurred, _glass;
    private readonly BlurEffect _blur = new() { KernelType = KernelType.Gaussian };

    /// <summary>
    /// glass.blurSigma is a Gaussian standard deviation, which is what GSK
    /// takes on Linux. BlurEffect.Radius is the radius of the kernel instead,
    /// about three sigma, so passing the token through unconverted produces a
    /// band roughly a third as soft as the reference and the dome reads as a
    /// ball sitting behind clear glass.
    /// </summary>
    private const double SigmaToRadius = 3.0;

    /// <summary>How much of the band the frosted fill takes to reach full strength.</summary>
    private const double FeatherFraction = 0.35;

    /// <summary>
    /// How much of the fill is already present at the seam. Zero removes the
    /// step entirely, but then the dome simply carries on below the line and
    /// the panel stops reading as a panel - and the temperature ends up sitting
    /// on the warm part of the sky. Just over half keeps the edge legible while
    /// turning the cut into a transition.
    /// </summary>
    private const double SeamFraction = 0.55;

    private PaletteTokens _palette;
    private string _themeName;
    private string _condition = "sunny";
    private string _previous = "sunny";
    private double _fade = 1.0;     // 0 -> showing previous, 1 -> showing current
    private double _rise;           // 0 -> dome hidden below glass, 1 -> at rest
    private double _opacity;
    private double _frost;
    private bool _roundRight = true;

    public SkyView(Tokens tokens, string theme, double opacity, double frost)
    {
        _tokens = tokens;
        _frost = Math.Clamp(frost, 0, 1);
        _themeName = theme;
        _palette = tokens.Theme(theme);
        _opacity = opacity;
        _blur.Radius = tokens.Glass.BlurSigma * SigmaToRadius;

        // Width is fixed, height is not: the sky stretches to whatever the card
        // currently is, so the frosted band reaches the bottom edge even when
        // the week is open.
        Width = tokens.Card.Width;

        _wash = new Layer(PaintWash);
        _sharp = new Layer(PaintScene);
        _blurred = new Layer(PaintScene)
        {
            Effect = _blur,
            // Rendered at half size and scaled back up. The layer is about to
            // be smeared by a seventy-pixel blur, so nobody can tell, and it
            // quarters the number of pixels the blur has to touch - which is
            // the single most expensive thing the card does per frame.
            CacheMode = new BitmapCache { RenderAtScale = 0.5 },
        };
        _glass = new Layer(PaintGlass);

        Children.Add(_wash);
        Children.Add(_sharp);
        Children.Add(_blurred);
        Children.Add(_glass);

        SizeChanged += (_, _) => Reclip();
    }

    public string Condition => _condition;

    /// <summary>Whether the sky itself has moving parts, as opposed to a still disc.</summary>
    public bool SceneAnimates => Animated.Contains(_condition);

    /// <summary>A cross-fade or the launch sunrise, both of which want real frames.</summary>
    public bool InTransition => _fade < 1.0 || _rise < 1.0;

    public double BlurSigma
    {
        get => _blur.Radius / SigmaToRadius;
        set => _blur.Radius = Math.Max(0, value) * SigmaToRadius;
    }

    // -- state -------------------------------------------------------------

    public void SetCondition(string key, bool animate = true)
    {
        if (key == _condition) return;
        _previous = _condition;
        _condition = key;
        _fade = animate ? 0.0 : 1.0;
        Invalidate();
    }

    /// <summary>Play the sunrise once, on launch.</summary>
    public void Rise() => _rise = 0.0;

    public void SetTheme(string theme)
    {
        _themeName = theme;
        _palette = _tokens.Theme(theme);
        Invalidate();
    }

    public void SetOpacityLevel(double opacity)
    {
        _opacity = opacity;
        Invalidate();
    }

    /// <summary>
    /// Whether the right-hand corners are the edge of the card. They are not
    /// once the dashboard opens beside the sky, and a rounded corner there
    /// leaves a notch against the panel next to it.
    /// </summary>
    public void SetRoundRight(bool rounded)
    {
        _roundRight = rounded;
        Reclip();
    }

    /// <summary>How milky the frosted panel is: 0 is clear glass, 1 the token value.</summary>
    public void SetFrost(double frost)
    {
        _frost = Math.Clamp(frost, 0, 1);
        Invalidate();
    }

    /// <summary>The dome colours after the theme has had its say - the tint the rain picks up.</summary>
    public (Color Top, Color Bottom) SceneColors()
    {
        Color top = Blend(condition => condition.DomeTop);
        Color bottom = Blend(condition => condition.DomeBottom);
        if (_themeName == "dark")
        {
            // Full-brightness sky glares against a dark card; sink it back
            // toward the card colour so it reads as night.
            Color card = _palette.CardBackground;
            top = Palette.Mix(top, card, 0.30);
            bottom = Palette.Mix(bottom, card, 0.34);
        }
        return (top, bottom);
    }

    /// <summary>
    /// Advance one frame. Returns true while anything is still moving, so the
    /// card can stop pumping frames at a still sky.
    /// </summary>
    public bool Tick(double dt)
    {
        bool busy = false;

        if (Animated.Contains(_condition) && IsVisible)
        {
            // Particles are simulated in the box of the disc, since that is
            // what they are clipped to.
            (_, _, double radius) = SkyScene.DiscGeometry(
                ActualWidth > 0 ? ActualWidth : Width,
                _tokens.Layout.GlassLine, Palette.EaseOutCubic(_rise));
            _scene.Update(dt, _condition, radius * 2, radius * 2);
            busy = true;
        }

        bool fading = false;
        if (_fade < 1.0)
        {
            _fade = Math.Min(1.0, _fade + dt * 1000 / _tokens.Animation.TransitionMs);
            busy = true;
            fading = true;
        }

        if (_rise < 1.0)
        {
            _rise = Math.Min(1.0, _rise + dt * 1000 / _tokens.Animation.RiseMs);
            busy = true;
            fading = true;       // the dome moves, so the wash behind it matters
        }

        if (fading) Invalidate();
        else if (busy) InvalidateScene();
        return busy;
    }

    /// <summary>Everything, for a change of palette, opacity or condition.</summary>
    private void Invalidate()
    {
        _wash.InvalidateVisual();
        _sharp.InvalidateVisual();
        _blurred.InvalidateVisual();
        _glass.InvalidateVisual();
    }

    /// <summary>
    /// Just the sky. The wash only moves while a condition is cross-fading and
    /// the glass only when the palette changes, so repainting all four layers
    /// for a drifting cloud is three quarters wasted.
    /// </summary>
    private void InvalidateScene()
    {
        _sharp.InvalidateVisual();
        _blurred.InvalidateVisual();
    }

    private Color Blend(Func<ConditionTokens, Color> field)
    {
        Color current = field(_tokens.Condition(_condition));
        Color previous = field(_tokens.Condition(_previous));
        return Palette.Mix(previous, current, Palette.EaseOutCubic(_fade));
    }

    // -- clipping ----------------------------------------------------------

    private void Reclip()
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;
        double glassY = _tokens.Layout.GlassLine;
        double radius = _tokens.Card.Radius;

        // The sky would paint square corners over the rounded card. It now
        // covers the whole card, so all four corners are its own.
        double right = _roundRight ? radius : 0;
        Clip = CardShapes.RoundedRect(new Rect(0, 0, width, height), radius, right, right, radius);
        _sharp.Clip = new RectangleGeometry(new Rect(0, 0, width, glassY));
        _blurred.Clip = new RectangleGeometry(new Rect(0, glassY, width, Math.Max(0, height - glassY)));
        _glass.Clip = _blurred.Clip;
    }

    // -- painting ----------------------------------------------------------

    /// <summary>
    /// The sky wash: the top colour of the theme down to the tint of the
    /// condition. In dark mode the tint is mixed most of the way back to the
    /// card colour, so the sky reads as night rather than a bleached day.
    /// </summary>
    private void PaintWash(DrawingContext dc, Size size)
    {
        Color tint = Blend(condition => condition.SkyTint);
        Color top = _palette.SkyTop;
        if (_themeName == "dark")
            tint = Palette.Mix(tint, _palette.CardBackground, 0.82);

        var vertical = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Palette.WithAlpha(top, _opacity), 0.0),
                new GradientStop(Palette.WithAlpha(tint, _opacity), 1.0),
            },
        };
        vertical.Freeze();
        dc.DrawRectangle(vertical, null, new Rect(size));
    }

    private void PaintScene(DrawingContext dc, Size size)
    {
        (Color top, Color bottom) = SceneColors();
        _scene.Condition = _condition;
        _scene.Draw(dc, size.Width, _tokens.Layout.GlassLine, top, bottom,
            Palette.EaseOutCubic(_rise), _opacity, _themeName == "dark");
    }

    /// <summary>
    /// The frosted fill, faded in over the top of the band.
    ///
    /// A flat rectangle of 55% white is what the tokens say, and it is what
    /// both ports drew - but it lands on the seam as a step. Sampling the card
    /// across the glass line showed the dome going from (146, 97, 76) to
    /// (226, 206, 196) in two pixels: a cut, not a piece of glass. Ramping the
    /// fill in over the first third of the band lets the dome come through at
    /// the seam, where it is already blurred, and the colour arrives at the
    /// same value from both sides.
    /// </summary>
    private void PaintGlass(DrawingContext dc, Size size)
    {
        double glassY = _tokens.Layout.GlassLine;
        double band = size.Height - glassY;
        if (band <= 0) return;

        Color full = Palette.ScaleAlpha(_palette.GlassFill, _opacity * _frost);
        var frost = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, glassY),
            EndPoint = new Point(0, glassY + band),
            GradientStops =
            {
                new GradientStop(Palette.ScaleAlpha(full, SeamFraction), 0.0),
                new GradientStop(full, FeatherFraction),
                new GradientStop(full, 1.0),
            },
        };
        frost.Freeze();
        dc.DrawRectangle(frost, null, new Rect(0, glassY, size.Width, band));

        // A 1px line at the seam, or the band reads as a flat panel dropped on
        // top of the sky rather than as its front edge. It fades out with the
        // glass, so turning the frost off leaves no stray scratch behind.
        dc.DrawRectangle(
            Palette.Brush(Palette.ScaleAlpha(_palette.GlassHighlight, _opacity * _frost)),
            null, new Rect(0, glassY, size.Width, 1));
    }
}
