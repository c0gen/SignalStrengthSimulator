using System.Windows;
using System.Windows.Controls;

namespace SignalStrength;

public partial class MainWindow
{
    // Allow room for the selected reading, the change at the pin, and the saved/current pair.
    private const double InlineReadingsWidth = 720;
    private bool? compactReadings;
    private bool compactDetailsExpanded;

    private void InitializePresentation()
    {
        MapWorkspace.SizeChanged += (_, change) =>
        {
            if (change.WidthChanged) ArrangeReadings(change.NewSize.Width);
        };
        ArrangeReadings(Width - StationColumn.Width.Value);
    }

    private void ArrangeReadings(double width)
    {
        bool compact = width < InlineReadingsWidth;
        if (compactReadings == compact) return;
        if (compactReadings == true) compactDetailsExpanded = ComparisonDetails.IsExpanded;
        compactReadings = compact;
        ComparisonDetails.Template = (ControlTemplate)FindResource(compact ? "CompactReadings" : "InlineReadings");
        ComparisonDetails.IsExpanded = !compact || compactDetailsExpanded;
    }
}
