using System.Numerics;

namespace AutoHuntTrain.Core.Travel;

internal static class GroundDistance
{
    private static Vector2 Horizontal(Vector3 point) => new(point.X, point.Z);

    public static float Between(Vector3 from, Vector3 to) => Vector2.Distance(Horizontal(from), Horizontal(to));

    // Map markers have no usable elevation. A missing player during a load is never an arrival.
    internal static float ToMapMarker(Vector3? player, Vector3 marker)
        => player is { } position ? Between(position, marker) : float.PositiveInfinity;

    public static float SquaredBetween(Vector3 from, Vector3 to) => Vector2.DistanceSquared(Horizontal(from), Horizontal(to));
}
