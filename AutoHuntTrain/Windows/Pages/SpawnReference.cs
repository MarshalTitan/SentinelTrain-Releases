using AutoHuntTrain.Core.Marks.Data;
using AutoHuntTrain.Core.Travel;
using Dalamud.Bindings.ImGui;
using ECommons.DalamudServices;
using Lumina.Excel.Sheets;

namespace AutoHuntTrain.Windows.Pages;

// Read-only map coordinates. No route/flag commands or per-frame table rebuilds.
internal sealed class SpawnReference
{
    private int selected = -1;
    private string[]? labels;
    private string[] rows = [];

    internal void Draw()
    {
        if (!ImGui.CollapsingHeader("A and S rank spawn locations")) return;
        var zones = HuntSpawnTable.TerritoryIds;
        if (labels == null)
        {
            labels = new string[zones.Length];
            for (var i = 0; i < zones.Length; i++) labels[i] = TerritoryNames.Of(zones[i]);
            Select(Math.Max(0, zones.IndexOf((ushort)Svc.ClientState.TerritoryType)));
        }

        if (ImGui.BeginCombo("Zone##trainSpawns", labels[selected]))
        {
            for (var i = 0; i < labels.Length; i++)
            {
                if (ImGui.Selectable(labels[i], i == selected)) Select(i);
                if (i == selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        ImGui.TextWrapped("Map X and Y from Hunt Helper. A shared point can host either rank. These locations show where marks can spawn. Link checks use an 8-yalm radius.");
        foreach (var row in rows) ImGui.TextUnformatted(row);
    }

    private void Select(int index)
    {
        selected = index;
        var territory = HuntSpawnTable.TerritoryIds[index];
        if (Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory)?.Map.ValueNullable is not { } map || map.SizeFactor == 0)
        {
            rows = ["Map information unavailable."];
            return;
        }

        var start = HuntSpawnTable.PointStarts[index];
        var end = start + HuntSpawnTable.PointCounts[index];
        var coordinates = HuntSpawnTable.Coordinates;
        var lines = new List<string>();
        for (var i = start; i < end; i++)
        {
            var rank = (HuntSpawnTable.RankBits[i] & 12) switch { 4 => "A", 8 => "S", 12 => "A / S", _ => "" };
            if (rank.Length == 0) continue;
            var x = MapAxis(coordinates[2 * i], map.OffsetX, map.SizeFactor);
            var y = MapAxis(coordinates[2 * i + 1], map.OffsetY, map.SizeFactor);
            lines.Add($"X {x:F1}    Y {y:F1}    ·    {rank}");
        }
        rows = lines.Distinct().ToArray();
    }

    // Inverse of Build-HuntSpawns.ps1, including the map-specific offsets.
    private static double MapAxis(float world, double offset, double scale) => 1 + (world + offset + 102400 / scale) / 50;
}
