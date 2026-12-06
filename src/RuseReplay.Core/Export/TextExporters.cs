using System.Globalization;
using System.Text;
using RuseReplay.Core.Format;
using RuseReplay.Core.Report;
using RuseReplay.Core.Localization;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Core.Export;

/// <summary>
/// CSV files (fields in one file, each table in its own) and tab-separated text for the clipboard.
/// Numbers use the given culture so Excel opens them correctly; the CSV separator is the culture's
/// list separator (";" for German).
/// </summary>
public static class CsvExporter
{
    /// <summary>
    /// Writes the fields to <paramref name="path"/> and each table to "&lt;name&gt;.&lt;table id&gt;.csv" next to it.
    /// Returns all files written.
    /// </summary>
    public static List<string> WriteFiles(ReplayReport report, string path, CultureInfo culture)
    {
        var sep = Separator(culture);
        var written = new List<string>();
        var utf8Bom = new UTF8Encoding(true);

        using (var w = new StreamWriter(path, false, utf8Bom))
            WriteFields(report, w, culture, sep);
        written.Add(path);

        var dir = Path.GetDirectoryName(path) ?? ".";
        var baseName = Path.GetFileNameWithoutExtension(path);
        foreach (var table in report.Sections.SelectMany(s => s.Tables))
        {
            var tablePath = Path.Combine(dir, $"{baseName}.{table.Id}.csv");
            using var w = new StreamWriter(tablePath, false, utf8Bom);
            WriteTable(table, w, culture, sep);
            written.Add(tablePath);
        }
        return written;
    }

    public static void WriteFields(ReplayReport report, TextWriter w, CultureInfo culture, string? separator = null)
    {
        var sep = separator ?? Separator(culture);
        WriteRow(w, sep, T("Bereich", "Tab"), T("Abschnitt", "Section"), T("Bezeichnung", "Label"), T("Wert", "Value"), T("Schlüssel", "Key"), T("Sicherheit", "Certainty"), T("Beschreibung", "Description"));
        foreach (var s in report.Sections)
            foreach (var f in s.Fields)
                WriteRow(w, sep, ReportTabs.Title(s.Tab), s.Title, f.Label, f.Display, f.Key ?? "", ReportBuilder.CertaintyText(f.Certainty), f.Description ?? "");
    }

    public static void WriteTable(ReportTable table, TextWriter w, CultureInfo culture, string? separator = null)
    {
        var sep = separator ?? Separator(culture);
        WriteRow(w, sep, [.. table.Columns.Select(c => c.Header)]);
        foreach (var row in table.Rows)
            WriteRow(w, sep, [.. row.Select(v => Cell(v, culture))]);
    }

    public static string Separator(CultureInfo culture) =>
        string.IsNullOrEmpty(culture.TextInfo.ListSeparator) ? "," : culture.TextInfo.ListSeparator;

    internal static string Cell(object? v, CultureInfo culture) => v switch
    {
        null => "",
        bool b => ValueFormatter.YesNo(b),
        double d => d.ToString("0.####", culture),
        double[] arr => string.Join(" / ", arr.Select(x => x.ToString("0.####", culture))),
        IFormattable f => f.ToString(null, culture),
        _ => v.ToString() ?? "",
    };

    private static void WriteRow(TextWriter w, string sep, params string[] cells)
    {
        w.WriteLine(string.Join(sep, cells.Select(c => Quote(c, sep))));
    }

    private static string Quote(string s, string sep) =>
        s.Contains(sep, StringComparison.Ordinal) || s.Contains('"') || s.Contains('\n') || s.Contains('\r')
            ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : s;
}

/// <summary>Plain text: tab-separated for the clipboard (pastes into Excel), or aligned for a console.</summary>
public static class TextExporter
{
    public static string ToTabSeparated(ReplayReport report, CultureInfo culture)
    {
        var sb = new StringBuilder();
        sb.Append(report.Title).Append('\n');
        if (report.FilePath is { } p) sb.Append(p).Append('\n');
        foreach (var s in report.Sections)
        {
            sb.Append('\n').Append(ReportTabs.Title(s.Tab)).Append(" – ").Append(s.Title).Append('\n');
            foreach (var f in s.Fields)
                sb.Append(f.Label).Append('\t').Append(OneLine(f.Display)).Append('\t').Append(ReportBuilder.CertaintyText(f.Certainty)).Append('\n');
            foreach (var t in s.Tables)
            {
                sb.Append('\n').Append(t.Title).Append('\n');
                sb.Append(string.Join('\t', t.Columns.Select(c => c.Header))).Append('\n');
                foreach (var row in t.Rows)
                    sb.Append(string.Join('\t', row.Select(v => OneLine(CsvExporter.Cell(v, culture))))).Append('\n');
            }
        }
        return sb.ToString();
    }

    public static string ToReadableText(ReplayReport report, CultureInfo culture)
    {
        var sb = new StringBuilder();
        sb.AppendLine(report.Title);
        if (report.FilePath is { } p) sb.AppendLine(p);
        foreach (var s in report.Sections)
        {
            sb.AppendLine();
            sb.AppendLine($"== {ReportTabs.Title(s.Tab)}: {s.Title}");
            int width = s.Fields.Count == 0 ? 0 : Math.Min(40, s.Fields.Max(f => f.Label.Length));
            foreach (var f in s.Fields)
            {
                var mark = f.Certainty switch { Certainty.Confirmed => " ", Certainty.Likely => "~", _ => "?" };
                sb.AppendLine($"{mark} {f.Label.PadRight(width)}  {OneLine(f.Display)}");
            }
            foreach (var t in s.Tables)
            {
                sb.AppendLine($"-- {t.Title}");
                var cells = t.Rows.Select(r => r.Select(v => OneLine(CsvExporter.Cell(v, culture))).ToArray()).ToList();
                var widths = t.Columns.Select((c, i) => Math.Min(60, Math.Max(c.Header.Length, cells.Select(r => i < r.Length ? r[i].Length : 0).DefaultIfEmpty(0).Max()))).ToArray();
                sb.AppendLine(string.Join("  ", t.Columns.Select((c, i) => c.Header.PadRight(widths[i]))));
                foreach (var r in cells)
                    sb.AppendLine(string.Join("  ", r.Select((v, i) => (v.Length > widths[i] ? v[..(widths[i] - 1)] + "…" : v).PadRight(widths[i]))));
            }
        }
        sb.AppendLine();
        sb.AppendLine(T("Legende: ' ' sicher, '~' wahrscheinlich, '?' unklar", "Legend: ' ' confirmed, '~' likely, '?' unclear"));
        return sb.ToString();
    }

    private static string OneLine(string s) => s.Replace("\r", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\t', ' ');
}
