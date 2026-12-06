using RuseReplay.Core.Format;
using RuseReplay.Core.Localization;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Core.Report;

/// <summary>Where a section is shown.</summary>
public enum ReportTab
{
    Overview,
    Players,
    Rules,
    Map,
    Orders,
    File,
}

public static class ReportTabs
{
    public static string Title(ReportTab tab) => tab switch
    {
        ReportTab.Overview => T("Übersicht", "Overview"),
        ReportTab.Players => T("Spieler", "Players"),
        ReportTab.Rules => T("Spielregeln", "Game rules"),
        ReportTab.Map => T("Karte", "Map"),
        ReportTab.Orders => T("Befehle", "Orders"),
        ReportTab.File => T("Datei", "File"),
        _ => tab.ToString(),
    };
}

/// <summary>
/// One labelled value. <see cref="Key"/> names where it comes from (a field name of the game, or a
/// file offset), <see cref="Raw"/> is the value as data (number, text, bool) for exports.
/// </summary>
public sealed record ReportField(
    string Label,
    string Display,
    object? Raw = null,
    string? Key = null,
    Certainty Certainty = Certainty.Confirmed,
    string? Description = null);

public sealed record ReportColumn(string Header, string Key, string? Format = null);

/// <summary>A table; cells are plain data (long, double, string, bool or null).</summary>
public sealed class ReportTable
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public required IReadOnlyList<ReportColumn> Columns { get; init; }
    public List<object?[]> Rows { get; } = [];
}

public sealed class ReportSection
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required ReportTab Tab { get; init; }
    public string? Description { get; init; }
    public List<ReportField> Fields { get; } = [];
    public List<ReportTable> Tables { get; } = [];

    public ReportSection Add(string label, string display, object? raw = null, string? key = null,
        Certainty certainty = Certainty.Confirmed, string? description = null)
    {
        Fields.Add(new ReportField(label, display, raw, key, certainty, description));
        return this;
    }
}

public enum MapPointKind
{
    Pad,
    BuiltPad,
    Start,
}

/// <summary>A point for the map sketch, in world units.</summary>
public sealed record MapPoint(double X, double Y, MapPointKind Kind, string Label, int Team);

/// <summary>Everything the viewer shows and the exporters write, built from a <see cref="ReplayFile"/>.</summary>
public sealed class ReplayReport
{
    public required ReplayFile File { get; init; }
    public required string FileName { get; init; }
    public string? FilePath { get; init; }
    public DateTime? FileTime { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public List<ReportSection> Sections { get; } = [];
    public List<MapPoint> MapPoints { get; } = [];

    /// <summary>The language the labels were written in.</summary>
    public AppLanguage Language { get; init; } = Loc.Language;

    public IEnumerable<ReportSection> SectionsOn(ReportTab tab) => Sections.Where(s => s.Tab == tab);
}
