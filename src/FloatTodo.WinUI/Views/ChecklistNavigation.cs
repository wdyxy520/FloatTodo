using System.Globalization;

namespace FloatTodo.WinUI.Views;

// Kept independent of XAML so wrapped-line navigation can be tested without a UI thread.
internal readonly record struct CaretStop(int Index, double X, double Y);

internal static class ChecklistNavigation
{
    private const double LineTolerance = 0.5;

    public static IEnumerable<int> GetCaretIndices(string text)
    {
        foreach (var index in StringInfo.ParseCombiningCharacters(text)) yield return index;
        yield return text.Length;
    }

    public static int ClampCaretIndex(string text, int index) =>
        GetCaretIndices(text).Last(stop => stop <= Math.Clamp(index, 0, text.Length));

    public static int? FindAdjacentLine(IReadOnlyList<CaretStop> stops, double currentY, double preferredX, int direction)
    {
        double? targetY = null;
        foreach (var stop in stops)
        {
            if ((stop.Y - currentY) * direction <= LineTolerance) continue;
            if (targetY is null || (stop.Y - targetY.Value) * direction < 0) targetY = stop.Y;
        }
        return targetY is null ? null : FindOnLine(stops, targetY.Value, preferredX);
    }

    public static int FindEdgeLine(IReadOnlyList<CaretStop> stops, double preferredX, int direction)
    {
        var y = direction > 0 ? stops.Min(s => s.Y) : stops.Max(s => s.Y);
        return FindOnLine(stops, y, preferredX);
    }

    private static int FindOnLine(IReadOnlyList<CaretStop> stops, double y, double preferredX)
    {
        var closest = stops[0];
        var distance = double.PositiveInfinity;
        foreach (var stop in stops)
        {
            if (Math.Abs(stop.Y - y) > LineTolerance) continue;
            var nextDistance = Math.Abs(stop.X - preferredX);
            if (nextDistance < distance)
            {
                closest = stop;
                distance = nextDistance;
            }
        }
        return closest.Index;
    }
}
