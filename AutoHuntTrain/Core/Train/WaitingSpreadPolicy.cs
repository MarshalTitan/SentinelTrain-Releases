using System.Numerics;

namespace AutoHuntTrain.Core.Train;

internal static class WaitingSpreadPolicy
{
    public static bool Finite(Vector3 point) => float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z);
    public static float Flat(Vector3 left, Vector3 right) => Vector2.Distance(new(left.X, left.Z), new(right.X, right.Z));

    public static Vector3[] Candidates(Vector3 flag, IReadOnlyList<Vector3> players, ulong seed, int radius)
    {
        if (!Finite(flag)) return [];
        var nearby = players.Where(p => Finite(p) && Flat(p, flag) <= 20 && MathF.Abs(p.Y - flag.Y) <= 1.5f).ToArray();
        var centre = flag;
        if (nearby.Length > 0)
        {
            // Use one local cluster. Averaging distant groups can choose an empty gap across a wall or cliff.
            var anchor = nearby.MinBy(p => Flat(p, flag));
            var cluster = nearby.Where(p => Flat(p, anchor) <= 8).ToArray();
            centre = cluster.Aggregate(Vector3.Zero, (sum, point) => sum + point) / cluster.Length;
        }
        var limit = Math.Clamp(radius, 3, 12);
        var points = new List<Vector3>();
        var phase = (seed % 360) * MathF.PI / 180;
        for (var i = 0; i < 12; i++)
        {
            var angle = phase + i * MathF.Tau / 12;
            var point = centre + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * limit;
            point.Y = flag.Y;
            if (Flat(point, flag) < 2 || Flat(point, flag) > limit + 0.1f) continue;
            if (nearby.Any(p => Flat(point, p) < 2)) continue;
            points.Add(point);
        }
        return points.OrderByDescending(p => nearby.Length == 0 ? Flat(p, flag) : nearby.Min(other => Flat(p, other))).ToArray();
    }

    public static bool SameFloorCandidate(Vector3 flag, Vector3 from, Vector3 candidate, int radius)
        => Finite(flag) && Finite(from) && Finite(candidate) && MathF.Abs(from.Y - flag.Y) <= 1.5f
            && MathF.Abs(candidate.Y - flag.Y) <= 1.5f && Flat(candidate, flag) is >= 2
            && Flat(candidate, flag) <= Math.Clamp(radius, 3, 12) + 0.5f && Vector3.Distance(from, candidate) <= 30;

    // vnavmesh appends the raw requested destination even to a partial route. The previous waypoint must reach it too.
    public static bool CompletePath(IReadOnlyList<Vector3>? route, Vector3 from, Vector3 goal)
    {
        if (route is null || route.Count is < 2 or > 128 || !Finite(from) || !Finite(goal)
            || Vector3.Distance(route[^2], goal) > 0.75f || Vector3.Distance(route[^1], goal) > 0.75f) return false;
        var length = 0f;
        var previous = from;
        foreach (var point in route)
        {
            if (!Finite(point) || MathF.Abs(point.Y - from.Y) > 1.5f) return false;
            length += Vector3.Distance(previous, point); previous = point;
        }
        return float.IsFinite(length) && length <= 60;
    }

    public static bool OwnsRemainingPath(IReadOnlyList<Vector3> authorized, IReadOnlyList<Vector3>? remaining)
    {
        if (remaining is null || remaining.Count == 0 || remaining.Count > authorized.Count) return false;
        var start = authorized.Count - remaining.Count;
        for (var i = 0; i < remaining.Count; i++)
            if (!Finite(remaining[i]) || Vector3.DistanceSquared(authorized[start + i], remaining[i]) > 0.0001f) return false;
        return true;
    }

    public static float SegmentDistance(Vector3 point, Vector3 from, Vector3 to)
    {
        var segment = to - from; var length = segment.LengthSquared();
        if (length < 0.0001f) return Vector3.Distance(point, from);
        var t = Math.Clamp(Vector3.Dot(point - from, segment) / length, 0, 1);
        return Vector3.Distance(point, from + segment * t);
    }
}
