using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using RuseReplay.Core.Format;
using RuseReplay.Core.Pickle;
using RuseReplay.Core.Report;

namespace RuseReplay.Core.Export;

/// <summary>
/// Writes a report as JSON: the labelled sections and tables, the orders, and optionally the
/// complete pickle graph of the starting state.
/// </summary>
/// <remarks>
/// Pickle graph encoding: objects are {"$type", "$args", "$state", "$items", "$setitems"}, byte strings
/// {"$bytes": hex}, class names {"$global"}. A node used more than once carries "$id" where it is first
/// written and is {"$ref": id} afterwards; a shared list is written as {"$id", "$list"}.
/// </remarks>
public static class JsonExporter
{
    public static void Write(ReplayReport report, Stream output, bool includeRaw = true)
    {
        using var w = new Utf8JsonWriter(output, new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
        w.WriteStartObject();
        w.WriteString("format", "ruse-replay-report");
        w.WriteString("formatVersion", "1");
        w.WriteString("language", RuseReplay.Core.Localization.Loc.Code(report.Language));
        w.WriteString("file", report.FileName);
        if (report.FilePath is { } p) w.WriteString("path", p);
        if (report.FileTime is DateTime t) w.WriteString("fileTime", t);
        w.WriteString("title", report.Title);

        w.WriteStartArray("sections");
        foreach (var s in report.Sections) WriteSection(w, s);
        w.WriteEndArray();

        w.WriteStartArray("orders");
        foreach (var o in report.File.Orders) WriteOrder(w, o);
        w.WriteEndArray();

        if (includeRaw) WriteRaw(w, report.File);
        w.WriteEndObject();
    }

    public static string ToString(ReplayReport report, bool includeRaw = true)
    {
        using var ms = new MemoryStream();
        Write(report, ms, includeRaw);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteSection(Utf8JsonWriter w, ReportSection s)
    {
        w.WriteStartObject();
        w.WriteString("id", s.Id);
        w.WriteString("title", s.Title);
        w.WriteString("tab", ReportTabs.Title(s.Tab));
        if (s.Description is { } d) w.WriteString("description", d);
        w.WriteStartArray("fields");
        foreach (var f in s.Fields)
        {
            w.WriteStartObject();
            w.WriteString("label", f.Label);
            w.WritePropertyName("value");
            WritePlain(w, f.Raw);
            w.WriteString("display", f.Display);
            if (f.Key is { } k) w.WriteString("key", k);
            w.WriteString("certainty", f.Certainty.ToString().ToLowerInvariant());
            if (f.Description is { } desc) w.WriteString("description", desc);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (s.Tables.Count > 0)
        {
            w.WriteStartArray("tables");
            foreach (var t in s.Tables)
            {
                w.WriteStartObject();
                w.WriteString("id", t.Id);
                w.WriteString("title", t.Title);
                w.WriteStartArray("columns");
                foreach (var col in t.Columns) w.WriteStringValue(col.Header);
                w.WriteEndArray();
                w.WriteStartArray("rows");
                foreach (var row in t.Rows)
                {
                    w.WriteStartObject();
                    for (int i = 0; i < t.Columns.Count; i++)
                    {
                        w.WritePropertyName(t.Columns[i].Key);
                        WritePlain(w, i < row.Length ? row[i] : null);
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        w.WriteEndObject();
    }

    private static void WriteOrder(Utf8JsonWriter w, ReplayOrder o)
    {
        w.WriteStartObject();
        w.WriteNumber("turn", o.Turn);
        w.WriteNumber("player", o.Player);
        w.WriteNumber("opcode", o.Opcode);
        w.WriteString("name", o.Info.Name);
        w.WriteString("certainty", o.Info.Certainty.ToString().ToLowerInvariant());
        w.WriteString("args", PyGraph.Hex(o.Args));
        if (o.Build is { } b)
        {
            w.WriteStartObject("build");
            w.WriteNumber("camp", b.Camp);
            w.WriteNumber("descriptor", b.Descriptor);
            w.WriteNumber("sequence", b.Sequence);
            w.WriteNumber("x", b.X);
            w.WriteNumber("y", b.Y);
            w.WriteNumber("z", b.Z);
            w.WriteNumber("yawRadians", b.Yaw);
            w.WriteNumber("padId", b.PadId);
            w.WriteNumber("unknown", b.Unknown);
            w.WriteNumber("flag", b.Flag);
            w.WriteEndObject();
        }
        w.WriteEndObject();
    }

    private static void WriteRaw(Utf8JsonWriter w, ReplayFile f)
    {
        w.WriteStartObject("raw");
        w.WriteStartObject("header");
        var h = f.Header;
        w.WriteString("magic", h.Magic);
        w.WriteNumber("0x04", h.Field04);
        w.WriteNumber("0x08_stampA", h.StampA);
        w.WriteString("0x0C_hashA", h.HashA.ToString("X8", CultureInfo.InvariantCulture));
        w.WriteNumber("0x10_stampB", h.StampB);
        w.WriteString("0x14_hashB", h.HashB.ToString("X8", CultureInfo.InvariantCulture));
        w.WriteNumber("0x18_fileSize", h.FileSize);
        w.WriteNumber("0x1C_sizeAfterHeader", h.SizeAfterHeader);
        w.WriteNumber("0x20_uncompressedSize", h.UncompressedSize);
        w.WriteNumber("0x24", h.Field24);
        w.WriteString("0x28", h.Field28.ToString("X8", CultureInfo.InvariantCulture));
        w.WriteNumber("0x2C", h.Field2C);
        w.WriteNumber("0x30", h.Field30);
        w.WriteString("0x34_hash", PyGraph.Hex(h.Hash34));
        w.WriteNumber("0x44", h.Field44);
        w.WriteNumber("0x48_infoBlockSize", h.InfoBlockSize);
        w.WriteStartArray("infoInts");
        foreach (var v in h.InfoInts) w.WriteNumberValue(v);
        w.WriteEndArray();
        w.WriteNumber("zlibOffset", f.ZlibOffset);
        w.WriteNumber("stateSize", f.StateSize);
        w.WriteNumber("ordersSize", f.OrdersSize);
        w.WriteEndObject();

        var ids = new RawGraphIds(f.StateBlocks.Select(b => b.Root));
        w.WriteStartArray("statePickles");
        foreach (var b in f.StateBlocks)
        {
            w.WriteStartObject();
            w.WriteNumber("index", b.Index);
            w.WriteNumber("offset", b.Offset);
            w.WriteNumber("length", b.Length);
            if (b.Error is { } e) w.WriteString("error", e);
            w.WritePropertyName("value");
            WriteNode(w, b.Root, ids);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteNode(Utf8JsonWriter w, object? v, RawGraphIds ids)
    {
        if (v is not null && PyGraph.IsContainer(v) && !ids.TryWrite(v))
        {
            w.WriteStartObject();
            w.WriteNumber("$ref", ids.IdOf(v)!.Value);
            w.WriteEndObject();
            return;
        }
        int? id = v is null ? null : ids.IdOf(v);
        switch (v)
        {
            case PyDict d:
                w.WriteStartObject();
                if (id is int did) w.WriteNumber("$id", did);
                foreach (var kv in d)
                {
                    w.WritePropertyName(kv.Key is string s ? s : PyGraph.Describe(kv.Key));
                    WriteNode(w, kv.Value, ids);
                }
                w.WriteEndObject();
                break;
            case List<object?> l:
                if (id is int lid)
                {
                    w.WriteStartObject();
                    w.WriteNumber("$id", lid);
                    w.WritePropertyName("$list");
                }
                w.WriteStartArray();
                foreach (var x in l) WriteNode(w, x, ids);
                w.WriteEndArray();
                if (id is not null) w.WriteEndObject();
                break;
            case PyObject o:
                w.WriteStartObject();
                if (id is int oid) w.WriteNumber("$id", oid);
                w.WriteString("$type", o.Class?.FullName ?? "?");
                if (o.Class is null)
                {
                    w.WritePropertyName("$callable");
                    WriteNode(w, o.Callable, ids);
                }
                if (o.Args.Count > 0)
                {
                    w.WriteStartArray("$args");
                    foreach (var x in o.Args) WriteNode(w, x, ids);
                    w.WriteEndArray();
                }
                if (o.State is not null)
                {
                    w.WritePropertyName("$state");
                    WriteNode(w, o.State, ids);
                }
                if (o.Items.Count > 0)
                {
                    w.WriteStartArray("$items");
                    foreach (var x in o.Items) WriteNode(w, x, ids);
                    w.WriteEndArray();
                }
                if (o.SetItems.Count > 0)
                {
                    w.WritePropertyName("$setitems");
                    WriteNode(w, o.SetItems, ids);
                }
                w.WriteEndObject();
                break;
            case PyPersistent per:
                w.WriteStartObject();
                if (id is int pid) w.WriteNumber("$id", pid);
                w.WritePropertyName("$persistent");
                WriteNode(w, per.Id, ids);
                w.WriteEndObject();
                break;
            case PyBytes b:
                w.WriteStartObject();
                w.WriteString("$bytes", PyGraph.Hex(b.Data));
                w.WriteEndObject();
                break;
            case PyGlobal g:
                w.WriteStartObject();
                w.WriteString("$global", g.FullName);
                w.WriteEndObject();
                break;
            case BigInteger bi:
                w.WriteRawValue(bi.ToString(CultureInfo.InvariantCulture));
                break;
            default:
                WritePlain(w, v);
                break;
        }
    }

    internal static void WritePlain(Utf8JsonWriter w, object? v)
    {
        switch (v)
        {
            case null: w.WriteNullValue(); break;
            case bool b: w.WriteBooleanValue(b); break;
            case long l: w.WriteNumberValue(l); break;
            case int i: w.WriteNumberValue(i); break;
            case uint u: w.WriteNumberValue(u); break;
            case double d when double.IsFinite(d): w.WriteNumberValue(d); break;
            case double d: w.WriteStringValue(d.ToString(CultureInfo.InvariantCulture)); break;
            case float f when float.IsFinite(f): w.WriteNumberValue(f); break;
            case double[] arr:
                w.WriteStartArray();
                foreach (var x in arr) WritePlain(w, x);
                w.WriteEndArray();
                break;
            default: w.WriteStringValue(Convert.ToString(v, CultureInfo.InvariantCulture)); break;
        }
    }
}
