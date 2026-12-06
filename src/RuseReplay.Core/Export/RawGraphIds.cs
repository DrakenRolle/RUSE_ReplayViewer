using RuseReplay.Core.Pickle;

namespace RuseReplay.Core.Export;

/// <summary>
/// Gives an id to every container that is referenced more than once, so exports can write shared
/// and cyclic parts of the pickle graph once and point to them afterwards.
/// </summary>
internal sealed class RawGraphIds
{
    private readonly Dictionary<object, int> _ids = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _written = new(ReferenceEqualityComparer.Instance);

    public RawGraphIds(IEnumerable<object?> roots)
    {
        var counts = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<object?>(roots);
        while (todo.Count > 0)
        {
            var node = todo.Pop();
            if (node is null || !PyGraph.IsContainer(node)) continue;
            counts[node] = counts.TryGetValue(node, out var n) ? n + 1 : 1;
            if (counts[node] > 1) continue;
            foreach (var (_, child) in RawChildren(node)) todo.Push(child);
        }
        foreach (var (node, n) in counts)
            if (n > 1) _ids[node] = _ids.Count + 1;
    }

    /// <summary>Null when the node is not shared.</summary>
    public int? IdOf(object node) => _ids.TryGetValue(node, out var id) ? id : null;

    /// <summary>True the first time a shared node is written; false afterwards (write a reference then).</summary>
    public bool TryWrite(object node) => !_ids.ContainsKey(node) || _written.Add(node);

    /// <summary>The structural children (as stored, unlike the flattened tree view).</summary>
    public static IEnumerable<(string Name, object? Value)> RawChildren(object node)
    {
        switch (node)
        {
            case PyDict d:
                foreach (var kv in d)
                {
                    yield return ("key", kv.Key);
                    yield return ("value", kv.Value);
                }
                break;
            case List<object?> l:
                foreach (var v in l) yield return ("item", v);
                break;
            case PyObject o:
                yield return ("callable", o.Callable);
                foreach (var v in o.Args) yield return ("arg", v);
                yield return ("state", o.State);
                foreach (var v in o.Items) yield return ("item", v);
                foreach (var kv in o.SetItems)
                {
                    yield return ("key", kv.Key);
                    yield return ("value", kv.Value);
                }
                break;
            case PyPersistent p:
                yield return ("id", p.Id);
                break;
        }
    }
}
