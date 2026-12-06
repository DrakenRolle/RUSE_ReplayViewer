using System.Globalization;
using System.Numerics;
using RuseReplay.Core.Pickle;
using RuseReplay.Core.Localization;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Core.Report;

/// <summary>Turns pickle values into display text (in a culture) and into plain export values.</summary>
public static class ValueFormatter
{
    public const string None = "—";

    public static (string Display, object? Raw) Format(object? v, ValueKind kind, CultureInfo c)
    {
        switch (kind)
        {
            case ValueKind.YesNo when PyGraph.AsBool(v) is bool b:
                return (YesNo(b), b);
            case ValueKind.Seconds when PyGraph.AsDouble(v) is double s:
                return (Duration(s, c), s);
            case ValueKind.Degrees when PyGraph.AsDouble(v) is double deg:
                return (deg.ToString("0.#", c) + "°", deg);
            case ValueKind.Vector when PyGraph.AsVector(v) is double[] vec:
                return (Vector(vec, c), vec);
            case ValueKind.Text when v is string s:
                return (s, s);
        }
        if (PyGraph.AsEnum(v) is { } en)
            return ($"{Scalar(en.Value, c)} ({en.Type})", Plain(en.Value));
        if (PyGraph.AsVector(v) is double[] vector)
            return (Vector(vector, c), vector);
        return (Compact(v, c), Plain(v));
    }

    public static string YesNo(bool b) => b ? T("Ja", "Yes") : T("Nein", "No");

    public static string Duration(double seconds, CultureInfo c)
    {
        var t = TimeSpan.FromSeconds(seconds);
        string clock = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00} h" : $"{(int)t.TotalMinutes}:{t.Seconds:00} min";
        return $"{clock} ({seconds.ToString("0.##", c)} s)";
    }

    public static string Vector(double[] v, CultureInfo c) => string.Join(" / ", v.Select(x => x.ToString("#,0.#", c)));

    public static string Scalar(object? v, CultureInfo c) => v switch
    {
        null => None,
        bool b => YesNo(b),
        long l => l.ToString("#,0", c),
        BigInteger bi => bi.ToString(c),
        double d when d == Math.Floor(d) && Math.Abs(d) < 1e15 => d.ToString("#,0", c),
        double d => d.ToString("#,0.####", c),
        string s => s,
        PyBytes b => "0x" + PyGraph.Hex(b.Data, 32),
        _ => PyGraph.Describe(v, c),
    };

    /// <summary>Short text for any value; small lists and dicts are written out.</summary>
    public static string Compact(object? v, CultureInfo c, int budget = 160)
    {
        var s = CompactInner(v, c, 0);
        return s.Length > budget ? s[..budget] + "…" : s;
    }

    private static string CompactInner(object? v, CultureInfo c, int depth)
    {
        if (depth > 3) return "…";
        switch (v)
        {
            case PyDict d:
                if (d.Count == 0) return "{}";
                return "{" + string.Join(", ", d.Take(12).Select(kv => $"{PyGraph.KeyText(kv.Key)}: {CompactInner(kv.Value, c, depth + 1)}")) + (d.Count > 12 ? ", …" : "") + "}";
            case List<object?> l:
                if (l.Count == 0) return "[]";
                return "[" + string.Join(", ", l.Take(12).Select(x => CompactInner(x, c, depth + 1))) + (l.Count > 12 ? ", …" : "") + "]";
            case PyObject o when PyGraph.AsEnum(o) is { } en:
                return $"{en.Type}({Scalar(en.Value, c)})";
            case PyObject o when PyGraph.AsVector(o) is double[] vec:
                return "(" + Vector(vec, c) + ")";
            case PyObject o:
                return o.ShortTypeName;
            default:
                return Scalar(v, c);
        }
    }

    /// <summary>A value as plain export data: long, double, string, bool, double[] or null.</summary>
    public static object? Plain(object? v) => v switch
    {
        null or bool or long or double or string => v,
        BigInteger bi => bi.ToString(CultureInfo.InvariantCulture),
        PyBytes b => PyGraph.Hex(b.Data),
        _ when PyGraph.AsEnum(v) is { } en => Plain(en.Value),
        _ when PyGraph.AsVector(v) is double[] vec => vec,
        _ => Compact(v, CultureInfo.InvariantCulture, 4000),
    };
}
