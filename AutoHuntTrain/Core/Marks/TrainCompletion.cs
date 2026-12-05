namespace AutoHuntTrain.Core.Marks;

internal static class TrainCompletion
{
    // Only an explicit list of known expansion names declares a combined train.
    // Free-form body chatter must not increase the completion target.
    public static bool DeclaresMultiple(string declaration)
    {
        var scopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in declaration.Split([',', '/', '+', '&', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var scope = part.ToLowerInvariant() switch
            {
                "arr" or "a realm reborn" => "arr",
                "hw" or "heavensward" => "hw",
                "sb" or "stb" or "stormblood" => "sb",
                "shb" or "shadowbringers" => "shb",
                "ew" or "endwalker" => "ew",
                "dt" or "dawntrail" => "dt",
                "centurio" => "centurio",
                _ => "",
            };
            if (scope.Length > 0) scopes.Add(scope);
        }
        return scopes.Count > 1;
    }

    public static int Target(int explicitCount, bool combined, ExpansionKind? expansion, int extraInstances)
        => explicitCount is >= 1 and <= 200 ? explicitCount
            : combined ? ExpectedMarks.Unknown : ExpectedMarks.For(expansion, extraInstances);
}
