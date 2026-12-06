using RuseReplay.Core.Format;
using RuseReplay.Core.Pickle;
using RuseReplay.Core.Localization;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Core.Report;

/// <summary>An object of the starting state stored as [class, id, state]: camps, building pads, …</summary>
public sealed record NetObject(PyGlobal Class, long Id, PyDict State, int Block);

public sealed record CampInfo(long Id, string Name, long? TeamNum, long? Alliance, bool Neutral);

public sealed class PlayerInfo
{
    public required int Slot { get; init; }
    public required string Name { get; init; }
    public required bool IsAi { get; init; }
    public required PyDict CampState { get; init; }
    public required PyDict Online { get; init; }
    public PyDict? StartPoint { get; init; }
    public CampInfo? Camp { get; init; }
    public HeaderPlayer? Steam { get; init; }
    public object? Nationality { get; init; }

    public string NameWithKind => IsAi ? $"{Name} ({T("KI", "AI")})" : Name;
    public long? Team => Camp?.TeamNum;
}

public sealed record PadInfo(long Id, string Type, double[] Position, double? Yaw, long? OwnerCampId);

/// <summary>The facts the report is built from, pulled out of the state pickles.</summary>
public sealed class ReplayAnalysis
{
    public required ReplayFile File { get; init; }
    public List<NetObject> NetObjects { get; } = [];
    public Dictionary<long, CampInfo> Camps { get; } = [];
    public List<PlayerInfo> Players { get; } = [];
    public List<PadInfo> Pads { get; } = [];
    public PyObject? Rules { get; private set; }
    public PyObject? LobbyRules { get; private set; }
    public PyDict? World { get; private set; }
    public PyObject? LaunchAction { get; private set; }

    public PlayerInfo? PlayerBySlot(long slot) => Players.FirstOrDefault(p => p.Slot == slot);
    public PlayerInfo? PlayerByCamp(long campId) => Players.FirstOrDefault(p => p.Camp?.Id == campId);

    public string CampLabel(long campId)
    {
        if (PlayerByCamp(campId) is { } p) return p.NameWithKind;
        if (Camps.TryGetValue(campId, out var c)) return c.Neutral ? "neutral" : c.Name;
        return $"{T("Lager", "Camp")} {campId}";
    }

    public static ReplayAnalysis Analyze(ReplayFile file)
    {
        var a = new ReplayAnalysis { File = file };

        foreach (var block in file.StateBlocks)
        {
            foreach (var node in PyGraph.Walk(block.Root))
            {
                if (node is List<object?> { Count: 3 } l && l[0] is PyGlobal g && l[1] is long id && l[2] is PyDict st)
                    a.NetObjects.Add(new NetObject(g, id, st, block.Index));

                if (node is PyObject o && o.Class is { } cls && o.Attributes is not null)
                {
                    if (cls.Module == "front.game_rules" && a.Rules is null) a.Rules = o;
                    else if (cls.Module == "leveldesign.launcheffetmap" && cls.Name.StartsWith("GameRules", StringComparison.Ordinal) && a.LobbyRules is null) a.LobbyRules = o;
                    else if (cls.Name.StartsWith("ActionLaunch", StringComparison.Ordinal) && a.LaunchAction is null) a.LaunchAction = o;
                }

                if (node is PyDict d && d.ContainsKey("seed") && d.ContainsKey("nb_joueurs") && a.World is null)
                    a.World = d;
            }
        }

        foreach (var obj in a.NetObjects.Where(o => o.Class.Name == "camp"))
        {
            a.Camps[obj.Id] = new CampInfo(
                obj.Id,
                obj.State["nom"] as string ?? $"camp {obj.Id}",
                PyGraph.AsLong(obj.State["teamnum"]),
                PyGraph.AsEnum(obj.State["alliance"]) is { } al ? PyGraph.AsLong(al.Value) : null,
                PyGraph.AsBool(obj.State["neutre"]) ?? false);
        }

        foreach (var obj in a.NetObjects.Where(o => o.State.ContainsKey("position") && o.Class.Name != "camp"))
        {
            if (PyGraph.AsVector(obj.State["position"]) is not double[] pos) continue;
            long? owner = obj.State["team"] is PyObject t && t.Args.Count == 1 ? PyGraph.AsLong(t.Args[0]) : null;
            a.Pads.Add(new PadInfo(obj.Id, obj.Class.Name, pos, PyGraph.AsDouble(obj.State["yaw"]), owner));
        }

        var seenCamps = new HashSet<PyDict>(ReferenceEqualityComparer.Instance);
        foreach (var block in file.StateBlocks)
        {
            foreach (var node in PyGraph.Walk(block.Root))
            {
                if (node is not PyDict camp || !camp.ContainsKey("nom") || !seenCamps.Add(camp)) continue;
                if (PyGraph.AsDict(camp["online_data"]) is not PyDict online) continue;

                var name = online["name"] as string ?? camp["nom"] as string ?? "?";
                var campInfo = a.Camps.Values.FirstOrDefault(c => c.Name == camp["nom"] as string);
                bool isAi = online["ia_difficulty"] is not null || camp["ia_startup_info"] is not null || PyGraph.AsBool(camp["is_initial_ia"]) == true;
                a.Players.Add(new PlayerInfo
                {
                    Slot = (int)(PyGraph.AsLong(online["index"]) ?? a.Players.Count),
                    Name = name,
                    IsAi = isAi,
                    CampState = camp,
                    Online = online,
                    StartPoint = PyGraph.AsDict(camp["startpos"]),
                    Camp = campInfo,
                    Steam = isAi ? null : file.HeaderPlayers.FirstOrDefault(h => h.Name == name),
                    Nationality = camp["private_nationalite"],
                });
            }
        }
        a.Players.Sort((x, y) => x.Slot.CompareTo(y.Slot));
        return a;
    }
}
