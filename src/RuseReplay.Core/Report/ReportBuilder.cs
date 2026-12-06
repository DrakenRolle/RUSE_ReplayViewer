using System.Globalization;
using RuseReplay.Core.Format;
using RuseReplay.Core.Localization;
using RuseReplay.Core.Pickle;
using static RuseReplay.Core.Localization.Loc;

namespace RuseReplay.Core.Report;

/// <summary>Builds the labelled <see cref="ReplayReport"/> for a replay, in the current <see cref="Loc.Language"/>.</summary>
public static class ReportBuilder
{
    /// <summary>What each state pickle holds, as far as known.</summary>
    private static readonly LText[] BlockMeaning =
    [
        ("Zähler (Bedeutung unbekannt)", "Counter (meaning unknown)"),
        ("Spielzeit beim Start", "Game time at the start"),
        ("Lager (camps) mit Team und Allianz", "Camps with team and alliance"),
        ("Feste Bauplätze (Versorgungsdepots)", "Fixed building pads (supply depots)"),
        ("Leere Liste (Bedeutung unbekannt)", "Empty list (meaning unknown)"),
        ("8 Byte (Bedeutung unbekannt)", "8 bytes (meaning unknown)"),
        ("Spielzustand: Startaktion, Regeln, Welt, Lager, Bauplätze", "Game state: launch action, rules, world, camps, pads"),
    ];

    /// <param name="culture">Number and date format; <see cref="Loc.Culture"/> when left out.</param>
    public static ReplayReport Build(ReplayFile file, CultureInfo? culture = null)
    {
        var c = culture ?? Loc.Culture;
        var a = ReplayAnalysis.Analyze(file);
        var info = file.SourcePath is { } path ? new FileInfo(path) : null;

        var report = new ReplayReport
        {
            File = file,
            FileName = info?.Name ?? "Replay",
            FilePath = info?.FullName,
            FileTime = info?.Exists == true ? info.LastWriteTime : null,
            Title = Matchup(a),
            Subtitle = info is null ? "" : $"{info.Name} · {info.LastWriteTime.ToString("g", c)}",
            Language = Loc.Language,
        };

        AddOverview(report, a, c);
        AddPlayers(report, a, c);
        AddRules(report, a, c);
        AddMap(report, a, c);
        AddOrders(report, a, c);
        AddFile(report, a, c);
        return report;
    }

    // ------------------------------------------------------------------ overview

    private static string Matchup(ReplayAnalysis a)
    {
        if (a.Players.Count == 0) return "Replay";
        var teams = a.Players.GroupBy(p => p.Team ?? p.Slot).OrderBy(g => g.Key)
            .Select(g => string.Join(" & ", g.Select(p => p.NameWithKind)));
        return string.Join(" vs. ", teams);
    }

    private static void AddOverview(ReplayReport r, ReplayAnalysis a, CultureInfo c)
    {
        var s = Section(r, "overview", T("Partie", "Match"), ReportTab.Overview, T("Die wichtigsten Angaben auf einen Blick.", "The key facts at a glance."));
        s.Add(T("Partie", "Match"), r.Title, r.Title, "online_data.name", Certainty.Confirmed, T("Spieler nach Teams.", "Players by team."));
        if (a.LaunchAction?.Class is { } launch)
        {
            var mode = launch.Name switch
            {
                var n when n.Contains("Skirmish", StringComparison.Ordinal) && n.Contains("FromOutgame", StringComparison.Ordinal) =>
                    T("Gefecht, aus dem Menü gestartet", "Skirmish, started from the menu"),
                var n when n.Contains("Skirmish", StringComparison.Ordinal) => T("Gefecht", "Skirmish"),
                var n when n.Contains("Multi", StringComparison.Ordinal) => T("Mehrspieler", "Multiplayer"),
                var n => n,
            };
            s.Add(T("Spielmodus", "Game mode"), mode, launch.Name, launch.FullName, Certainty.Likely,
                T("Abgeleitet aus dem Klassennamen der Startaktion.", "Derived from the class name of the launch action."));
        }
        s.Add(T("Spieler", "Players"), a.Players.Count.ToString(c), (long)a.Players.Count, "online_data", Certainty.Confirmed);
        if (a.World is { } w)
        {
            Field(s, w, "nb_joueurs", new FieldDef(("Spieleranzahl (Welt)", "Number of players (world)"), Certainty: Certainty.Confirmed), c);
            Field(s, w, "seed", new FieldDef(("Zufallswert (Seed)", "Random seed"),
                ("Startwert des Zufallsgenerators. Mit ihm und den Befehlen spielt das Spiel die Partie nach.",
                 "Start value of the random number generator. With it and the orders the game replays the match."), Certainty.Confirmed), c);
        }
        if (a.Rules?.Attributes is { } rules)
            Field(s, rules, "total_time", FieldCatalog.Rules["total_time"], c);
        s.Add(T("Karte", "Map"), T("nicht im Klartext gespeichert", "not stored as text"), null, null, Certainty.Unknown,
            T("Der Kartenname steht nirgends als Text in der Datei. Vermutlich ist die Karte über eine Nummer im Header kodiert.",
              "The map name is not stored as text anywhere in the file. The map is probably encoded as a number in the header."));

        var orders = r.File.Orders.ToList();
        s.Add(T("Befehle", "Orders"), orders.Count.ToString("#,0", c), (long)orders.Count, null, Certainty.Confirmed,
            T("Anzahl aller aufgezeichneten Befehle.", "Number of all recorded orders."));
        if (r.File.Turns.Count > 0)
        {
            uint last = r.File.Turns.Max(t => t.Turn);
            s.Add(T("Letzter Spielzug", "Last turn"), last.ToString("#,0", c), (long)last, null, Certainty.Confirmed,
                T("Nummer des letzten Spielzugs mit einem Befehl. Wie lange ein Spielzug dauert, ist noch unbekannt.",
                  "Number of the last turn with an order. How long a turn lasts is not known yet."));
        }
        if (r.FileTime is DateTime t)
            s.Add(T("Datei gespeichert", "File saved"), t.ToString("F", c), t.ToString("o", CultureInfo.InvariantCulture), null, Certainty.Confirmed,
                T("Änderungsdatum der Datei, also etwa das Ende der Partie.", "Last write time of the file, so roughly the end of the match."));

        if (r.File.Warnings.Count > 0)
        {
            var wsec = Section(r, "warnings", T("Hinweise beim Lesen", "Notes from reading"), ReportTab.Overview,
                T("Stellen, an denen die Datei nicht ganz zum bekannten Format passt.", "Places where the file does not quite match the known format."));
            for (int i = 0; i < r.File.Warnings.Count; i++)
                wsec.Add($"{T("Hinweis", "Note")} {i + 1}", r.File.Warnings[i], r.File.Warnings[i], null, Certainty.Unknown);
        }
    }

    // ------------------------------------------------------------------ players

    private static void AddPlayers(ReplayReport r, ReplayAnalysis a, CultureInfo c)
    {
        foreach (var p in a.Players)
        {
            var s = Section(r, $"player-{p.Slot}", $"{T("Spieler", "Player")} {p.Slot + 1}: {p.Name}", ReportTab.Players,
                p.IsAi ? T("Computergegner.", "Computer opponent.") : T("Menschlicher Spieler.", "Human player."));
            s.Add(T("Typ", "Type"), p.IsAi ? T("KI", "AI") : T("Mensch", "Human"), p.IsAi ? "ai" : "human", "ia_difficulty / ia_startup_info", Certainty.Likely,
                T("KI-Spieler haben eine KI-Schwierigkeit und Startdaten für die KI.", "AI players have an AI difficulty and AI start data."));
            if (p.Steam is { } steam)
            {
                s.Add("SteamID64", steam.SteamId64.ToString(CultureInfo.InvariantCulture), steam.SteamId64.ToString(CultureInfo.InvariantCulture),
                    $"Header 0x{steam.Offset:X}", Certainty.Confirmed, T("Steam-Konto des Spielers aus dem Datei-Header.", "The player's Steam account, from the file header."));
                s.Add(T("Steam-Konto-ID", "Steam account ID"), steam.AccountId.ToString(CultureInfo.InvariantCulture), (long)steam.AccountId,
                    $"Header 0x{steam.Offset:X}", Certainty.Confirmed, T("Entspricht dem Ordner unter Steam\\userdata.", "Matches the folder under Steam\\userdata."));
            }
            if (p.Camp is { } camp)
            {
                s.Add(T("Lager", "Camp"), $"{camp.Name} (ID {camp.Id})", camp.Name, "camp.nom", Certainty.Confirmed,
                    T("Interner Name des Lagers; die ID taucht in den Befehlen auf.", "Internal name of the camp; the ID appears in the orders."));
                if (camp.TeamNum is long team)
                    s.Add("Team", (team + 1).ToString(c), team, "camp.teamnum", Certainty.Likely,
                        T("Team-Nummer im Spiel ist ab 0 gezählt, hier ab 1.", "The game counts teams from 0; shown here from 1."));
                if (camp.Alliance is long al) s.Add(T("Allianz", "Alliance"), al.ToString(c), al, "camp.alliance", Certainty.Unknown);
            }
            if (p.Nationality is not null)
            {
                var (disp, raw) = ValueFormatter.Format(p.Nationality, ValueKind.Enum, c);
                s.Add(T("Nation (Code)", "Nation (code)"), disp, raw, "private_nationalite", Certainty.Unknown,
                    T("Interne Nummer der Nation. Welche Zahl welche Nation ist, ist noch unbekannt; im Startzustand steht bei allen Lagern derselbe Wert.",
                      "Internal number of the nation. Which number is which nation is not known yet; in the start state all camps have the same value."));
            }
            FieldsFrom(s, p.Online, FieldCatalog.OnlineData, c, "online_data", skip: ["name"]);
            if (p.StartPoint is { } sp) FieldsFrom(s, sp, FieldCatalog.StartPoint, c, "startpos");
        }
    }

    // ------------------------------------------------------------------ rules

    private static void AddRules(ReplayReport r, ReplayAnalysis a, CultureInfo c)
    {
        if (a.Rules?.Attributes is { } rules)
        {
            var s = Section(r, "rules", T("Spielregeln", "Game rules"), ReportTab.Rules,
                T($"Regeln der laufenden Partie ({a.Rules.ShortTypeName}). Werte gelten für den Start der Aufnahme.",
                  $"Rules of the running match ({a.Rules.ShortTypeName}). Values are those at the start of the recording."));
            FieldsFrom(s, rules, FieldCatalog.Rules, c, "game_rules", skip: ["world", "listeners", "_GameRules__current_leader", "_GameRules__current_leader_for_acknow"]);
        }
        if (a.LobbyRules?.Attributes is { } lobby)
        {
            var s = Section(r, "lobby", T("Lobby-Einstellungen", "Lobby settings"), ReportTab.Rules,
                T($"Einstellungen, mit denen die Partie gestartet wurde ({a.LobbyRules.ShortTypeName}).",
                  $"Settings the match was started with ({a.LobbyRules.ShortTypeName})."));
            FieldsFrom(s, lobby, FieldCatalog.Rules, c, "descriptor.GameRules");
        }
    }

    // ------------------------------------------------------------------ map

    private static void AddMap(ReplayReport r, ReplayAnalysis a, CultureInfo c)
    {
        var builds = r.File.Orders.Where(o => o.Build is not null).ToList();
        string heightLabel = T("Höhe (Z)", "Height (Z)");

        var start = Section(r, "starts", T("Startpositionen", "Start positions"), ReportTab.Map,
            T("Startpunkte der Spieler in Weltkoordinaten.", "The players' start points in world coordinates."));
        var startTable = new ReportTable
        {
            Id = "starts",
            Title = T("Startpositionen", "Start positions"),
            Columns =
            [
                new(T("Spieler", "Player"), "player"), new("Team", "team"), new("X", "x", "N1"), new("Y", "y", "N1"), new(heightLabel, "z", "N1"),
                new(T("Kamera-Azimut (°)", "Camera azimuth (°)"), "azimuth", "N1"), new(T("Kamera-Neigung (°)", "Camera pitch (°)"), "site", "N1"),
                new(T("Intro-Kamerafahrt", "Intro camera path"), "campath"),
            ],
        };
        foreach (var p in a.Players)
        {
            if (p.StartPoint is not { } sp || PyGraph.AsVector(sp["position"]) is not double[] pos) continue;
            startTable.Rows.Add([p.NameWithKind, p.Team is long t ? t + 1 : null, pos[0], pos[1], pos[2],
                PyGraph.AsDouble(sp["azimut"]), PyGraph.AsDouble(sp["site"]), sp["warmup_cam_path"] as string]);
            r.MapPoints.Add(new MapPoint(pos[0], pos[1], MapPointKind.Start, p.Name, (int)(p.Team ?? p.Slot)));
        }
        start.Tables.Add(startTable);

        if (a.Pads.Count > 0)
        {
            var pads = Section(r, "pads", T("Feste Bauplätze", "Fixed building pads"), ReportTab.Map,
                T("Bauplätze aus dem Startzustand (DalleBatimentDepot). Hier werden Versorgungsdepots gebaut. „Bebaut“ zeigt, wer im Replay darauf gebaut hat.",
                  "Building pads from the start state (DalleBatimentDepot). Supply depots are built here. “Built” shows who built on them in the replay."));
            pads.Add(T("Anzahl", "Count"), a.Pads.Count.ToString(c), (long)a.Pads.Count, "list_dalle_batiment_depot", Certainty.Confirmed);
            pads.Add(T("Im Replay bebaut", "Built in the replay"), builds.Select(b => b.Build!.PadId).Distinct().Count().ToString(c), null, null, Certainty.Confirmed);
            var table = new ReportTable
            {
                Id = "pads",
                Title = T("Bauplätze", "Building pads"),
                Columns =
                [
                    new("ID", "id"), new(T("Typ", "Type"), "type"), new("X", "x", "N1"), new("Y", "y", "N1"), new(heightLabel, "z", "N1"),
                    new(T("Ausrichtung (°)", "Facing (°)"), "yaw", "N1"), new(T("Besitzer am Start", "Owner at start"), "owner"),
                    new(T("Bebaut in Zug", "Built in turn"), "built_turn"), new(T("Bebaut von", "Built by"), "built_by"),
                ],
            };
            foreach (var pad in a.Pads.OrderBy(p => p.Id))
            {
                var build = builds.FirstOrDefault(b => b.Build!.PadId == pad.Id);
                table.Rows.Add([pad.Id, pad.Type, pad.Position[0], pad.Position[1], pad.Position[2],
                    pad.Yaw is double y ? y * 180 / Math.PI : null,
                    pad.OwnerCampId is long owner ? a.CampLabel(owner) : null,
                    build is null ? null : (long)build.Turn,
                    build is null ? null : a.CampLabel(build.Build!.Camp)]);
                int team = build is not null && a.PlayerByCamp(build.Build!.Camp) is { } builder ? (int)(builder.Team ?? builder.Slot) : -1;
                r.MapPoints.Add(new MapPoint(pad.Position[0], pad.Position[1],
                    build is null ? MapPointKind.Pad : MapPointKind.BuiltPad, $"{T("Bauplatz", "Pad")} {pad.Id}", team));
            }
            pads.Tables.Add(table);
        }

        var classes = Section(r, "objects", T("Objekte im Startzustand", "Objects in the start state"), ReportTab.Map,
            T("Objekte, die das Spiel als [Klasse, ID, Zustand] speichert.", "Objects the game stores as [class, ID, state]."));
        var objTable = new ReportTable
        {
            Id = "objects",
            Title = T("Objekte", "Objects"),
            Columns = [new(T("Klasse", "Class"), "class"), new(T("Anzahl", "Count"), "count"), new("IDs", "ids")],
        };
        foreach (var g in a.NetObjects.GroupBy(o => o.Class.FullName).OrderBy(g => g.Key, StringComparer.Ordinal))
            objTable.Rows.Add([g.Key, (long)g.Count(), string.Join(", ", g.Select(o => o.Id))]);
        classes.Tables.Add(objTable);
    }

    // ------------------------------------------------------------------ orders

    private static void AddOrders(ReplayReport r, ReplayAnalysis a, CultureInfo c)
    {
        var orders = r.File.Orders.ToList();
        var s = Section(r, "orders", T("Befehle", "Orders"), ReportTab.Orders,
            T("Alle aufgezeichneten Befehle der Spieler, Zug für Zug. Das Spiel berechnet daraus beim Abspielen den Verlauf; " +
              "der Verlauf selbst (Einheitenpositionen, Kämpfe) steht nicht in der Datei.",
              "All recorded player orders, turn by turn. The game computes the course of the match from them during playback; " +
              "the course itself (unit positions, fights) is not in the file."));
        s.Add(T("Befehle", "Orders"), orders.Count.ToString("#,0", c), (long)orders.Count, null, Certainty.Confirmed);
        s.Add(T("Spielzüge mit Befehlen", "Turns with orders"), r.File.Turns.Count.ToString("#,0", c), (long)r.File.Turns.Count, null, Certainty.Confirmed);
        foreach (var g in orders.GroupBy(o => o.Opcode).OrderBy(g => g.Key))
        {
            var info = OrderCatalog.Get(g.Key);
            s.Add($"0x{g.Key:X2} {info.Name}", $"{g.Count().ToString(c)}×", (long)g.Count(), $"opcode 0x{g.Key:X2}", info.Certainty, info.Description);
        }

        var table = new ReportTable
        {
            Id = "orders",
            Title = T("Befehlsliste", "Order list"),
            Columns =
            [
                new(T("Zug", "Turn"), "turn"), new(T("Spieler", "Player"), "player"), new(T("Befehl", "Order"), "order"), new("Opcode", "opcode"),
                new("Details", "details"), new(T("Sicherheit", "Certainty"), "certainty"), new(T("Argumente (hex)", "Arguments (hex)"), "args"),
            ],
        };
        foreach (var o in orders)
        {
            var info = o.Info;
            table.Rows.Add([(long)o.Turn, a.PlayerBySlot(o.Player)?.NameWithKind ?? $"Slot {o.Player}", info.Name, $"0x{o.Opcode:X2}",
                OrderDetails(o, a, c), CertaintyText(info.Certainty), PyGraph.Hex(o.Args)]);
        }
        s.Tables.Add(table);
    }

    private static string OrderDetails(ReplayOrder o, ReplayAnalysis a, CultureInfo c)
    {
        if (o.Build is { } b)
        {
            string pos = $"{b.X.ToString("#,0", c)} / {b.Y.ToString("#,0", c)} / {b.Z.ToString("#,0", c)}";
            string yaw = (b.Yaw * 180 / Math.PI).ToString("0.#", c);
            return T($"Bauplatz {b.PadId}, Gebäudetyp {b.Descriptor}, Lager {a.CampLabel(b.Camp)}, Position {pos}, Ausrichtung {yaw}°, laufende Nr. {b.Sequence}",
                     $"Pad {b.PadId}, building type {b.Descriptor}, camp {a.CampLabel(b.Camp)}, position {pos}, facing {yaw}°, sequence no. {b.Sequence}");
        }
        var words = o.ArgWords;
        if (words.Length == 0) return o.Args.Length == 0 ? "" : $"Bytes {PyGraph.Hex(o.Args)}";
        var parts = words.Select(w => a.Camps.ContainsKey(w) && w > 2 ? $"{w} ({T("Lager", "camp")} {a.CampLabel(w)}?)" : w.ToString(c));
        return T("Werte: ", "Values: ") + string.Join(", ", parts);
    }

    public static string CertaintyText(Certainty c) => c switch
    {
        Certainty.Confirmed => T("sicher", "confirmed"),
        Certainty.Likely => T("wahrscheinlich", "likely"),
        _ => T("unklar", "unclear"),
    };

    // ------------------------------------------------------------------ file

    private static void AddFile(ReplayReport r, ReplayAnalysis a, CultureInfo c)
    {
        var f = r.File;
        var h = f.Header;
        string unknownField = T("Feld", "Field");
        string mapCandidate = T("Kandidat für eine Karten-Kennung.", "Candidate for a map ID.");

        var file = Section(r, "file", T("Datei", "File"), ReportTab.File, T("Allgemeine Angaben zur Datei.", "General facts about the file."));
        if (r.FilePath is { } path) file.Add(T("Pfad", "Path"), path, path, null, Certainty.Confirmed);
        file.Add(T("Dateigröße", "File size"), Bytes(f.Raw.Length, c), (long)f.Raw.Length, null, Certainty.Confirmed);
        file.Add("Format", T("SAV0-Container: Header, Infoblock, zlib-Daten mit Python-2-Pickles und Befehlsliste",
                             "SAV0 container: header, info block, zlib data with Python 2 pickles and the order list"), "SAV0", null, Certainty.Confirmed);
        file.Add(T("Integrität", "Integrity"), Integrity(f), f.Warnings.Count == 0, null, Certainty.Confirmed,
            T("Dateigröße und entpackte Größe stimmen mit dem Header überein, alle Blöcke wurden gelesen.",
              "File size and unpacked size match the header, and all blocks were read."));

        var hdr = Section(r, "header", T("Datei-Header", "File header"), ReportTab.File,
            T("Die festen 72 Byte am Dateianfang und der Beginn des Infoblocks.", "The fixed 72 bytes at the start of the file and the start of the info block."));
        hdr.Add(T("Kennung", "Signature"), h.Magic, h.Magic, "0x00", Certainty.Confirmed, T("Immer „SAV0“.", "Always “SAV0”."));
        hdr.Add($"{unknownField} 0x04", h.Field04.ToString(c), (long)h.Field04, "0x04", Certainty.Unknown);
        hdr.Add(T("Zeitstempel A", "Timestamp A"), Stamp(h.StampA, c), (long)h.StampA, "0x08", Certainty.Unknown,
            T("Sieht aus wie ein Unix-Zeitstempel, liegt aber vor der Partie. Vielleicht das Build-Datum der Spielversion.",
              "Looks like a Unix timestamp but lies before the match. Perhaps the build date of the game version."));
        hdr.Add(T("Prüfwert A", "Check value A"), $"0x{h.HashA:X8}", $"{h.HashA:X8}", "0x0C", Certainty.Unknown);
        hdr.Add(T("Zeitstempel B", "Timestamp B"), Stamp(h.StampB, c), (long)h.StampB, "0x10", Certainty.Unknown,
            T("Wie Zeitstempel A, wenige Stunden früher.", "Like timestamp A, a few hours earlier."));
        hdr.Add(T("Prüfwert B", "Check value B"), $"0x{h.HashB:X8}", $"{h.HashB:X8}", "0x14", Certainty.Unknown);
        hdr.Add(T("Dateigröße laut Header", "File size in header"), Bytes(h.FileSize, c) + Check(h.FileSize == f.Raw.Length), (long)h.FileSize, "0x18", Certainty.Confirmed);
        hdr.Add(T("Größe nach dem Header", "Size after header"), Bytes(h.SizeAfterHeader, c) + Check(h.SizeAfterHeader == f.Raw.Length - ReplayFile.FileHeaderSize),
            (long)h.SizeAfterHeader, "0x1C", Certainty.Confirmed, T("Dateigröße minus 72 Byte Header.", "File size minus the 72-byte header."));
        hdr.Add(T("Entpackte Größe", "Unpacked size"), Bytes(h.UncompressedSize, c) + Check(h.UncompressedSize == f.Payload.Length), (long)h.UncompressedSize, "0x20", Certainty.Confirmed);
        hdr.Add($"{unknownField} 0x24", h.Field24.ToString(c), (long)h.Field24, "0x24", Certainty.Unknown, T("Vielleicht eine Formatversion.", "Perhaps a format version."));
        hdr.Add($"{unknownField} 0x28", $"0x{h.Field28:X8}", $"{h.Field28:X8}", "0x28", Certainty.Unknown);
        hdr.Add($"{unknownField} 0x2C", h.Field2C.ToString(c), (long)h.Field2C, "0x2C", Certainty.Unknown, mapCandidate);
        hdr.Add($"{unknownField} 0x30", h.Field30.ToString(c), (long)h.Field30, "0x30", Certainty.Unknown, mapCandidate);
        hdr.Add(T("Prüfsumme (16 Byte)", "Checksum (16 bytes)"), PyGraph.Hex(h.Hash34), PyGraph.Hex(h.Hash34), "0x34", Certainty.Unknown,
            T("16 Byte, vielleicht ein MD5-Wert.", "16 bytes, perhaps an MD5 hash."));
        hdr.Add($"{unknownField} 0x44", h.Field44.ToString("#,0", c), (long)h.Field44, "0x44", Certainty.Unknown);
        hdr.Add(T("Größe des Infoblocks", "Info block size"), Bytes(h.InfoBlockSize, c), (long)h.InfoBlockSize, "0x48", Certainty.Confirmed,
            T("Der Infoblock beginnt bei 0x48 mit seiner eigenen Größe; danach folgen die zlib-Daten.",
              "The info block starts at 0x48 with its own size; the zlib data follows it."));
        for (int i = 0; i < h.InfoInts.Length; i++)
        {
            if (h.InfoInts[i] == 0 && i > 5) continue;
            int off = 0x4C + i * 4;
            hdr.Add($"{T("Infoblock", "Info block")} 0x{off:X2}", h.InfoInts[i].ToString(c), (long)h.InfoInts[i], $"0x{off:X2}", Certainty.Unknown);
        }
        foreach (var hp in f.HeaderPlayers)
            hdr.Add($"{T("Spieler-Eintrag", "Player entry")} 0x{hp.Offset:X}", $"{hp.Name} (SteamID64 {hp.SteamId64})", hp.Name, $"0x{hp.Offset:X}", Certainty.Confirmed,
                T("8 Byte SteamID64, danach der Name mit Null am Ende.", "8-byte SteamID64, then the name ending in a null byte."));

        var data = Section(r, "payload", T("Komprimierte Daten", "Compressed data"), ReportTab.File, T("Aufbau des zlib-Blocks.", "Layout of the zlib block."));
        data.Add(T("zlib-Beginn", "zlib start"), $"0x{f.ZlibOffset:X}", (long)f.ZlibOffset, null, Certainty.Confirmed);
        data.Add(T("Nullbytes am Dateiende", "Zero bytes at end of file"), Bytes(f.TrailingZeroBytes, c), (long)f.TrailingZeroBytes, null, Certainty.Confirmed);
        data.Add(T("Entpackt", "Unpacked"), Bytes(f.Payload.Length, c), (long)f.Payload.Length, null, Certainty.Confirmed);
        data.Add(T("Startzustand", "Start state"), Bytes(f.StateSize, c), (long)f.StateSize, "payload 0x00", Certainty.Confirmed,
            T("Folge von Python-2-Pickles, jeweils mit 4 Byte Länge (Big Endian) davor.", "A sequence of Python 2 pickles, each preceded by a 4-byte length (big endian)."));
        data.Add(T("Befehlsdaten", "Order data"), Bytes(f.OrdersSize, c), (long)f.OrdersSize, "payload 0x04", Certainty.Confirmed,
            T("Pro Zug: u32 Zugnummer, u32 unbekannt, u32 Blockanzahl; pro Block u16 Größe, u32 Spieler-Slot, u32 Befehlsanzahl, Befehle.",
              "Per turn: u32 turn number, u32 unknown, u32 block count; per block u16 size, u32 player slot, u32 order count, orders."));

        var table = new ReportTable
        {
            Id = "pickles",
            Title = T("Blöcke des Startzustands", "Start state blocks"),
            Columns =
            [
                new(T("Nr.", "No."), "index"), new("Offset", "offset"), new(T("Größe (Byte)", "Size (bytes)"), "length"),
                new(T("Inhalt", "Content"), "content"), new(T("Bedeutung", "Meaning"), "meaning"),
            ],
        };
        foreach (var b in f.StateBlocks)
        {
            table.Rows.Add([(long)b.Index, $"0x{b.Offset:X}", (long)b.Length,
                b.Error ?? ValueFormatter.Compact(b.Root, c, 80),
                b.Index < BlockMeaning.Length ? BlockMeaning[b.Index].Text : T("unbekannt", "unknown")]);
        }
        data.Tables.Add(table);
    }

    private static string Integrity(ReplayFile f) => f.Warnings.Count == 0
        ? T("in Ordnung", "OK")
        : T($"{f.Warnings.Count} Hinweis(e), siehe Übersicht", $"{f.Warnings.Count} note(s), see overview");

    private static string Check(bool ok) => ok ? " ✓" : T(" ✗ (weicht ab)", " ✗ (differs)");

    private static string Bytes(long n, CultureInfo c) => $"{n.ToString("#,0", c)} {T("Byte", n == 1 ? "byte" : "bytes")}";

    private static string Stamp(uint unix, CultureInfo c)
    {
        if (unix is < 946684800 or > 4102444800) return unix.ToString(c);
        var t = DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime();
        return $"{t.ToString("g", c)} ({unix.ToString(CultureInfo.InvariantCulture)})";
    }

    // ------------------------------------------------------------------ helpers

    private static ReportSection Section(ReplayReport r, string id, string title, ReportTab tab, string? description = null)
    {
        var s = new ReportSection { Id = id, Title = title, Tab = tab, Description = description };
        r.Sections.Add(s);
        return s;
    }

    private static void Field(ReportSection s, PyDict source, string key, FieldDef def, CultureInfo c, string? prefix = null)
    {
        if (!source.TryGetValue(key, out var v)) return;
        var (display, raw) = ValueFormatter.Format(v, def.Kind, c);
        s.Add(def.Label.Text, display, raw, prefix is null ? key : $"{prefix}.{key}", def.Certainty, def.Description?.Text);
    }

    /// <summary>All entries of a dict: catalogued ones with their label, the rest under their raw name.</summary>
    private static void FieldsFrom(ReportSection s, PyDict source, IReadOnlyDictionary<string, FieldDef> catalog, CultureInfo c,
        string prefix, IReadOnlyCollection<string>? skip = null)
    {
        foreach (var key in catalog.Keys)
        {
            if (skip?.Contains(key) == true) continue;
            Field(s, source, key, catalog[key], c, prefix);
        }
        foreach (var kv in source)
        {
            if (kv.Key is not string key || catalog.ContainsKey(key) || skip?.Contains(key) == true) continue;
            if (PyGraph.IsContainer(kv.Value) && kv.Value is not PyObject && ValueFormatter.Compact(kv.Value, c).Length > 120) continue;
            Field(s, source, key, new FieldDef(LText.Same(key),
                ("Ohne Bezeichnung: Name aus der Datei, Bedeutung noch nicht geprüft.", "No label yet: name from the file, meaning not checked."),
                Certainty.Unknown), c, prefix);
        }
    }
}
