using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using RuseReplay.Core.Discovery;
using RuseReplay.Core.Format;
using RuseReplay.Core.Localization;
using RuseReplay.Core.Pickle;
using RuseReplay.Core.Report;

namespace RuseReplay.Viewer.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A replay in the list on the left.</summary>
public sealed class ReplayEntry(ReplayLocation location) : ObservableObject
{
    private string? _matchup;
    private string? _error;

    public ReplayLocation Location { get; } = location;
    public string Path => Location.Path;
    public string FileTitle => System.IO.Path.GetFileNameWithoutExtension(Location.Path);
    public DateTime Modified => Location.Modified;

    public string? Matchup { get => _matchup; set { if (Set(ref _matchup, value)) OnPropertyChanged(nameof(Headline)); } }
    public string? Error { get => _error; set { if (Set(ref _error, value)) OnPropertyChanged(nameof(Headline)); } }

    public string Headline => Error is not null ? Loc.T("Nicht lesbar", "Unreadable") : Matchup ?? Loc.T("Wird gelesen …", "Reading …");
    public string Details =>
        $"{Location.Modified.ToString("g", Loc.Culture)} · {(Location.Size / 1024.0).ToString("0.#", Loc.Culture)} KB · {Location.Source}";

    public bool Matches(string filter) =>
        filter.Length == 0
        || FileTitle.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
        || (Matchup?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ?? false);
}

public sealed class FolderViewModel(ReplayFolder folder)
{
    public ReplayFolder Folder { get; } = folder;
    public string Label => Folder.Label;
    public string Path => Folder.Path;
    public bool CanRemove => !Folder.IsAutomatic;
}

public sealed class FieldViewModel(ReportField source)
{
    public string Label => source.Label;
    public string Display => source.Display;
    public string? Key => source.Key;
    public bool HasKey => !string.IsNullOrEmpty(source.Key);
    public string CertaintyText => ReportBuilder.CertaintyText(source.Certainty);
    /// <summary>Language-independent, for styling: confirmed, likely or unknown.</summary>
    public string CertaintyKey => source.Certainty switch { Certainty.Confirmed => "confirmed", Certainty.Likely => "likely", _ => "unknown" };
    public string CertaintyGlyph => source.Certainty switch
    {
        Certainty.Confirmed => "",   // CheckMark
        Certainty.Likely => "",      // Unknown
        _ => "",                     // Help
    };
    public string? Description => source.Description;

    public string Tooltip
    {
        get
        {
            var parts = new List<string> { $"{Label}: {Display}" };
            if (Description is { } d) parts.Add(d);
            if (Key is { } k) parts.Add($"{Loc.T("Quelle", "Source")}: {k}");
            parts.Add($"{Loc.T("Deutung", "Certainty")}: {CertaintyText}");
            return string.Join("\n", parts);
        }
    }

    public string AsLine => $"{Label}\t{Display}";
}

public sealed class TableViewModel
{
    public TableViewModel(ReportTable table)
    {
        Title = table.Title;
        RowCount = table.Rows.Count;
        var dt = new DataTable(table.Id);
        for (int i = 0; i < table.Columns.Count; i++)
        {
            var col = table.Columns[i];
            var dc = dt.Columns.Add(col.Key, ColumnType(table, i));
            dc.Caption = col.Header;
            if (col.Format is not null) dc.ExtendedProperties["format"] = col.Format;
        }
        foreach (var row in table.Rows)
        {
            var values = new object[table.Columns.Count];
            for (int i = 0; i < values.Length; i++)
            {
                var v = i < row.Length ? row[i] : null;
                values[i] = v switch
                {
                    null => DBNull.Value,
                    bool b => ValueFormatter.YesNo(b),
                    double[] arr => string.Join(" / ", arr),
                    _ when dt.Columns[i].DataType == typeof(string) => Convert.ToString(v, Loc.Culture) ?? "",
                    _ => v,
                };
            }
            dt.Rows.Add(values);
        }
        View = dt.DefaultView;
    }

    public string Title { get; }
    public int RowCount { get; }
    public string RowCountText => RowCount == 1 ? Loc.T("(1 Zeile)", "(1 row)") : Loc.T($"({RowCount} Zeilen)", $"({RowCount} rows)");
    public DataView View { get; }

    private static Type ColumnType(ReportTable t, int i)
    {
        var values = t.Rows.Select(r => i < r.Length ? r[i] : null).Where(v => v is not null).ToList();
        if (values.Count > 0 && values.All(v => v is long)) return typeof(long);
        if (values.Count > 0 && values.All(v => v is long or double)) return typeof(double);
        return typeof(string);
    }
}

public sealed class SectionViewModel(ReportSection section)
{
    public string Title => section.Title;
    public string? Description => section.Description;
    public bool HasDescription => !string.IsNullOrEmpty(section.Description);
    public IReadOnlyList<FieldViewModel> Fields { get; } = [.. section.Fields.Select(f => new FieldViewModel(f))];
    public IReadOnlyList<TableViewModel> Tables { get; } = [.. section.Tables.Select(t => new TableViewModel(t))];
    public bool HasFields => Fields.Count > 0;
}

/// <summary>A node of the raw pickle tree. Children are made when first asked for, so cycles are fine.</summary>
public sealed class RawNode(string name, object? value, string? note = null)
{
    private IReadOnlyList<RawNode>? _children;

    public string Name { get; } = name;
    public string Value { get; } = note ?? PyGraph.Describe(value, Loc.Culture);

    public IReadOnlyList<RawNode> Children => _children ??=
        PyGraph.IsContainer(value) ? [.. PyGraph.Children(value).Select(c => new RawNode(c.Name, c.Value))] : [];
}

public sealed class ReportViewModel
{
    private static string[] BlockNames => Loc.IsGerman
        ? ["Zähler", "Spielzeit", "Lager", "Bauplätze", "Liste", "Bytes", "Spielzustand"]
        : ["Counter", "Game time", "Camps", "Building pads", "List", "Bytes", "Game state"];

    public ReportViewModel(ReplayReport report)
    {
        Report = report;
        Overview = Sections(report, ReportTab.Overview);
        Players = Sections(report, ReportTab.Players);
        Rules = Sections(report, ReportTab.Rules);
        Map = Sections(report, ReportTab.Map);
        Orders = Sections(report, ReportTab.Orders);
        File = Sections(report, ReportTab.File);
        RawRoots = [.. report.File.StateBlocks.Select(RawBlock)];
    }

    public ReplayReport Report { get; }
    public string Title => Report.Title;
    public string Subtitle => Report.Subtitle;
    public IReadOnlyList<SectionViewModel> Overview { get; }
    public IReadOnlyList<SectionViewModel> Players { get; }
    public IReadOnlyList<SectionViewModel> Rules { get; }
    public IReadOnlyList<SectionViewModel> Map { get; }
    public IReadOnlyList<SectionViewModel> Orders { get; }
    public IReadOnlyList<SectionViewModel> File { get; }
    public IReadOnlyList<RawNode> RawRoots { get; }
    public bool HasWarnings => Report.File.Warnings.Count > 0;
    public string WarningText => string.Join("\n", Report.File.Warnings);
    public IReadOnlyList<MapPoint> MapPoints => Report.MapPoints;

    private static IReadOnlyList<SectionViewModel> Sections(ReplayReport r, ReportTab tab) =>
        [.. r.SectionsOn(tab).Select(s => new SectionViewModel(s))];

    private static RawNode RawBlock(StateBlock b)
    {
        var names = BlockNames;
        var label = $"Block {b.Index}" + (b.Index < names.Length ? $" · {names[b.Index]}" : "");
        return b.Error is not null
            ? new RawNode(label, null, Loc.T("Fehler: ", "Error: ") + b.Error)
            : new RawNode(label, b.Root, $"{b.Length.ToString("#,0", Loc.Culture)} {Loc.T("Byte", "bytes")} · {PyGraph.Describe(b.Root, Loc.Culture)}");
    }
}
