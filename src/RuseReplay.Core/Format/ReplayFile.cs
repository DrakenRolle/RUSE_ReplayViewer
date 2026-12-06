using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using RuseReplay.Core.Pickle;
using RuseReplay.Core.Localization;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Core.Format;

/// <summary>
/// A parsed R.U.S.E. replay (<c>.ruserpl2</c>). See docs/FORMAT.md for the layout.
/// </summary>
/// <remarks>
/// The file is a deterministic lockstep replay: it stores the starting state (as Python 2 pickles)
/// and the players' orders per game turn, not what happened. Positions or kills over time are not
/// in the file; the game recomputes them when it plays the replay back.
/// </remarks>
public sealed class ReplayFile
{
    public const string Magic = "SAV0";
    public const string Extension = ".ruserpl2";
    public const int FileHeaderSize = 0x48;

    public string? SourcePath { get; private init; }
    public byte[] Raw { get; private init; } = [];
    public ReplayHeader Header { get; private init; } = null!;
    public IReadOnlyList<HeaderPlayer> HeaderPlayers { get; private init; } = [];
    public int ZlibOffset { get; private init; }
    public int TrailingZeroBytes { get; private init; }
    public byte[] Payload { get; private init; } = [];
    public uint StateSize { get; private init; }
    public uint OrdersSize { get; private init; }
    public IReadOnlyList<StateBlock> StateBlocks { get; private init; } = [];
    public IReadOnlyList<ReplayTurn> Turns { get; private init; } = [];
    public IReadOnlyList<string> Warnings { get; private init; } = [];

    public IEnumerable<ReplayOrder> Orders => Turns.SelectMany(t => t.Blocks).SelectMany(b => b.Orders);

    public static ReplayFile Load(string path) => Parse(File.ReadAllBytes(path), path);

    public static ReplayFile Parse(byte[] data, string? sourcePath = null)
    {
        var warnings = new List<string>();
        var header = ReplayHeader.Parse(data);

        if (header.FileSize != data.Length)
            warnings.Add(T($"Dateigröße laut Header ({header.FileSize}) weicht von der echten Größe ({data.Length}) ab.", $"File size in the header ({header.FileSize}) differs from the real size ({data.Length})."));

        int infoEnd = (int)Math.Min((long)FileHeaderSize + header.InfoBlockSize, data.Length);
        var players = HeaderPlayer.Scan(data.AsSpan(FileHeaderSize, infoEnd - FileHeaderSize), FileHeaderSize);

        int z = FindZlib(data, infoEnd);
        var payload = Inflate(data, z);
        if (payload.Length != header.UncompressedSize)
            warnings.Add(T($"Entpackte Größe ({payload.Length}) weicht vom Header ({header.UncompressedSize}) ab.", $"Unpacked size ({payload.Length}) differs from the header ({header.UncompressedSize})."));

        int trailing = 0;
        for (int i = data.Length - 1; i >= z && data[i] == 0; i--) trailing++;

        if (payload.Length < 8) throw new InvalidDataException(T("Die entpackten Daten sind zu kurz.", "The unpacked data is too short."));
        uint stateSize = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        uint ordersSize = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(4));
        if (8L + stateSize + ordersSize > payload.Length)
            throw new InvalidDataException(T("Die Abschnittsgrößen passen nicht zu den entpackten Daten.", "The section sizes do not match the unpacked data."));
        if (8L + stateSize + ordersSize != payload.Length)
            warnings.Add(T($"{payload.Length - 8 - stateSize - ordersSize} Byte nach dem Befehlsabschnitt sind unbekannt.", $"{payload.Length - 8 - stateSize - ordersSize} bytes after the order section are unknown."));

        var blocks = ReadStateBlocks(payload, 8, (int)stateSize, warnings);
        var turns = OrderParser.Parse(payload.AsSpan(8 + (int)stateSize, (int)ordersSize), warnings);

        return new ReplayFile
        {
            SourcePath = sourcePath,
            Raw = data,
            Header = header,
            HeaderPlayers = players,
            ZlibOffset = z,
            TrailingZeroBytes = trailing,
            Payload = payload,
            StateSize = stateSize,
            OrdersSize = ordersSize,
            StateBlocks = blocks,
            Turns = turns,
            Warnings = warnings,
        };
    }

    private static int FindZlib(byte[] data, int start)
    {
        for (int i = start; i < data.Length - 1; i++)
        {
            // zlib header: CM=8 with a 32K window (0x78) and a check value that makes it divisible by 31.
            if (data[i] == 0x78 && ((data[i] << 8) | data[i + 1]) % 31 == 0 && (data[i + 1] & 0x20) == 0)
                return i;
        }
        throw new InvalidDataException(T("Kein komprimierter Datenblock (zlib) gefunden.", "No compressed data block (zlib) found."));
    }

    private static byte[] Inflate(byte[] data, int offset)
    {
        using var input = new MemoryStream(data, offset, data.Length - offset, writable: false);
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        z.CopyTo(output);
        return output.ToArray();
    }

    private static List<StateBlock> ReadStateBlocks(byte[] payload, int offset, int size, List<string> warnings)
    {
        var blocks = new List<StateBlock>();
        int p = offset, end = offset + size;
        while (p + 4 <= end)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(p));
            if (len < 0 || p + 4 + len > end)
            {
                warnings.Add(T($"Zustandsblock {blocks.Count} hat eine ungültige Länge ({len}).", $"State block {blocks.Count} has an invalid length ({len})."));
                break;
            }
            object? root = null;
            string? error = null;
            try
            {
                root = PickleReader.Load(payload, p + 4, len);
            }
            catch (Exception e) when (e is PickleException or ArgumentException or FormatException or OverflowException)
            {
                error = e.Message;
                warnings.Add($"{T("Zustandsblock", "State block")} {blocks.Count}: {e.Message}");
            }
            blocks.Add(new StateBlock(blocks.Count, p + 4, len, root, error));
            p += 4 + len;
        }
        if (p != end) warnings.Add(T($"{end - p} Byte am Ende des Zustandsabschnitts sind unbekannt.", $"{end - p} bytes at the end of the state section are unknown."));
        return blocks;
    }
}

/// <summary>One length-prefixed pickle of the starting state.</summary>
public sealed record StateBlock(int Index, int Offset, int Length, object? Root, string? Error);

/// <summary>The fixed 72-byte header plus the start of the info block. Unclear fields keep neutral names.</summary>
public sealed class ReplayHeader
{
    public required string Magic { get; init; }
    public uint Field04 { get; init; }
    public uint StampA { get; init; }
    public uint HashA { get; init; }
    public uint StampB { get; init; }
    public uint HashB { get; init; }
    public uint FileSize { get; init; }
    public uint SizeAfterHeader { get; init; }
    public uint UncompressedSize { get; init; }
    public uint Field24 { get; init; }
    public uint Field28 { get; init; }
    public uint Field2C { get; init; }
    public uint Field30 { get; init; }
    public byte[] Hash34 { get; init; } = [];
    public uint Field44 { get; init; }
    public uint InfoBlockSize { get; init; }
    /// <summary>The u32 values at 0x4C..0x77 (start of the info block, before the first player).</summary>
    public uint[] InfoInts { get; init; } = [];

    public static ReplayHeader Parse(byte[] d)
    {
        if (d.Length < ReplayFile.FileHeaderSize + 4 || Encoding.ASCII.GetString(d, 0, 4) != ReplayFile.Magic)
            throw new InvalidDataException(T("Keine R.U.S.E.-Replay-Datei (Kennung \"SAV0\" fehlt).", "Not a R.U.S.E. replay file (\"SAV0\" signature missing)."));
        uint U(int o) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
        var info = new List<uint>();
        for (int o = 0x4C; o + 4 <= Math.Min(0x78, d.Length); o += 4) info.Add(U(o));
        return new ReplayHeader
        {
            Magic = ReplayFile.Magic,
            Field04 = U(0x04),
            StampA = U(0x08),
            HashA = U(0x0C),
            StampB = U(0x10),
            HashB = U(0x14),
            FileSize = U(0x18),
            SizeAfterHeader = U(0x1C),
            UncompressedSize = U(0x20),
            Field24 = U(0x24),
            Field28 = U(0x28),
            Field2C = U(0x2C),
            Field30 = U(0x30),
            Hash34 = d.AsSpan(0x34, 16).ToArray(),
            Field44 = U(0x44),
            InfoBlockSize = U(0x48),
            InfoInts = [.. info],
        };
    }
}

/// <summary>A human player slot in the header info block: SteamID64 and name.</summary>
public sealed record HeaderPlayer(int Offset, ulong SteamId64, string Name)
{
    public uint AccountId => (uint)(SteamId64 & 0xFFFFFFFF);

    internal static List<HeaderPlayer> Scan(ReadOnlySpan<byte> info, int baseOffset)
    {
        var list = new List<HeaderPlayer>();
        int o = 0x30;
        while (o + 8 <= info.Length)
        {
            ulong sid = BinaryPrimitives.ReadUInt64LittleEndian(info[o..]);
            // Individual account in the public universe: 0x0110_0001_xxxx_xxxx.
            if (sid >> 32 == 0x01100001)
            {
                var nameBytes = info[(o + 8)..Math.Min(info.Length, o + 8 + 128)];
                int nul = nameBytes.IndexOf((byte)0);
                if (nul >= 0) nameBytes = nameBytes[..nul];
                list.Add(new HeaderPlayer(baseOffset + o, sid, Encoding.UTF8.GetString(nameBytes)));
                o += 8 + ((nameBytes.Length + 4) & ~3);
            }
            else
            {
                o += 4;
            }
        }
        return list;
    }
}
