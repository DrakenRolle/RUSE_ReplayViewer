using RuseReplay.Core.Format;
using RuseReplay.Core.Localization;

namespace RuseReplay.Core.Report;

/// <summary>How a value is turned into text.</summary>
public enum ValueKind
{
    Auto,
    YesNo,
    Seconds,
    Degrees,
    Enum,
    Vector,
    Text,
}

/// <summary>The label, explanation and format for one field name used by the game.</summary>
public sealed record FieldDef(LText Label, LText? Description = null, Certainty Certainty = Certainty.Likely, ValueKind Kind = ValueKind.Auto);

/// <summary>
/// Labels for the game's own field names. A field the catalog does not know is still shown, under
/// its raw name and marked as unknown, so nothing in the file is hidden.
/// </summary>
public static class FieldCatalog
{
    /// <summary>Game rules, both the running ones (front.game_rules) and the lobby ones (leveldesign.launcheffetmap).</summary>
    public static readonly IReadOnlyDictionary<string, FieldDef> Rules = new Dictionary<string, FieldDef>
    {
        ["total_time"] = new(("Zeitlimit", "Time limit"), ("Spieldauer bis zum Ende nach Zeit.", "Game length until the game ends on time."), Kind: ValueKind.Seconds),
        ["game_time"] = new(("Zeitlimit (Lobby)", "Time limit (lobby)"), ("Eingestellte Spieldauer.", "Game length set in the lobby."), Kind: ValueKind.Seconds),
        ["GameTimeMode"] = new(("Zeitmodus", "Time mode"), ("Art der Zeitbegrenzung. Die Bedeutung der Zahl ist unbekannt.", "Kind of time limit. What the number means is unknown."), Certainty.Unknown, ValueKind.Enum),
        ["game_time_mode"] = new(("Zeitmodus (Lobby)", "Time mode (lobby)"), ("Art der Zeitbegrenzung. Die Bedeutung der Zahl ist unbekannt.", "Kind of time limit. What the number means is unknown."), Certainty.Unknown, ValueKind.Enum),
        ["fow"] = new(("Nebel des Krieges", "Fog of war"), ("1 = an (vermutlich), 0 = aus.", "1 = on (probably), 0 = off.")),
        ["use_score"] = new(("Punktewertung aktiv", "Score enabled"), Kind: ValueKind.YesNo),
        ["max_score"] = new(("Punktelimit", "Score limit"), ("Punktzahl für den Sieg, 0 = kein Limit.", "Score needed to win, 0 = no limit.")),
        ["max_score_victory"] = new(("Sieg bei Punktelimit", "Win at score limit"), Kind: ValueKind.YesNo),
        ["min_score"] = new(("Mindestpunktzahl", "Minimum score")),
        ["min_score_defeat"] = new(("Niederlage bei Mindestpunktzahl", "Defeat at minimum score"), Kind: ValueKind.YesNo),
        ["score_ignore_capture"] = new(("Eroberungen zählen nicht für Punkte", "Captures do not count for score"), Kind: ValueKind.YesNo),
        ["DisableCapture"] = new(("Eroberung von Gebäuden aus", "Building capture off"), Kind: ValueKind.YesNo),
        ["disable_capture"] = new(("Eroberung von Gebäuden aus (Lobby)", "Building capture off (lobby)"), Kind: ValueKind.YesNo),
        ["DisableBazooka"] = new(("Bazookas aus", "Bazookas off"), Kind: ValueKind.YesNo),
        ["disable_bazooka"] = new(("Bazookas aus (Lobby)", "Bazookas off (lobby)"), Kind: ValueKind.YesNo),
        ["construction_necessite_hq"] = new(("Bauen erfordert HQ", "Building requires HQ"), Kind: ValueKind.YesNo),
        ["ConstructionNecessiteHQ"] = new(("Bauen erfordert HQ (Lobby)", "Building requires HQ (lobby)"), Kind: ValueKind.YesNo),
        ["DefaitePerteArmy"] = new(("Niederlage bei Verlust der Armee", "Defeat when the army is lost"), Kind: ValueKind.YesNo),
        ["defaite_perte_Army"] = new(("Niederlage bei Verlust der Armee (Lobby)", "Defeat when the army is lost (lobby)"), Kind: ValueKind.YesNo),
        ["PopCap"] = new(("Einheitenlimit (Einstellung)", "Unit limit (setting)"), ("Stufe des Einheitenlimits. Die Bedeutung der Zahl ist unbekannt.", "Unit limit level. What the number means is unknown."), Certainty.Unknown, ValueKind.Enum),
        ["pop_cap"] = new(("Einheitenlimit (Lobby)", "Unit limit (lobby)"), ("Stufe des Einheitenlimits. Die Bedeutung der Zahl ist unbekannt.", "Unit limit level. What the number means is unknown."), Certainty.Unknown, ValueKind.Enum),
        ["IndexGameType"] = new(("Spieltyp-Index", "Game type index"), Certainty: Certainty.Unknown),
        ["game_type"] = new(("Spieltyp (Lobby)", "Game type (lobby)"), Certainty: Certainty.Unknown, Kind: ValueKind.Enum),
        ["is_map_multi"] = new(("Mehrspielerkarte", "Multiplayer map"), Kind: ValueKind.YesNo),
        ["mode_fixed_seed"] = new(("Fester Zufallswert", "Fixed random seed"), Kind: ValueKind.YesNo),
        ["teleport_camera_HQ"] = new(("Kamera startet am HQ", "Camera starts at HQ"), Kind: ValueKind.YesNo),
        ["TeleportCameraHQ"] = new(("Kamera startet am HQ (Lobby)", "Camera starts at HQ (lobby)"), Kind: ValueKind.YesNo),
        ["altitude_camera"] = new(("Startkamera: Höhe", "Start camera: altitude")),
        ["AltitudeCamera"] = new(("Startkamera: Höhe (Lobby)", "Start camera: altitude (lobby)")),
        ["azimut_camera"] = new(("Startkamera: Azimut", "Start camera: azimuth")),
        ["AzimutCamera"] = new(("Startkamera: Azimut (Lobby)", "Start camera: azimuth (lobby)")),
        ["site_camera"] = new(("Startkamera: Neigung", "Start camera: pitch")),
        ["SiteCamera"] = new(("Startkamera: Neigung (Lobby)", "Start camera: pitch (lobby)")),
        ["duree_camera"] = new(("Startkamera: Dauer", "Start camera: duration")),
        ["DureeCamera"] = new(("Startkamera: Dauer (Lobby)", "Start camera: duration (lobby)")),
        ["disable_unable_to_hide"] = new(("„Kann sich nicht verstecken“ aus", "“Unable to hide” off"), Certainty: Certainty.Unknown, Kind: ValueKind.YesNo),
        ["is_test_standard"] = new(("Interner Testmodus", "Internal test mode"), Kind: ValueKind.YesNo),
        ["GameStarted"] = new(("Spiel gestartet (Startzustand)", "Game started (start state)"), ("Zustand zum Zeitpunkt der Aufnahme, nicht am Ende.", "State when recording began, not at the end."), Kind: ValueKind.YesNo),
        ["GameFinished"] = new(("Spiel beendet (Startzustand)", "Game finished (start state)"), ("Zustand zum Zeitpunkt der Aufnahme, nicht am Ende.", "State when recording began, not at the end."), Kind: ValueKind.YesNo),
        ["GameTime"] = new(("Spielzeit (Startzustand)", "Game time (start state)"), Kind: ValueKind.Seconds),
        ["_GameRulesMulti__tab_time_left_alert_messages"] = new(("Restzeit-Warnungen", "Time-left warnings"), ("Paare aus Zeitpunkt und Meldung, Einheiten unbekannt.", "Pairs of time and message; units unknown."), Certainty.Unknown),
        ["_GameRulesSkirmish__dico_time_victory_acknow"] = new(("Zeitpunkte für Siegmeldungen (s)", "Times of leader announcements (s)"), ("Spielsekunden, zu denen der Führende angesagt wird.", "Game seconds at which the leader is announced.")),
    };

    /// <summary>player_config_online_data: the lobby data of a player slot.</summary>
    public static readonly IReadOnlyDictionary<string, FieldDef> OnlineData = new Dictionary<string, FieldDef>
    {
        ["name"] = new(("Name", "Name"), Certainty: Certainty.Confirmed, Kind: ValueKind.Text),
        ["index"] = new(("Slot", "Slot"), ("Platz in der Lobby, ab 0.", "Lobby slot, counted from 0."), Certainty.Confirmed),
        ["ia_difficulty"] = new(("KI-Schwierigkeit", "AI difficulty"), ("Nur bei KI-Spielern. Die Zuordnung der Zahlen zu den Stufen ist unbekannt.", "AI players only. Which number is which level is unknown.")),
        ["ia_profile"] = new(("KI-Profil", "AI profile"), ("Nur bei KI-Spielern.", "AI players only."), Certainty.Unknown),
        ["niveau_ia"] = new(("KI-Stufe (niveau_ia)", "AI level (niveau_ia)"), Certainty: Certainty.Unknown, Kind: ValueKind.Enum),
        ["ranked_elo"] = new(("Ranglisten-Elo", "Ranked Elo"), ("-1 = kein gewertetes Spiel.", "-1 = not a ranked game.")),
        ["ranked_xp"] = new(("Ranglisten-XP", "Ranked XP"), ("-1 = kein gewertetes Spiel.", "-1 = not a ranked game.")),
        ["level_base"] = new(("Stufe (Basis)", "Level (base)"), Certainty: Certainty.Unknown),
        ["victoire_total"] = new(("Siege gesamt", "Total wins")),
        ["victoire_majeur"] = new(("Große Siege", "Major wins")),
        ["victoire_mineur"] = new(("Knappe Siege", "Minor wins")),
        ["win_streak"] = new(("Siegesserie", "Win streak")),
        ["game_id_for_xp"] = new(("Spiel-ID für XP", "Game ID for XP"), Certainty: Certainty.Unknown),
        ["disconnect_from_game"] = new(("Verbindung getrennt", "Disconnected"), Kind: ValueKind.YesNo),
        ["friend_for_system"] = new(("Freund (System)", "Friend (system)"), Certainty: Certainty.Unknown, Kind: ValueKind.YesNo),
        ["eug_virus"] = new(("eug_virus", "eug_virus"), ("Interner Merker, Bedeutung unbekannt.", "Internal flag, meaning unknown."), Certainty.Unknown, ValueKind.YesNo),
        ["avatar"] = new(("Avatar", "Avatar"), Kind: ValueKind.Text),
    };

    /// <summary>game.world.StartingPointInfo.</summary>
    public static readonly IReadOnlyDictionary<string, FieldDef> StartPoint = new Dictionary<string, FieldDef>
    {
        ["position"] = new(("Startposition (X / Y / Z)", "Start position (X / Y / Z)"), ("Weltkoordinaten des Startpunkts.", "World coordinates of the start point."), Kind: ValueKind.Vector),
        ["position_camera"] = new(("Kamera-Startpunkt (X / Y / Z)", "Camera start point (X / Y / Z)"), Kind: ValueKind.Vector),
        ["azimut"] = new(("Kamera-Azimut", "Camera azimuth"), Kind: ValueKind.Degrees),
        ["site"] = new(("Kamera-Neigung", "Camera pitch"), Kind: ValueKind.Degrees),
        ["warmup_cam_path"] = new(("Intro-Kamerafahrt", "Intro camera path"), Kind: ValueKind.Text),
        ["priority"] = new(("Priorität", "Priority"), Certainty: Certainty.Unknown),
    };
}
