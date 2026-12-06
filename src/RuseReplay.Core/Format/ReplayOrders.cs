using System.Buffers.Binary;
using RuseReplay.Core.Localization;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Core.Format;

/// <summary>How sure the meaning of a field or order is.</summary>
public enum Certainty
{
    /// <summary>Checked against the data (sizes match, positions match, …).</summary>
    Confirmed,
    /// <summary>Follows from the game's own field name, not checked against the data.</summary>
    Likely,
    /// <summary>Meaning not known yet.</summary>
    Unknown,
}

/// <summary>One recorded game turn: u32 turn, u32 unknown, u32 block count, then blocks.</summary>
public sealed record ReplayTurn(uint Turn, uint Unknown, IReadOnlyList<OrderBlock> Blocks);

/// <summary>The orders of one player in one turn: [u16 size] then u32 player slot, u32 count, orders.</summary>
public sealed record OrderBlock(uint Player, uint DeclaredCount, IReadOnlyList<ReplayOrder> Orders, byte[] Trailing);

/// <summary>A single order: one opcode byte and its arguments.</summary>
public sealed class ReplayOrder
{
    public required uint Turn { get; init; }
    public required uint Player { get; init; }
    public required int Sequence { get; init; }
    public required byte Opcode { get; init; }
    public required byte[] Args { get; init; }
    public BuildOnPadOrder? Build { get; init; }

    public OrderInfo Info => OrderCatalog.Get(Opcode);

    /// <summary>The arguments read as little-endian u32 values (any leftover bytes are ignored).</summary>
    public uint[] ArgWords
    {
        get
        {
            var words = new uint[Args.Length / 4];
            for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt32LittleEndian(Args.AsSpan(i * 4));
            return words;
        }
    }
}

/// <summary>Order 0x0C: build on a fixed building pad (DalleBatimentDepot).</summary>
public sealed record BuildOnPadOrder(
    uint Camp, uint Descriptor, uint Sequence,
    float X, float Y, float Z, float Yaw,
    uint PadId, uint Unknown, byte Flag)
{
    internal const int Size = 37;

    internal static BuildOnPadOrder Read(ReadOnlySpan<byte> a) => new(
        BinaryPrimitives.ReadUInt32LittleEndian(a),
        BinaryPrimitives.ReadUInt32LittleEndian(a[4..]),
        BinaryPrimitives.ReadUInt32LittleEndian(a[8..]),
        BinaryPrimitives.ReadSingleLittleEndian(a[12..]),
        BinaryPrimitives.ReadSingleLittleEndian(a[16..]),
        BinaryPrimitives.ReadSingleLittleEndian(a[20..]),
        BinaryPrimitives.ReadSingleLittleEndian(a[24..]),
        BinaryPrimitives.ReadUInt32LittleEndian(a[28..]),
        BinaryPrimitives.ReadUInt32LittleEndian(a[32..]),
        a[36]);
}

/// <summary>What an opcode means. Name and description are kept in both languages.</summary>
public sealed record OrderInfo(byte Opcode, int? ArgSize, LText NameText, LText DescriptionText, Certainty Certainty)
{
    public string Name => NameText.Text;
    public string Description => DescriptionText.Text;
}

/// <summary>What is known about each opcode. Unknown opcodes take the rest of their block.</summary>
public static class OrderCatalog
{
    private static readonly Dictionary<byte, OrderInfo> Known = new()
    {
        [0x0C] = new(0x0C, BuildOnPadOrder.Size, ("Versorgungsdepot bauen", "Build supply depot"),
            ("Baut auf einem festen Bauplatz (DalleBatimentDepot). Position und Bauplatz-ID stimmen mit dem Startzustand überein. " +
               "Dass es ein Versorgungsdepot ist, folgt aus dem Klassennamen.",
             "Builds on a fixed building pad (DalleBatimentDepot). Position and pad ID match the start state. " +
             "That it is a supply depot follows from the class name."), Certainty.Confirmed),
        [0x02] = new(0x02, 5, ("Spiel verlassen / Aufgeben?", "Leave game / surrender?"),
            ("Letzter Befehl der Partie, Argument ist das eigene Lager. Bedeutung geraten.", "Last order of the game; the argument is the player's own camp. Meaning guessed."), Certainty.Unknown),
        [0x03] = new(0x03, 8, ("Unbekannt (Spielstart)", "Unknown (game start)"),
            ("Kommt zweimal im ersten Zug vor, erstes Argument ist das eigene Lager.", "Appears twice in the first turn; the first argument is the player's own camp."), Certainty.Unknown),
        [0x0E] = new(0x0E, 8, ("Unbekannt", "Unknown"),
            ("Zwei u32-Werte: Zähler (0, 1, …) und das eigene Lager.", "Two u32 values: a counter (0, 1, …) and the player's own camp."), Certainty.Unknown),
    };

    public static OrderInfo Get(byte opcode) =>
        Known.TryGetValue(opcode, out var info)
            ? info
            : new OrderInfo(opcode, null, new LText($"Unbekannter Befehl 0x{opcode:X2}", $"Unknown order 0x{opcode:X2}"),
                ("Noch nicht entschlüsselt.", "Not decoded yet."), Certainty.Unknown);

    public static IReadOnlyCollection<OrderInfo> All => Known.Values;
}

internal static class OrderParser
{
    public static List<ReplayTurn> Parse(ReadOnlySpan<byte> b, List<string> warnings)
    {
        var turns = new List<ReplayTurn>();
        int p = 0;
        while (p + 12 <= b.Length)
        {
            uint turn = BinaryPrimitives.ReadUInt32LittleEndian(b[p..]);
            uint unknown = BinaryPrimitives.ReadUInt32LittleEndian(b[(p + 4)..]);
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(b[(p + 8)..]);
            p += 12;
            var blocks = new List<OrderBlock>();
            for (uint i = 0; i < count; i++)
            {
                if (p + 2 > b.Length)
                {
                    warnings.Add(T($"Zug {turn}: Befehlsblock {i} ist abgeschnitten.", $"Turn {turn}: order block {i} is cut off."));
                    break;
                }
                int size = BinaryPrimitives.ReadUInt16LittleEndian(b[p..]);
                p += 2;
                if (p + size > b.Length)
                {
                    warnings.Add(T($"Zug {turn}: Befehlsblock {i} ist länger als die Datei.", $"Turn {turn}: order block {i} is longer than the file."));
                    p = b.Length;
                    break;
                }
                blocks.Add(ParseBlock(turn, b.Slice(p, size), warnings));
                p += size;
            }
            turns.Add(new ReplayTurn(turn, unknown, blocks));
        }
        if (p != b.Length) warnings.Add(T($"{b.Length - p} Byte am Ende der Befehlsdaten sind unbekannt.", $"{b.Length - p} bytes at the end of the order data are unknown."));
        return turns;
    }

    private static OrderBlock ParseBlock(uint turn, ReadOnlySpan<byte> b, List<string> warnings)
    {
        if (b.Length < 8) return new OrderBlock(0, 0, [], b.ToArray());
        uint player = BinaryPrimitives.ReadUInt32LittleEndian(b);
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(b[4..]);
        var orders = new List<ReplayOrder>();
        int p = 8;
        for (int i = 0; i < count && p < b.Length; i++)
        {
            byte op = b[p++];
            var info = OrderCatalog.Get(op);
            int size = info.ArgSize is int s && p + s <= b.Length ? s : b.Length - p;
            if (info.ArgSize is int expected && expected != size)
                warnings.Add(T($"Zug {turn}: Befehl 0x{op:X2} ist kürzer als erwartet.", $"Turn {turn}: order 0x{op:X2} is shorter than expected."));
            var args = b.Slice(p, size).ToArray();
            p += size;
            orders.Add(new ReplayOrder
            {
                Turn = turn,
                Player = player,
                Sequence = i,
                Opcode = op,
                Args = args,
                Build = op == 0x0C && args.Length >= BuildOnPadOrder.Size ? BuildOnPadOrder.Read(args) : null,
            });
        }
        if (orders.Count != count) warnings.Add(T($"Zug {turn}: {count} Befehle angekündigt, {orders.Count} gelesen.", $"Turn {turn}: {count} orders announced, {orders.Count} read."));
        return new OrderBlock(player, count, orders, b[p..].ToArray());
    }
}
