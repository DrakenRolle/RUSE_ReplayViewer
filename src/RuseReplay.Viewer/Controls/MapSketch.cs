using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RuseReplay.Core.Report;

namespace RuseReplay.Viewer.Controls;

/// <summary>
/// A simple top-down sketch of start positions and building pads. It only knows the points in the
/// replay, not the map itself, and assumes +Y points north.
/// </summary>
public sealed class MapSketch : Canvas
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IReadOnlyList<MapPoint>), typeof(MapSketch),
        new FrameworkPropertyMetadata(null, (d, _) => ((MapSketch)d).Rebuild()));

    public IReadOnlyList<MapPoint>? Points
    {
        get => (IReadOnlyList<MapPoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    private static readonly string[] TeamBrushes =
    [
        "AccentFillColorDefaultBrush",
        "SystemFillColorCriticalBrush",
        "SystemFillColorSuccessBrush",
        "SystemFillColorCautionBrush",
    ];

    public MapSketch()
    {
        ClipToBounds = true;
        SizeChanged += (_, _) => Rebuild();
    }

    private void Rebuild()
    {
        Children.Clear();
        var points = Points;
        if (points is null || points.Count == 0 || ActualWidth < 20 || ActualHeight < 20) return;

        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
        double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        double spanX = Math.Max(1, maxX - minX), spanY = Math.Max(1, maxY - minY);
        const double pad = 36;
        double scale = Math.Min((ActualWidth - 2 * pad) / spanX, (ActualHeight - 2 * pad) / spanY);
        double offX = (ActualWidth - spanX * scale) / 2, offY = (ActualHeight - spanY * scale) / 2;
        Point ToScreen(MapPoint p) => new(offX + (p.X - minX) * scale, offY + (maxY - p.Y) * scale);

        foreach (var p in points.OrderBy(p => p.Kind == MapPointKind.Start ? 1 : 0))
        {
            var at = ToScreen(p);
            Shape shape;
            if (p.Kind == MapPointKind.Start)
            {
                shape = new Ellipse { Width = 18, Height = 18, StrokeThickness = 3 };
                shape.SetResourceReference(Shape.StrokeProperty, TeamBrush(p.Team));
                shape.SetResourceReference(Shape.FillProperty, "SolidBackgroundFillColorBaseBrush");
                Place(shape, at, 18);
                var label = new TextBlock { Text = p.Label, FontWeight = FontWeights.SemiBold };
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
                SetLeft(label, at.X + 14);
                SetTop(label, at.Y - 9);
                Children.Add(label);
            }
            else
            {
                shape = new Rectangle { Width = 12, Height = 12, StrokeThickness = 2, RadiusX = 2, RadiusY = 2 };
                if (p.Kind == MapPointKind.BuiltPad)
                {
                    shape.SetResourceReference(Shape.FillProperty, TeamBrush(p.Team));
                    shape.SetResourceReference(Shape.StrokeProperty, TeamBrush(p.Team));
                }
                else
                {
                    shape.SetResourceReference(Shape.StrokeProperty, "TextFillColorTertiaryBrush");
                    shape.Fill = Brushes.Transparent;
                }
                shape.ToolTip = p.Label + (p.Kind == MapPointKind.BuiltPad ? " (bebaut)" : "");
                Place(shape, at, 12);
            }
            if (p.Kind == MapPointKind.Start) shape.ToolTip = $"Start: {p.Label}";
            Children.Add(shape);
        }
    }

    private static string TeamBrush(int team) => team < 0 ? "TextFillColorTertiaryBrush" : TeamBrushes[team % TeamBrushes.Length];

    private static void Place(FrameworkElement e, Point center, double size)
    {
        SetLeft(e, center.X - size / 2);
        SetTop(e, center.Y - size / 2);
    }
}
