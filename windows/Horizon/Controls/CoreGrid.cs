using System.Windows;
using System.Windows.Media;
using Horizon.Design;
using Horizon.Services;

namespace Horizon.Controls;

/// <summary>
/// One cell per core, laid out as a grid that fills from the bottom.
///
/// A stack of thin full-width bars is a chart of thirteen unrelated series,
/// and it reads as a barcode. A grid reads as one object with thirteen parts,
/// which is what a processor is: the shape of the block tells you whether the
/// machine is idling, busy on one thread, or pinned, before any number does.
///
/// Each cell is lit by its own load, on the same colour scale as the gauges: a
/// pale green square is a core doing nothing, a solid orange one is a core
/// working. A single hot thread is then one bright square in a quiet field,
/// which is exactly the thing you want to see without reading a number.
/// </summary>
public sealed class CoreGrid : FrameworkElement
{
    private const double Gap = 4.0;
    private const double TargetCell = 15.0;

    private IReadOnlyList<CoreLoad> _cores = [];
    private Color _track = Color.FromArgb(40, 128, 128, 128);
    private double _scale = 1.0;

    public CoreGrid(double scale)
    {
        _scale = scale;
        HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    public void SetCores(IReadOnlyList<CoreLoad> cores)
    {
        bool countChanged = cores.Count != _cores.Count;
        _cores = cores;
        if (countChanged) InvalidateMeasure();
        InvalidateVisual();
    }

    public void SetTrack(Color track)
    {
        _track = track;
        InvalidateVisual();
    }

    private (int Columns, int Rows, double CellWidth, double CellHeight) Layout(double width)
    {
        if (_cores.Count == 0 || width <= 0) return (0, 0, 0, 0);

        // Work out how many rows are needed at the smallest sensible cell, then
        // spread the cores evenly across them. Taking as many columns as fit
        // leaves thirteen cores as a row of twelve and one stranded square.
        int most = Math.Max(1, (int)Math.Floor((width + Gap) / (TargetCell * _scale + Gap)));
        int rows = (int)Math.Ceiling(_cores.Count / (double)Math.Min(most, _cores.Count));
        int columns = (int)Math.Ceiling(_cores.Count / (double)rows);

        // Square: a matrix of dots reads as one object, where a row of wide
        // rectangles reads as a bar chart lying on its side.
        double cellWidth = (width - Gap * (columns - 1)) / columns;
        return (columns, rows, cellWidth, cellWidth);
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? 220 : available.Width;
        (int _, int rows, double _, double cellHeight) = Layout(width);
        return new Size(width, rows == 0 ? 0 : rows * cellHeight + (rows - 1) * Gap);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_cores.Count == 0 || ActualWidth <= 0) return;

        (int columns, int rows, double cellWidth, double cellHeight) = Layout(ActualWidth);
        if (columns == 0) return;

        double radius = Math.Min(4.5 * _scale, cellHeight / 2);
        SolidColorBrush track = Palette.Brush(_track);

        for (int index = 0; index < _cores.Count; index++)
        {
            int column = index % columns;
            int row = index / columns;
            double x = column * (cellWidth + Gap);
            double y = row * (cellHeight + Gap);

            var cell = new Rect(x, y, cellWidth, cellHeight);
            Geometry shape = CardShapes.RoundedRect(cell, radius);
            dc.DrawGeometry(track, null, shape);

            double percent = Math.Clamp(_cores[index].Percent, 0, 100);

            // Lit by load rather than filled by it. At fifteen pixels a rising
            // level is three or four pixels of difference nobody can read;
            // colour and weight carry across the whole block at a glance.
            double strength = 0.16 + 0.84 * (percent / 100.0);
            dc.DrawGeometry(
                Palette.Brush(Palette.WithAlpha(Gauge.LoadColour(percent), strength)),
                null, shape);
        }

        // Unused cells in the last row are left empty rather than stretched:
        // the grid is a picture of the processor, and it should keep its shape
        // whatever the core count happens to be.
        _ = rows;
    }
}
