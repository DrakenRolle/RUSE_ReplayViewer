using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;
using RuseReplay.Core.Format;
using RuseReplay.Core.Pickle;
using RuseReplay.Core.Report;

namespace RuseReplay.Core.Export;

/// <summary>Writes a report as XML, with the same content as <see cref="JsonExporter"/>.</summary>
public static class XmlExporter
{
    public static void Write(ReplayReport report, Stream output, bool includeRaw = true)
    {
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
        using var w = XmlWriter.Create(output, settings);
        w.WriteStartDocument();
        w.WriteStartElement("ruseReplay");
        w.WriteAttributeString("formatVersion", "1");
        w.WriteAttributeString("xml", "lang", null, RuseReplay.Core.Localization.Loc.Code(report.Language));
        w.WriteAttributeString("file", Clean(report.FileName));
        if (report.FilePath is { } p) w.WriteAttributeString("path", Clean(p));
        if (report.FileTime is DateTime t) w.WriteAttributeString("fileTime", t.ToString("o", CultureInfo.InvariantCulture));
        w.WriteAttributeString("title", Clean(report.Title));

        foreach (var s in report.Sections) WriteSection(w, s);

        w.WriteStartElement("orders");
        foreach (var o in report.File.Orders) WriteOrder(w, o);
        w.WriteEndElement();

        if (includeRaw) WriteRaw(w, report.File);
        w.WriteEndElement();
        w.WriteEndDocument();
    }

    private static void WriteSection(XmlWriter w, ReportSection s)
    {
        w.WriteStartElement("section");
        w.WriteAttributeString("id", s.Id);
        w.WriteAttributeString("title", Clean(s.Title));
        w.WriteAttributeString("tab", ReportTabs.Title(s.Tab));
        if (s.Description is { } d) w.WriteElementString("description", Clean(d));
        foreach (var f in s.Fields)
        {
            w.WriteStartElement("field");
            w.WriteAttributeString("label", Clean(f.Label));
            if (f.Key is { } k) w.WriteAttributeString("key", Clean(k));
            w.WriteAttributeString("certainty", f.Certainty.ToString().ToLowerInvariant());
            w.WriteAttributeString("display", Clean(f.Display));
            if (f.Description is { } desc) w.WriteAttributeString("description", Clean(desc));
            w.WriteString(Clean(Plain(f.Raw)));
            w.WriteEndElement();
        }
        foreach (var t in s.Tables)
        {
            w.WriteStartElement("table");
            w.WriteAttributeString("id", t.Id);
            w.WriteAttributeString("title", Clean(t.Title));
            foreach (var row in t.Rows)
            {
                w.WriteStartElement("row");
                for (int i = 0; i < t.Columns.Count; i++)
                {
                    var v = i < row.Length ? row[i] : null;
                    if (v is null) continue;
                    w.WriteStartElement("cell");
                    w.WriteAttributeString("column", t.Columns[i].Key);
                    w.WriteAttributeString("header", Clean(t.Columns[i].Header));
                    w.WriteString(Clean(Plain(v)));
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void WriteOrder(XmlWriter w, ReplayOrder o)
    {
        w.WriteStartElement("order");
        w.WriteAttributeString("turn", o.Turn.ToString(CultureInfo.InvariantCulture));
        w.WriteAttributeString("player", o.Player.ToString(CultureInfo.InvariantCulture));
        w.WriteAttributeString("opcode", $"0x{o.Opcode:X2}");
        w.WriteAttributeString("name", o.Info.Name);
        w.WriteAttributeString("certainty", o.Info.Certainty.ToString().ToLowerInvariant());
        w.WriteAttributeString("args", PyGraph.Hex(o.Args));
        if (o.Build is { } b)
        {
            w.WriteStartElement("build");
            w.WriteAttributeString("camp", b.Camp.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("descriptor", b.Descriptor.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("sequence", b.Sequence.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("x", b.X.ToString("R", CultureInfo.InvariantCulture));
            w.WriteAttributeString("y", b.Y.ToString("R", CultureInfo.InvariantCulture));
            w.WriteAttributeString("z", b.Z.ToString("R", CultureInfo.InvariantCulture));
            w.WriteAttributeString("yawRadians", b.Yaw.ToString("R", CultureInfo.InvariantCulture));
            w.WriteAttributeString("padId", b.PadId.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("unknown", b.Unknown.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("flag", b.Flag.ToString(CultureInfo.InvariantCulture));
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void WriteRaw(XmlWriter w, ReplayFile f)
    {
        w.WriteStartElement("raw");
        var ids = new RawGraphIds(f.StateBlocks.Select(b => b.Root));
        foreach (var b in f.StateBlocks)
        {
            w.WriteStartElement("statePickle");
            w.WriteAttributeString("index", b.Index.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("offset", b.Offset.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("length", b.Length.ToString(CultureInfo.InvariantCulture));
            if (b.Error is { } e) w.WriteAttributeString("error", Clean(e));
            WriteNode(w, b.Root, ids, null);
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void WriteNode(XmlWriter w, object? v, RawGraphIds ids, string? key)
    {
        void Start(string name)
        {
            w.WriteStartElement(name);
            if (key is not null) w.WriteAttributeString("key", Clean(key));
            if (v is not null && ids.IdOf(v) is int id) w.WriteAttributeString("id", id.ToString(CultureInfo.InvariantCulture));
        }

        if (v is not null && PyGraph.IsContainer(v) && !ids.TryWrite(v))
        {
            w.WriteStartElement("ref");
            if (key is not null) w.WriteAttributeString("key", Clean(key));
            w.WriteAttributeString("id", ids.IdOf(v)!.Value.ToString(CultureInfo.InvariantCulture));
            w.WriteEndElement();
            return;
        }

        switch (v)
        {
            case null: Start("none"); break;
            case bool b: Start("bool"); w.WriteString(b ? "true" : "false"); break;
            case long or BigInteger: Start("int"); w.WriteString(Convert.ToString(v, CultureInfo.InvariantCulture)); break;
            case double d: Start("float"); w.WriteString(d.ToString("R", CultureInfo.InvariantCulture)); break;
            case string s: Start("str"); w.WriteString(Clean(s)); break;
            case PyBytes by: Start("bytes"); w.WriteString(PyGraph.Hex(by.Data)); break;
            case PyGlobal g: Start("global"); w.WriteAttributeString("name", g.FullName); break;
            case PyDict d:
                Start("dict");
                foreach (var kv in d) WriteNode(w, kv.Value, ids, PyGraph.KeyText(kv.Key));
                break;
            case PyTuple t:
                Start("tuple");
                foreach (var x in t) WriteNode(w, x, ids, null);
                break;
            case List<object?> l:
                Start("list");
                foreach (var x in l) WriteNode(w, x, ids, null);
                break;
            case PyObject o:
                Start("object");
                w.WriteAttributeString("type", o.Class?.FullName ?? "?");
                if (o.Class is null) WriteNode(w, o.Callable, ids, "$callable");
                if (o.Args.Count > 0)
                {
                    w.WriteStartElement("args");
                    foreach (var x in o.Args) WriteNode(w, x, ids, null);
                    w.WriteEndElement();
                }
                if (o.State is not null)
                {
                    w.WriteStartElement("state");
                    WriteNode(w, o.State, ids, null);
                    w.WriteEndElement();
                }
                if (o.Items.Count > 0)
                {
                    w.WriteStartElement("items");
                    foreach (var x in o.Items) WriteNode(w, x, ids, null);
                    w.WriteEndElement();
                }
                if (o.SetItems.Count > 0)
                {
                    w.WriteStartElement("setitems");
                    foreach (var kv in o.SetItems) WriteNode(w, kv.Value, ids, PyGraph.KeyText(kv.Key));
                    w.WriteEndElement();
                }
                break;
            case PyPersistent p:
                Start("persistent");
                WriteNode(w, p.Id, ids, null);
                break;
            default:
                Start("value");
                w.WriteString(Clean(v.ToString() ?? ""));
                break;
        }
        w.WriteEndElement();
    }

    private static string Plain(object? v) => v switch
    {
        null => "",
        bool b => b ? "true" : "false",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        double[] arr => string.Join(" ", arr.Select(x => x.ToString("R", CultureInfo.InvariantCulture))),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>Removes characters XML cannot hold.</summary>
    private static string Clean(string s)
    {
        if (s.All(XmlConvert.IsXmlChar)) return s;
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s) sb.Append(XmlConvert.IsXmlChar(ch) || char.IsSurrogate(ch) ? ch : '�');
        return sb.ToString();
    }
}
