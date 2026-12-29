namespace DrawingMarkStudio.Coordination;

internal static class ClashPlanning
{
    // Half extent of the projection of a world-axis-aligned box onto a unit view axis.
    internal static double Project(double halfX, double halfY, double halfZ,
        double axisX, double axisY, double axisZ) =>
        Math.Abs(halfX * axisX) + Math.Abs(halfY * axisY) + Math.Abs(halfZ * axisZ);

    // The same ID in two documents or two placements of a link cannot identify a location.
    internal static T? Unique<T, TSource>(T? host, IEnumerable<TSource> sources,
        Func<TSource, T?> lookup) where T : class
    {
        var match = host;
        foreach (var source in sources)
        {
            var candidate = lookup(source);
            if (candidate == null) continue;
            if (match != null) return null;
            match = candidate;
        }
        return match;
    }

    internal static (string Name, int Next) NextName(string prefix, int index, long id, ISet<string> names)
    {
        string name;
        do { name = $"{prefix}{index++:D3}_ID{id}"; } while (names.Contains(name));
        return (name, index);
    }
}
