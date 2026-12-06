using System.Collections;
using System.Numerics;

namespace RuseReplay.Core.Pickle;

/// <summary>A reference to a Python class or function ("module.name"). It is never resolved or called.</summary>
public sealed record PyGlobal(string Module, string Name)
{
    public string FullName => $"{Module}.{Name}";
    public override string ToString() => FullName;
}

/// <summary>A Python 2 byte string that is not readable text, or a protocol 3+ bytes object.</summary>
public sealed class PyBytes(byte[] data)
{
    public byte[] Data { get; } = data;
    public override string ToString() => Convert.ToHexString(Data);
}

public sealed class PyList : List<object?>
{
    public PyList() { }
    public PyList(IEnumerable<object?> items) : base(items) { }
}

public sealed class PyTuple : List<object?>
{
    public PyTuple() { }
    public PyTuple(IEnumerable<object?> items) : base(items) { }
}

/// <summary>A Python dict that keeps insertion order and allows any key.</summary>
public sealed class PyDict : IEnumerable<KeyValuePair<object?, object?>>
{
    private readonly List<KeyValuePair<object?, object?>> _entries = [];
    private readonly Dictionary<object, int> _index = [];

    public int Count => _entries.Count;

    public void Set(object? key, object? value)
    {
        if (key is not null && IsIndexable(key))
        {
            if (_index.TryGetValue(key, out var i))
            {
                _entries[i] = new(key, value);
                return;
            }
            _index[key] = _entries.Count;
        }
        _entries.Add(new(key, value));
    }

    public bool TryGetValue(string key, out object? value)
    {
        if (_index.TryGetValue(key, out var i))
        {
            value = _entries[i].Value;
            return true;
        }
        value = null;
        return false;
    }

    public object? this[string key] => TryGetValue(key, out var v) ? v : null;

    public bool ContainsKey(string key) => _index.ContainsKey(key);

    private static bool IsIndexable(object k) => k is string or long or double or bool or BigInteger or PyGlobal;

    public IEnumerator<KeyValuePair<object?, object?>> GetEnumerator() => _entries.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// The result of a pickled "call": REDUCE, NEWOBJ, INST or OBJ. The callable is only recorded.
/// State holds what BUILD supplied (usually the instance __dict__).
/// </summary>
public sealed class PyObject(object? callable, PyTuple args)
{
    public object? Callable { get; } = callable;
    public PyTuple Args { get; } = args;
    public object? State { get; internal set; }
    public List<object?> Items { get; } = [];
    public PyDict SetItems { get; } = new();

    public PyGlobal? Class => Callable as PyGlobal;
    public string TypeName => Class?.FullName ?? "?";
    public string ShortTypeName => Class?.Name ?? "?";

    /// <summary>The attribute dict, wherever the pickle put it.</summary>
    public PyDict? Attributes => State switch
    {
        PyDict d => d,
        PyTuple { Count: 2 } t when t[1] is PyDict slots && t[0] is null => slots,
        PyTuple { Count: > 0 } t when t[0] is PyDict d0 => d0,
        PyList { Count: > 0 } l when l[0] is PyDict d1 => d1,
        _ => null,
    };
}

/// <summary>A persistent id the pickle refers to (PERSID/BINPERSID). Not resolved.</summary>
public sealed record PyPersistent(object? Id);
