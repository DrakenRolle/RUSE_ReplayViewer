using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using RuseReplay.Core.Localization;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Core.Pickle;

public sealed class PickleException(string message) : Exception(message);

/// <summary>
/// Reads Python pickles (protocols 0-2, plus the common opcodes of 3-5) into a plain object graph.
/// Classes and functions become <see cref="PyGlobal"/> names and calls become <see cref="PyObject"/>
/// records, so nothing is ever imported or executed: loading an untrusted replay is safe.
/// </summary>
/// <remarks>
/// Python 2 byte strings become <see cref="string"/> when they are readable text and
/// <see cref="PyBytes"/> otherwise. Integers are <see cref="long"/> (or <see cref="BigInteger"/>
/// when they do not fit), floats are <see cref="double"/>.
/// </remarks>
public sealed class PickleReader
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    private readonly byte[] _data;
    private readonly int _start;
    private readonly int _end;
    private int _pos;
    private readonly List<object?> _stack = [];
    private readonly Stack<int> _marks = new();
    private readonly Dictionary<long, object?> _memo = [];

    private PickleReader(byte[] data, int offset, int length)
    {
        if (offset < 0 || length < 0 || offset + length > data.Length)
            throw new ArgumentOutOfRangeException(nameof(length));
        _data = data;
        _start = _pos = offset;
        _end = offset + length;
    }

    public static object? Load(byte[] data) => Load(data, 0, data.Length);

    public static object? Load(byte[] data, int offset, int length) => new PickleReader(data, offset, length).Run();

    private object? Run()
    {
        while (true)
        {
            int at = _pos - _start;
            byte op = ReadByte();
            switch (op)
            {
                case 0x80: ReadByte(); break;                       // PROTO
                case 0x95: ReadBytes(8); break;                     // FRAME
                case (byte)'.': return Pop();                       // STOP
                case (byte)'(': _marks.Push(_stack.Count); break;   // MARK
                case (byte)'N': Push(null); break;
                case 0x88: Push(true); break;
                case 0x89: Push(false); break;

                case (byte)'I':
                {
                    var s = ReadLine();
                    Push(s == "00" ? false : s == "01" ? true : long.Parse(s, CultureInfo.InvariantCulture));
                    break;
                }
                case (byte)'J': Push((long)ReadInt32()); break;
                case (byte)'K': Push((long)ReadByte()); break;
                case (byte)'M': Push((long)BinaryPrimitives.ReadUInt16LittleEndian(ReadBytes(2))); break;
                case (byte)'L': Push(Normalize(BigInteger.Parse(ReadLine().TrimEnd('L'), CultureInfo.InvariantCulture))); break;
                case 0x8a: Push(ReadLong(ReadByte())); break;      // LONG1
                case 0x8b: Push(ReadLong(ReadInt32())); break;     // LONG4
                case (byte)'F': Push(double.Parse(ReadLine(), NumberStyles.Float, CultureInfo.InvariantCulture)); break;
                case (byte)'G': Push(BinaryPrimitives.ReadDoubleBigEndian(ReadBytes(8))); break;

                case (byte)'S': Push(Py2String(UnescapeStringLiteral(ReadLine()))); break;
                case (byte)'T': Push(Py2String(ReadBytes(ReadInt32()))); break;
                case (byte)'U': Push(Py2String(ReadBytes(ReadByte()))); break;
                case (byte)'V': Push(RawUnicodeEscape(ReadLine())); break;
                case (byte)'X': Push(Encoding.UTF8.GetString(ReadBytes(checked((int)ReadUInt32())))); break;
                case 0x8c: Push(Encoding.UTF8.GetString(ReadBytes(ReadByte()))); break;
                case 0x8d: Push(Encoding.UTF8.GetString(ReadBytes(checked((int)ReadUInt64())))); break;
                case (byte)'B': Push(new PyBytes(ReadBytes(checked((int)ReadUInt32())))); break;
                case (byte)'C': Push(new PyBytes(ReadBytes(ReadByte()))); break;
                case 0x8e: Push(new PyBytes(ReadBytes(checked((int)ReadUInt64())))); break;
                case 0x96: Push(new PyBytes(ReadBytes(checked((int)ReadUInt64())))); break;

                case (byte)']': Push(new PyList()); break;
                case (byte)'}': Push(new PyDict()); break;
                case (byte)')': Push(new PyTuple()); break;
                case 0x8f: Push(new PyList()); break;               // EMPTY_SET
                case 0x90:                                          // ADDITEMS
                {
                    var items = PopMark();
                    if (Peek() is List<object?> set) set.AddRange(items);
                    break;
                }
                case 0x91: Push(new PyTuple(PopMark())); break;    // FROZENSET
                case (byte)'l': Push(new PyList(PopMark())); break;
                case (byte)'t': Push(new PyTuple(PopMark())); break;
                case (byte)'d':
                {
                    var items = PopMark();
                    var d = new PyDict();
                    for (int i = 0; i + 1 < items.Count; i += 2) d.Set(items[i], items[i + 1]);
                    Push(d);
                    break;
                }
                case 0x85: { var a = Pop(); Push(new PyTuple { a }); break; }
                case 0x86: { var b = Pop(); var a = Pop(); Push(new PyTuple { a, b }); break; }
                case 0x87: { var c = Pop(); var b = Pop(); var a = Pop(); Push(new PyTuple { a, b, c }); break; }

                case (byte)'a': { var v = Pop(); Append(Peek(), v); break; }
                case (byte)'e':
                {
                    var items = PopMark();
                    var target = Peek();
                    foreach (var v in items) Append(target, v);
                    break;
                }
                case (byte)'s': { var v = Pop(); var k = Pop(); SetItem(Peek(), k, v); break; }
                case (byte)'u':
                {
                    var items = PopMark();
                    var target = Peek();
                    for (int i = 0; i + 1 < items.Count; i += 2) SetItem(target, items[i], items[i + 1]);
                    break;
                }

                case (byte)'c': { var m = ReadLine(); var n = ReadLine(); Push(new PyGlobal(m, n)); break; }
                case 0x93: { var n = Pop(); var m = Pop(); Push(new PyGlobal(m?.ToString() ?? "?", n?.ToString() ?? "?")); break; }
                case (byte)'R': { var args = Pop(); var f = Pop(); Push(Call(f, AsTuple(args))); break; }
                case 0x81: { var args = Pop(); var cls = Pop(); Push(new PyObject(cls, AsTuple(args))); break; }
                case 0x92:                                          // NEWOBJ_EX
                {
                    var kw = Pop(); var args = Pop(); var cls = Pop();
                    var o = new PyObject(cls, AsTuple(args));
                    if (kw is PyDict kd) foreach (var kv in kd) o.SetItems.Set(kv.Key, kv.Value);
                    Push(o);
                    break;
                }
                case (byte)'b':                                     // BUILD
                {
                    var state = Pop();
                    if (Peek() is PyObject o) o.State = state;
                    break;
                }
                case (byte)'i':                                     // INST
                {
                    var m = ReadLine(); var n = ReadLine();
                    Push(new PyObject(new PyGlobal(m, n), new PyTuple(PopMark())));
                    break;
                }
                case (byte)'o':                                     // OBJ
                {
                    var items = PopMark();
                    if (items.Count == 0) throw Error(at, T("OBJ ohne Klasse", "OBJ without a class"));
                    Push(new PyObject(items[0], new PyTuple(items.Skip(1))));
                    break;
                }

                case (byte)'p': _memo[long.Parse(ReadLine(), CultureInfo.InvariantCulture)] = Peek(); break;
                case (byte)'q': _memo[ReadByte()] = Peek(); break;
                case (byte)'r': _memo[ReadUInt32()] = Peek(); break;
                case 0x94: _memo[_memo.Count] = Peek(); break;      // MEMOIZE
                case (byte)'g': Push(GetMemo(long.Parse(ReadLine(), CultureInfo.InvariantCulture), at)); break;
                case (byte)'h': Push(GetMemo(ReadByte(), at)); break;
                case (byte)'j': Push(GetMemo(ReadUInt32(), at)); break;

                case (byte)'0':                                     // POP
                    if (_marks.Count > 0 && _marks.Peek() == _stack.Count) _marks.Pop();
                    else Pop();
                    break;
                case (byte)'1': PopMark(); break;                   // POP_MARK
                case (byte)'2': Push(Peek()); break;                // DUP

                case (byte)'P': Push(new PyPersistent(ReadLine())); break;
                case (byte)'Q': Push(new PyPersistent(Pop())); break;
                case 0x82: Push(new PyGlobal("copyreg.extension", ReadByte().ToString(CultureInfo.InvariantCulture))); break;
                case 0x83: Push(new PyGlobal("copyreg.extension", BinaryPrimitives.ReadUInt16LittleEndian(ReadBytes(2)).ToString(CultureInfo.InvariantCulture))); break;
                case 0x84: Push(new PyGlobal("copyreg.extension", ReadInt32().ToString(CultureInfo.InvariantCulture))); break;

                default:
                    throw Error(at, $"{T("unbekannter Pickle-Befehl", "unknown pickle opcode")} 0x{op:X2}");
            }
        }
    }

    // ------------------------------------------------------------------ graph building

    private static PyObject Call(object? callable, PyTuple args)
    {
        // copy_reg._reconstructor(cls, base, state): show it as an instance of cls.
        if (callable is PyGlobal { Module: "copy_reg" or "copyreg", Name: "_reconstructor" } && args.Count >= 1 && args[0] is PyGlobal cls)
            return new PyObject(cls, new PyTuple(args.Skip(1)));
        return new PyObject(callable, args);
    }

    private static PyTuple AsTuple(object? args) => args switch
    {
        PyTuple t => t,
        List<object?> l => new PyTuple(l),
        null => [],
        _ => [args],
    };

    private static void Append(object? target, object? value)
    {
        switch (target)
        {
            case List<object?> list: list.Add(value); break;
            case PyObject o: o.Items.Add(value); break;
        }
    }

    private static void SetItem(object? target, object? key, object? value)
    {
        switch (target)
        {
            case PyDict d: d.Set(key, value); break;
            case PyObject o: o.SetItems.Set(key, value); break;
        }
    }

    private object? GetMemo(long index, int at) =>
        _memo.TryGetValue(index, out var v) ? v : throw Error(at, T($"Memo-Eintrag {index} fehlt", $"memo entry {index} missing"));

    // ------------------------------------------------------------------ stack

    private void Push(object? v) => _stack.Add(v);

    private object? Pop()
    {
        if (_stack.Count == 0 || (_marks.Count > 0 && _marks.Peek() >= _stack.Count))
            throw Error(_pos - _start, T("Stapel leer", "stack empty"));
        var v = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        return v;
    }

    private object? Peek()
    {
        if (_stack.Count == 0) throw Error(_pos - _start, T("Stapel leer", "stack empty"));
        return _stack[^1];
    }

    private List<object?> PopMark()
    {
        if (_marks.Count == 0) throw Error(_pos - _start, T("MARK fehlt", "MARK missing"));
        int m = _marks.Pop();
        var items = _stack.GetRange(m, _stack.Count - m);
        _stack.RemoveRange(m, _stack.Count - m);
        return items;
    }

    // ------------------------------------------------------------------ input

    private byte ReadByte()
    {
        if (_pos >= _end) throw Error(_pos - _start, T("unerwartetes Ende", "unexpected end"));
        return _data[_pos++];
    }

    private byte[] ReadBytes(int n)
    {
        if (n < 0 || _pos + n > _end) throw Error(_pos - _start, T("unerwartetes Ende", "unexpected end"));
        var r = _data.AsSpan(_pos, n).ToArray();
        _pos += n;
        return r;
    }

    private int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(ReadBytes(4));
    private uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian(ReadBytes(4));
    private ulong ReadUInt64() => BinaryPrimitives.ReadUInt64LittleEndian(ReadBytes(8));

    private string ReadLine()
    {
        int i = Array.IndexOf(_data, (byte)'\n', _pos, _end - _pos);
        if (i < 0) throw Error(_pos - _start, T("Zeilenende fehlt", "end of line missing"));
        var s = Encoding.Latin1.GetString(_data, _pos, i - _pos);
        _pos = i + 1;
        return s.TrimEnd('\r');
    }

    private object ReadLong(int n)
    {
        if (n == 0) return 0L;
        return Normalize(new BigInteger(ReadBytes(n), isUnsigned: false, isBigEndian: false));
    }

    private static object Normalize(BigInteger v) =>
        v >= long.MinValue && v <= long.MaxValue ? (long)v : v;

    private PickleException Error(int at, string what) => new(T($"Pickle-Fehler bei Byte {at}: {what}", $"Pickle error at byte {at}: {what}"));

    // ------------------------------------------------------------------ strings

    /// <summary>A Python 2 str: text when it reads as text, bytes otherwise.</summary>
    internal static object Py2String(byte[] b)
    {
        bool ascii = true;
        foreach (var x in b)
        {
            if ((x < 0x20 && x is not (9 or 10 or 13)) || x == 0x7f) return new PyBytes(b);
            if (x > 0x7e) ascii = false;
        }
        if (ascii) return Encoding.ASCII.GetString(b);
        try
        {
            return StrictUtf8.GetString(b);
        }
        catch (DecoderFallbackException)
        {
            return new PyBytes(b);
        }
    }

    private static byte[] UnescapeStringLiteral(string literal)
    {
        var s = literal;
        if (s.Length >= 2 && (s[0] == '\'' || s[0] == '"') && s[^1] == s[0]) s = s[1..^1];
        var output = new List<byte>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c != '\\' || i + 1 >= s.Length)
            {
                output.Add((byte)c);
                continue;
            }
            char e = s[++i];
            switch (e)
            {
                case 'n': output.Add(10); break;
                case 'r': output.Add(13); break;
                case 't': output.Add(9); break;
                case '0': output.Add(0); break;
                case 'x' when i + 2 < s.Length:
                    output.Add(byte.Parse(s.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                    i += 2;
                    break;
                default: output.Add((byte)e); break;
            }
        }
        return [.. output];
    }

    private static string RawUnicodeEscape(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 5 < s.Length + 0 && s[i + 1] == 'u'
                && int.TryParse(s.AsSpan(i + 2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var cp))
            {
                sb.Append((char)cp);
                i += 5;
            }
            else if (s[i] == '\\' && i + 9 < s.Length + 0 && s[i + 1] == 'U'
                && int.TryParse(s.AsSpan(i + 2, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var cp32))
            {
                sb.Append(char.ConvertFromUtf32(cp32));
                i += 9;
            }
            else
            {
                sb.Append(s[i]);
            }
        }
        return sb.ToString();
    }
}
