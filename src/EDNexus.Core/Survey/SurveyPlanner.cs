using EDNexus.Core.Navigation;

namespace EDNexus.Core.Survey;

/// <summary>
/// The pure geometry behind survey suggestions: straight-line distances, the nearest unfinished system,
/// and a greedy nearest-neighbour visiting order. No state, so it is easy to test; every method is linear
/// in the number of candidates (the tour is linear per stop).
/// </summary>
public static class SurveyPlanner
{
    /// <summary>Straight-line distance between two positions, in light years.</summary>
    public static double Distance(SystemCoords a, SystemCoords b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    /// <summary>
    /// The candidate nearest to <paramref name="from"/>, with its distance; default when there are none.
    /// Ties keep the earlier candidate, so the answer is stable for a given list.
    /// </summary>
    public static (T? Item, double DistanceLy) Nearest<T>(IEnumerable<T> candidates, Func<T, SystemCoords> position, SystemCoords from)
    {
        T? best = default;
        var bestSq = double.PositiveInfinity;
        foreach (var c in candidates)
        {
            var p = position(c);
            double dx = p.X - from.X, dy = p.Y - from.Y, dz = p.Z - from.Z;
            var sq = dx * dx + dy * dy + dz * dz;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = c;
            }
        }
        return double.IsPositiveInfinity(bestSq) ? (default, 0) : (best, Math.Sqrt(bestSq));
    }

    /// <summary>Up to <paramref name="max"/> candidates, nearest to <paramref name="from"/> first.</summary>
    public static IReadOnlyList<(T Item, double DistanceLy)> NearestFirst<T>(
        IEnumerable<T> candidates, Func<T, SystemCoords> position, SystemCoords from, int max)
    {
        if (max <= 0) return Array.Empty<(T, double)>();
        // OrderBy + Take is a partial sort in .NET, so a short list from a long survey stays cheap.
        return candidates
            .Select(c => (Item: c, DistanceLy: Distance(position(c), from)))
            .OrderBy(x => x.DistanceLy)
            .Take(max)
            .ToList();
    }

    /// <summary>
    /// A visiting order for up to <paramref name="max"/> candidates: start at <paramref name="from"/>, go to
    /// the nearest, then the nearest to that, and so on. Each entry carries the length of the leg to it.
    /// Not an optimal tour, but a sensible one, and cheap: O(max x candidates).
    /// </summary>
    public static IReadOnlyList<(T Item, double LegLy)> GreedyTour<T>(
        IEnumerable<T> candidates, Func<T, SystemCoords> position, SystemCoords from, int max)
    {
        var left = candidates.ToList();
        var tour = new List<(T, double)>(Math.Min(Math.Max(max, 0), left.Count));
        var here = from;
        while (tour.Count < max && left.Count > 0)
        {
            var bestIndex = 0;
            var bestSq = double.PositiveInfinity;
            for (var i = 0; i < left.Count; i++)
            {
                var p = position(left[i]);
                double dx = p.X - here.X, dy = p.Y - here.Y, dz = p.Z - here.Z;
                var sq = dx * dx + dy * dy + dz * dz;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    bestIndex = i;
                }
            }
            var next = left[bestIndex];
            tour.Add((next, Math.Sqrt(bestSq)));
            here = position(next);
            // Swap-remove: order of the remaining candidates does not matter.
            left[bestIndex] = left[^1];
            left.RemoveAt(left.Count - 1);
        }
        return tour;
    }
}
