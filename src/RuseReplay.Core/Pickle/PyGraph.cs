using System.Globalization;
using System.Numerics;
using RuseReplay.Core.Localization;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Core.Pickle;

/// <summary>Helpers to walk, read and describe a pickle object graph.</summary>
public static class PyGraph
{
    /// <summary>Every container node reachable from <paramref name="root"/>, each once (cycles are fine).</summary>
    public static IEnumerable<object> Walk(object? root)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<object?>();
        todo.Push(root);
        while (todo.Count > 0)
        {
            var node = todo.Pop();
            if (node is null || !IsContainer(node) || !seen.Add(node)) continue;
            yield return node;
            foreach (var (_, child) in Children(node).Reverse()) todo.Push(child);
        }
    }

    public static bool IsContainer(object? v) => v is PyDict or List<object?> or PyObject or PyPersistent;

    /// <summary>Named children of a node, as shown in a tree view.</summary>
    public static IEnumerable<(string Name, object? Value)> Children(object? node)
    {
        switch (node)
        {
            case PyDict d:
                foreach (var kv in d) yield return (KeyText(kv.Key), kv.Value);
                break;
            case List<object?> l:
                for (int i = 0; i < l.Count; i++) yield return ($"[{i}]", l[i]);
                break;
            case PyObject o:
                for (int i = 0; i < o.Args.Count; i++) yield return ($"arg {i}", o.Args[i]);
                if (o.State is PyDict sd)
                {
                    foreach (var kv in sd) yield return (KeyText(kv.Key), kv.Value);
                }
                else if (o.State is not null)
                {
                    yield return ("state", o.State);
                }
                for (int i = 0; i < o.Items.Count; i++) yield return ($"item {i}", o.Items[i]);
                foreach (var kv in o.SetItems) yield return ($"[{KeyText(kv.Key)}]", kv.Value);
                break;
            case PyPersistent p:
                yield return ("id", p.Id);
                break;
        }
    }

    public static string KeyText(object? key) => key switch
    {
        string s => s,
        _ => Describe(key),
    };

    /// <summary>A one-line description of a value.</summary>
    public static string Describe(object? v, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.InvariantCulture;
        return v switch
        {
            null => "None",
            bool b => b ? "True" : "False",
            long l => l.ToString(culture),
            BigInteger bi => bi.ToString(culture),
            double d => d.ToString("R", culture),
            string s => "\"" + s + "\"",
            PyBytes b => $"bytes[{b.Data.Length}] {Hex(b.Data, 24)}",
            PyGlobal g => $"<{g.FullName}>",
            PyTuple t => $"{T("Tupel", "Tuple")} ({t.Count})",
            PyList l => $"{T("Liste", "List")} ({l.Count})",
            List<object?> l => $"{T("Liste", "List")} ({l.Count})",
            PyDict d => $"Dict ({d.Count})",
            PyObject o when IsVector(o) => $"vector({string.Join(", ", o.Args.Select(a => Describe(a, culture)))})",
            PyObject o when IsEnumLike(o, out var ev) => $"{o.ShortTypeName}({Describe(ev, culture)})",
            PyObject o => o.TypeName,
            PyPersistent p => $"persistent({Describe(p.Id, culture)})",
            _ => v.ToString() ?? "",
        };
    }

    public static string Hex(byte[] data, int maxBytes = int.MaxValue)
    {
        var hex = Convert.ToHexString(data.AsSpan(0, Math.Min(data.Length, maxBytes))).ToLowerInvariant();
        return data.Length > maxBytes ? hex + "…" : hex;
    }

    // ------------------------------------------------------------------ typed access

    public static PyDict? AsDict(object? v) => v as PyDict ?? (v as PyObject)?.Attributes;

    public static object? Get(object? node, string key) => AsDict(node)?[key];

    public static string? GetString(object? node, string key) => Get(node, key) as string;

    public static long? AsLong(object? v) => v switch
    {
        long l => l,
        bool b => b ? 1 : 0,
        double d when d == Math.Floor(d) && Math.Abs(d) < 9e15 => (long)d,
        _ => null,
    };

    public static double? AsDouble(object? v) => v switch
    {
        double d => d,
        long l => l,
        _ => null,
    };

    public static bool? AsBool(object? v) => v switch
    {
        bool b => b,
        long l => l != 0,
        _ => null,
    };

    /// <summary>R.U.S.E.'s <c>__builtin__.vector(x, y, z)</c>.</summary>
    public static bool IsVector(PyObject o) =>
        o.Class?.Name == "vector" && o.Args.Count == 3 && o.Args.All(a => a is double or long);

    public static double[]? AsVector(object? v) =>
        v is PyObject o && IsVector(o) ? [.. o.Args.Select(a => AsDouble(a) ?? 0)] : null;

    /// <summary>An enum value such as <c>Nationalite(0)</c> or <c>_enum_builder(GameType, 0)</c>.</summary>
    public static bool IsEnumLike(PyObject o, out object? value)
    {
        value = null;
        if (o.State is not null || o.Items.Count > 0) return false;
        if (o.Args.Count == 1 && o.Args[0] is long or string or bool)
        {
            value = o.Args[0];
            return true;
        }
        if (o.Class?.Name == "_enum_builder" && o.Args.Count == 2 && o.Args[0] is PyGlobal)
        {
            value = o.Args[1];
            return true;
        }
        return false;
    }

    /// <summary>Name and value of an enum-like object, e.g. ("TPopCapConfig", 3).</summary>
    public static (string Type, object? Value)? AsEnum(object? v)
    {
        if (v is not PyObject o || !IsEnumLike(o, out var value)) return null;
        var type = o.Class?.Name == "_enum_builder" && o.Args[0] is PyGlobal g ? g.Name : o.ShortTypeName;
        return (type, value);
    }
}
