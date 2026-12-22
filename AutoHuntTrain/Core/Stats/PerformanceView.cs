using System;
using System.Linq;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using SentinelCore.UI;

namespace AutoHuntTrain.Core.Stats;

// This view is owned by its history page. Rebuild aggregates only when the history changes.
// Per-journey comparisons are computed once, on the first visit to that page.
internal sealed class PerformanceView
{
    private const int PageSize = 8;
    private static readonly string[] Views = ["Expansion", "World", "Data center", "Territory", "Route"];
    private string feedback = "";
    private int revision = -1;
    private int page;
    private int group;
    private HuntLeg[] legs = [];
    private string[] summary = [];
    private string[][] groups = [];
    private Detail?[] details = [];
    private string pageCount = "";
    private sealed record Detail(string Label, string Metrics, string? Alternative);

    private static string Name(string? name) => string.IsNullOrWhiteSpace(name) ? "Unknown" : name;

    private static string Average(IEnumerable<double?> source, string unit = "s")
    {
        var values = source.OfType<double>().ToArray();
        return values.Length == 0 ? "Unknown" : $"{values.Average():0.0}{unit}";
    }

    private static string GroupSummary(IGrouping<string, HuntLeg> rows)
    {
        var credits = rows.Where(x => x.Credited && x.TravelMs.HasValue).ToArray();
        return $"{rows.Key} · {HuntLeg.Rate(rows)} · successful travel {Average(credits.Select(x => x.TravelMs / 1000d))} · sampled load {Average(credits.Select(x => (double?)x.LoadMs / 1000))}";
    }

    private void Refresh(RunHistory history)
    {
        var runs = history.Records;
        legs = runs.SelectMany(r => r.Legs ?? []).Where(l => l != null).OrderByDescending(l => l.StartUtc).Take(500).ToArray();
        var dates = legs.Where(l => l.Credited && l.EndUtc != null).Select(x => x.EndUtc!.Value).Order().ToArray();
        var gaps = dates.Skip(1).Zip(dates, (b, a) => (double?)(b - a).TotalSeconds).Where(x => x is > 0 and <= 1800);
        var g = legs.Where(x => x.GilDown.HasValue).ToArray();
        summary =
        [
            $"Saved rides · {runs.Sum(r => r.ObservedReports)} conductor reports · {runs.Sum(r => r.ValidReports)} valid · {runs.Sum(r => r.MarksCredited)} total credits. Breakdown covers the latest 500 flag journeys. Tags use enemy list observations.",
            $"Observed wallet gains · Allied {runs.Sum(r => r.AlliedSeals)} · Centurio {runs.Sum(r => r.CenturioSeals)} · nuts {runs.Sum(r => r.Nuts)}",
            $"Routes {legs.Length} · arrivals {legs.Count(x => x.TravelMs != null)} · observed tags {legs.Count(x => x.Tagged)} · credits {legs.Count(x => x.Credited)} · misses {legs.Count(x => x.Missed)} · unresolved {legs.Count(x => !x.Resolved)}",
            $"Credit rate among resolved attempts {HuntLeg.Rate(legs)} · deaths {legs.Sum(x => x.Deaths)} · revivals {legs.Sum(x => x.Revivals)}",
            $"Travel {Average(legs.Select(x => x.TravelMs / 1000d))} · HP on first sight {Average(legs.Select(x => x.ArrivalHp), "%")} · between credits {Average(gaps)} (gaps up to 30 min)",
            g.Length == 0 ? "Teleport spend unknown" : "Observed gil decrease across loads after teleport requests · " + g.Sum(x => x.GilDown.GetValueOrDefault()).ToString("N0") + " gil. Other wallet changes may overlap.",
            "Miss evidence · " + string.Join(" · ", legs.Where(l => l.Missed).GroupBy(x => x.Reason).OrderByDescending(x => x.Count()).Take(6).Select(x => $"{x.Key} ×{x.Count()}").DefaultIfEmpty("No resolved misses"))
        ];
        groups = Enumerable.Range(0, Views.Length).Select(column =>
            legs.GroupBy(x => column switch
            {
                0 => Name(x.Expansion), 1 => Name(x.World), 2 => Name(x.DataCenter),
                3 => "Zone " + x.Territory, _ => x.Method
            }).OrderByDescending(r => r.Count()).Select(GroupSummary).ToArray()).ToArray();
        details = new Detail?[legs.Length];
        SetPage(0);
        feedback = "";
        revision = history.Revision;
    }

    private void SetPage(int requested)
    {
        var pages = Math.Max(1, (legs.Length + PageSize - 1) / PageSize);
        page = Math.Clamp(requested, 0, pages - 1);
        pageCount = $"{page + 1} / {pages}";
    }

    private Detail Describe(int index)
    {
        var leg = legs[index];
        var label = leg.Credited ? "Credit" : leg.Missed ? leg.Reason : "Unresolved";
        var travel = leg.TravelMs is { } ms ? $"{ms / 1000d:0.0}s" : "No arrival";
        string prior;
        string? alternative = null;
        if (leg.CompareRoutes(legs) is { } comparison)
        {
            var usual = comparison.Usual;
            prior = $"same route median {usual.MedianMs / 1000d:0.0}s ({usual.Count} credits, load {usual.LoadMedianMs / 1000d:0.0}s)";
            if (comparison.Faster is { } best)
                alternative = $"{best.Method} was {(usual.MedianMs - best.MedianMs) / 1000d:0.0}s quicker on similar journeys · median {best.MedianMs / 1000d:0.0}s ({best.Count} credits, load {best.LoadMedianMs / 1000d:0.0}s).";
        }
        else
        {
            var estimate = HuntLeg.Estimate(legs.Where(other => other.StartUtc < leg.StartUtc), leg.Territory);
            prior = estimate is { } e ? $"zone median {e}s" : "No prior estimate";
        }
        return new Detail(
            $"{leg.StartUtc.ToLocalTime():MM-dd HH:mm} · Zone {leg.Territory} · {label}##leg{index}",
            $"{leg.Method} · {travel} · {prior} · loading {leg.LoadMs / 1000d:0.0}s · transfer {leg.VisitMs / 1000d:0.0}s", alternative);
    }

    internal void Draw(IDalamudPluginInterface pi, string owner, RunHistory history)
    {
        if (revision != history.Revision) Refresh(history);
        ImGui.PushID("huntAnalytics");
        try
        {
            ImGui.TextWrapped(summary[0]);
            ImGui.TextWrapped(summary[1]);
            if (ImGui.Button("Report Issue"))
                feedback = PlanningPort.Report(pi, owner) ? "Review the report in Rewind." : "Rewind is unavailable.";
            if (feedback != "") ImGui.TextWrapped(feedback);
            if (legs.Length == 0)
            {
                ImGui.TextWrapped("Trip details begin with the first monitored hunt after this update.");
                return;
            }
            for (int row = 2; row < summary.Length; row++) ImGui.TextWrapped(summary[row]);
            ImGui.SetNextItemWidth(Math.Min(260, ImGui.GetContentRegionAvail().X));
            ImGui.Combo("##split", ref group, Views, Views.Length);
            foreach (var line in groups[group]) ImGui.TextWrapped(line);
            ImGui.TextWrapped("Open a journey in Rewind. Route comparisons require three earlier credits per method between similar locations. Circumstances can differ. Travel rules stay unchanged.");
            if (ImGui.Button("Newer")) SetPage(page - 1);
            ImGui.SameLine();
            if (ImGui.Button("Older")) SetPage(page + 1);
            ImGui.SameLine();
            ImGui.TextUnformatted(pageCount);
            for (int i = page * PageSize; i < Math.Min((page + 1) * PageSize, legs.Length); i++)
            {
                var detail = details[i] ??= Describe(i);
                if (ImGui.Selectable(detail.Label))
                {
                    try
                    {
                        var focus = pi.GetIpcSubscriber<long, bool>("SentinelRewind.Focus.v1");
                        var time = legs[i].EndUtc ?? legs[i].StartUtc;
                        feedback = focus.HasFunction && focus.InvokeFunc(new DateTimeOffset(time).ToUnixTimeMilliseconds()) ?
                            "Opened the closest event." : "No matching recording available.";
                    }
                    catch { feedback = "Rewind unavailable."; }
                }
                ImGui.TextWrapped(detail.Metrics);
                if (detail.Alternative is { } tip) ImGui.TextWrapped(tip);
            }
        }
        finally { ImGui.PopID(); }
    }
}
