using System.Globalization;
using System.Text;
using RuseReplay.Cli;
using RuseReplay.Core.Discovery;
using RuseReplay.Core.Export;
using RuseReplay.Core.Format;
using RuseReplay.Core.Localization;
using RuseReplay.Core.Report;
using RuseReplay.Core.Settings;
using static RuseReplay.Core.Localization.Loc;

Console.OutputEncoding = new UTF8Encoding(false);
return new Cli(args).Run();

namespace RuseReplay.Cli
{
    /// <summary>
    /// The ruse-replay command line tool. Speaks German or English: --lang, then the RUSE_REPLAY_LANG
    /// environment variable, then the Windows display language.
    /// </summary>
    internal sealed class Cli(string[] args)
    {
        private const int Ok = 0, Usage = 1, ReadError = 2, NotFound = 3;
        private const string LanguageVariable = "RUSE_REPLAY_LANG";

        private static CultureInfo Culture => Loc.Culture;

        private static readonly Dictionary<string, ReportTab> Tabs = new(StringComparer.OrdinalIgnoreCase)
        {
            ["uebersicht"] = ReportTab.Overview, ["übersicht"] = ReportTab.Overview, ["overview"] = ReportTab.Overview,
            ["spieler"] = ReportTab.Players, ["players"] = ReportTab.Players,
            ["regeln"] = ReportTab.Rules, ["spielregeln"] = ReportTab.Rules, ["rules"] = ReportTab.Rules,
            ["karte"] = ReportTab.Map, ["map"] = ReportTab.Map,
            ["befehle"] = ReportTab.Orders, ["orders"] = ReportTab.Orders,
            ["datei"] = ReportTab.File, ["file"] = ReportTab.File,
        };

        private readonly List<string> _positional = [];
        private readonly Dictionary<string, List<string>> _options = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _flags = new(StringComparer.OrdinalIgnoreCase);

        private static string TabNames => T("uebersicht, spieler, regeln, karte, befehle, datei", "overview, players, rules, map, orders, file");

        public int Run()
        {
            if (!ChooseLanguage()) return Usage;
            if (!ParseArgs()) return Usage;
            if (_positional.Count == 0 || _flags.Contains("--help") || _flags.Contains("-h"))
            {
                PrintHelp();
                return _positional.Count == 0 && !_flags.Contains("--help") && !_flags.Contains("-h") ? Usage : Ok;
            }

            var command = _positional[0].ToLowerInvariant();
            try
            {
                return command switch
                {
                    "list" or "ls" => List(),
                    "folders" => Folders(),
                    "show" => Show(Arg(1)),
                    "orders" => Orders(Arg(1)),
                    "export" => Export(Arg(1)),
                    "copy" => Copy(Arg(1)),
                    "help" => Help(),
                    // Old form: ruse-replay <file> [--json x] [--xml y] [--csv z]
                    _ when File.Exists(_positional[0]) || _positional[0].EndsWith(ReplayFile.Extension, StringComparison.OrdinalIgnoreCase) => Legacy(),
                    _ => Fail(Usage, T($"Unbekannter Befehl „{_positional[0]}“. „ruse-replay help“ zeigt die Befehle.",
                                       $"Unknown command \u201c{_positional[0]}\u201d. \u201cruse-replay help\u201d lists the commands.")),
                };
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return Fail(ReadError, e.Message);
            }
        }

        /// <summary>Sets the language before anything is printed, so even argument errors come out in it.</summary>
        private bool ChooseLanguage()
        {
            string? wanted = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] is "--lang" or "--language" or "--sprache" && i + 1 < args.Length) wanted = args[i + 1];
                else if (args[i].StartsWith("--lang=", StringComparison.OrdinalIgnoreCase)) wanted = args[i][7..];
            }
            if (wanted is not null)
            {
                if (TryParse(wanted, out var language))
                {
                    Language = language;
                    return true;
                }
                Console.Error.WriteLine($"Unbekannte Sprache „{wanted}“ / unknown language \u201c{wanted}\u201d: de, en");
                return false;
            }
            if (TryParse(Environment.GetEnvironmentVariable(LanguageVariable), out var fromEnv)) Language = fromEnv;
            return true;
        }

        // ================================================================== commands

        private int List()
        {
            var replays = ReplayLocator.FindAll(SearchFolders());
            if (replays.Count == 0)
                return Fail(NotFound, T("Keine Replays gefunden. Mit --folder <ordner> lässt sich ein weiterer Ordner durchsuchen.",
                                        "No replays found. Use --folder <folder> to search another folder."));

            bool withPlayers = !_flags.Contains("--fast");
            string what0 = withPlayers ? T("Partie", "Match") : T("Datei", "File");
            Console.WriteLine($"{T("Nr.", "No."),4}  {T("Datum", "Date"),-16}  {T("Größe", "Size"),8}  {what0}");
            for (int i = 0; i < replays.Count; i++)
            {
                var r = replays[i];
                string what = r.FileName;
                if (withPlayers)
                {
                    try
                    {
                        what = $"{ReportBuilder.Build(ReplayFile.Load(r.Path), Culture).Title}  ({r.FileName})";
                    }
                    catch (Exception e) when (e is IOException or InvalidDataException)
                    {
                        what = $"{r.FileName}  [{T("nicht lesbar", "unreadable")}: {e.Message}]";
                    }
                }
                Console.WriteLine($"{i + 1,4}  {r.Modified.ToString("g", Culture),-16}  {(r.Size / 1024.0).ToString("0.#", Culture) + " KB",8}  {what}");
            }
            Console.WriteLine();
            Console.WriteLine(T("Nummer oder „latest“ statt eines Pfads verwenden, z. B.: ruse-replay show 1",
                                "Use a number or \u201clatest\u201d instead of a path, e.g.: ruse-replay show 1"));
            return Ok;
        }

        private int Folders()
        {
            var folders = SearchFolders();
            if (folders.Count == 0) return Fail(NotFound, T("Kein Steam-Ordner von R.U.S.E. gefunden.", "No R.U.S.E. Steam folder found."));
            foreach (var f in folders)
                Console.WriteLine($"{f.Label,-24}  {f.Path}  ({Count(ReplayLocator.FindReplays(f.Path).Count)})");
            return Ok;
        }

        private int Show(string? which)
        {
            var report = Load(which, out int code);
            if (report is null) return code;

            if (Option("--tab") is { } tabName)
            {
                if (!Tabs.TryGetValue(tabName, out var tab))
                    return Fail(Usage, T($"Unbekannter Bereich „{tabName}“. Möglich: {TabNames}.", $"Unknown tab \u201c{tabName}\u201d. Possible: {TabNames}."));
                report = OnlyTab(report, tab);
            }
            Console.Write(_flags.Contains("--tsv")
                ? TextExporter.ToTabSeparated(report, Culture)
                : TextExporter.ToReadableText(report, Culture));
            return Ok;
        }

        private int Orders(string? which)
        {
            var report = Load(which, out int code);
            if (report is null) return code;
            var table = report.Sections.SelectMany(s => s.Tables).First(t => t.Id == "orders");
            if (_flags.Contains("--csv"))
                CsvExporter.WriteTable(table, Console.Out, Culture);
            else
                Console.Write(TextExporter.ToReadableText(OnlyTab(report, ReportTab.Orders), Culture));
            return Ok;
        }

        private int Export(string? which)
        {
            var format = (Option("--format") ?? Option("-f"))?.ToLowerInvariant();
            if (format is null)
                return Fail(Usage, T("Bitte ein Format angeben: --format json|xml|csv|txt", "Please give a format: --format json|xml|csv|txt"));
            if (format is not ("json" or "xml" or "csv" or "txt" or "text" or "tsv"))
                return Fail(Usage, T($"Unbekanntes Format „{format}“. Möglich: json, xml, csv, txt, tsv.", $"Unknown format \u201c{format}\u201d. Possible: json, xml, csv, txt, tsv."));
            if (format == "text") format = "txt";

            var targets = ResolveMany(which, out int code);
            if (targets is null) return code;

            var outOption = Option("--out") ?? Option("-o");
            bool many = targets.Count > 1 || (which is not null && Directory.Exists(which)) || which is "all" or "alle";
            bool toStdout = !many && (outOption is null or "-") && format != "csv";

            if (toStdout)
            {
                var report = ReportBuilder.Build(ReplayFile.Load(targets[0]), Culture);
                using var stdout = Console.OpenStandardOutput();
                WriteFormat(report, format, stdout);
                return Ok;
            }

            string outDir;
            string? singleFile = null;
            if (many)
            {
                outDir = outOption is null or "-" ? Directory.GetCurrentDirectory() : outOption;
                Directory.CreateDirectory(outDir);
            }
            else if (outOption is null || Directory.Exists(outOption))
            {
                outDir = outOption ?? Directory.GetCurrentDirectory();
            }
            else
            {
                singleFile = Path.GetFullPath(outOption);
                outDir = Path.GetDirectoryName(singleFile)!;
                Directory.CreateDirectory(outDir);
            }

            int failed = 0;
            foreach (var path in targets)
            {
                try
                {
                    var report = ReportBuilder.Build(ReplayFile.Load(path), Culture);
                    var file = singleFile ?? Path.Combine(outDir, Path.GetFileNameWithoutExtension(path) + "." + format);
                    if (format == "csv")
                    {
                        foreach (var written in CsvExporter.WriteFiles(report, file, Culture)) Written(written);
                    }
                    else
                    {
                        using (var fs = File.Create(file)) WriteFormat(report, format, fs);
                        Written(file);
                    }
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    failed++;
                    Console.Error.WriteLine($"{T("Fehler bei", "Error in")} {path}: {e.Message}");
                }
            }
            return failed == 0 ? Ok : ReadError;
        }

        private int Copy(string? which)
        {
            var report = Load(which, out int code);
            if (report is null) return code;
            var format = (Option("--format") ?? Option("-f") ?? "text").ToLowerInvariant();
            string text;
            switch (format)
            {
                case "text" or "tsv":
                    text = TextExporter.ToTabSeparated(report, Culture);
                    break;
                case "txt":
                    text = TextExporter.ToReadableText(report, Culture);
                    break;
                case "json":
                    text = JsonExporter.ToString(report, IncludeRaw);
                    break;
                case "xml":
                    using (var ms = new MemoryStream())
                    {
                        XmlExporter.Write(report, ms, IncludeRaw);
                        text = Encoding.UTF8.GetString(ms.ToArray());
                    }
                    break;
                default:
                    return Fail(Usage, T($"Unbekanntes Format „{format}“. Möglich: text, txt, json, xml.", $"Unknown format \u201c{format}\u201d. Possible: text, txt, json, xml."));
            }
            if (!ClipboardWriter.TrySetText(text, out var error))
                return Fail(ReadError, T("Zwischenablage nicht verfügbar: ", "Clipboard not available: ") + error);
            string chars = text.Length.ToString("#,0", Culture);
            Console.WriteLine(T($"{report.Title}: {format.ToUpperInvariant()} in der Zwischenablage ({chars} Zeichen).",
                                $"{report.Title}: {format.ToUpperInvariant()} copied to the clipboard ({chars} characters)."));
            return Ok;
        }

        private int Help()
        {
            PrintHelp();
            return Ok;
        }

        private int Legacy()
        {
            var report = Load(_positional[0], out int code);
            if (report is null) return code;
            Console.Write(TextExporter.ToReadableText(report, Culture));
            if (Option("--json") is { } json) { using (var fs = File.Create(json)) JsonExporter.Write(report, fs, IncludeRaw); Written(json); }
            if (Option("--xml") is { } xml) { using (var fs = File.Create(xml)) XmlExporter.Write(report, fs, IncludeRaw); Written(xml); }
            if (Option("--csv") is { } csv) foreach (var f in CsvExporter.WriteFiles(report, csv, Culture)) Written(f);
            return Ok;
        }

        // ================================================================== helpers

        private bool IncludeRaw => !_flags.Contains("--no-raw");

        private static void Written(string path) => Console.Error.WriteLine($"{T("geschrieben", "written")}: {path}");

        private void WriteFormat(ReplayReport report, string format, Stream output)
        {
            switch (format)
            {
                case "json":
                    JsonExporter.Write(report, output, IncludeRaw);
                    break;
                case "xml":
                    XmlExporter.Write(report, output, IncludeRaw);
                    break;
                case "tsv":
                    WriteText(output, TextExporter.ToTabSeparated(report, Culture));
                    break;
                case "csv":
                    using (var w = new StreamWriter(output, new UTF8Encoding(false), leaveOpen: true)) CsvExporter.WriteFields(report, w, Culture);
                    break;
                default:
                    WriteText(output, TextExporter.ToReadableText(report, Culture));
                    break;
            }
        }

        private static void WriteText(Stream output, string text)
        {
            var bytes = new UTF8Encoding(false).GetBytes(text);
            output.Write(bytes);
        }

        private static ReplayReport OnlyTab(ReplayReport report, ReportTab tab)
        {
            var copy = new ReplayReport
            {
                File = report.File, FileName = report.FileName, FilePath = report.FilePath, FileTime = report.FileTime,
                Title = report.Title, Subtitle = report.Subtitle, Language = report.Language,
            };
            copy.Sections.AddRange(report.SectionsOn(tab));
            return copy;
        }

        private List<ReplayFolder> SearchFolders()
        {
            var folders = ReplayLocator.AutomaticFolders();
            folders.AddRange(AppSettings.Load().ExtraFolders.Select(f => new ReplayFolder(f, T("Eigener Ordner (Viewer)", "Own folder (viewer)"), false)));
            if (_options.TryGetValue("--folder", out var extra))
                folders.AddRange(extra.Select(f => new ReplayFolder(Path.GetFullPath(f), "--folder", false)));
            return [.. folders.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase)];
        }

        /// <summary>A replay given as path, number from "list", or "latest".</summary>
        private string? Resolve(string? which, out int code)
        {
            code = Ok;
            if (which is null)
            {
                code = Fail(Usage, T("Welches Replay? Pfad, Nummer aus „ruse-replay list“ oder „latest“ angeben.",
                                     "Which replay? Give a path, a number from \u201cruse-replay list\u201d or \u201clatest\u201d."));
                return null;
            }
            if (File.Exists(which)) return Path.GetFullPath(which);

            int index = which.Equals("latest", StringComparison.OrdinalIgnoreCase) || which.Equals("neuestes", StringComparison.OrdinalIgnoreCase)
                ? 1
                : int.TryParse(which, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
            if (index <= 0)
            {
                code = Fail(NotFound, $"{T("Datei nicht gefunden", "File not found")}: {which}");
                return null;
            }
            var all = ReplayLocator.FindAll(SearchFolders());
            if (index > all.Count)
            {
                code = Fail(NotFound, all.Count == 0
                    ? T("Keine Replays gefunden.", "No replays found.")
                    : T($"Es gibt nur {Count(all.Count)}.", $"There {(all.Count == 1 ? "is" : "are")} only {Count(all.Count)}."));
                return null;
            }
            return all[index - 1].Path;
        }

        /// <summary>Like <see cref="Resolve"/>, plus a folder (all replays in it) or "all" (every replay found).</summary>
        private List<string>? ResolveMany(string? which, out int code)
        {
            code = Ok;
            if (which is not null && Directory.Exists(which))
            {
                var inFolder = ReplayLocator.FindAll([new ReplayFolder(Path.GetFullPath(which), "", false)]).Select(r => r.Path).ToList();
                if (inFolder.Count == 0) code = Fail(NotFound, T($"Keine Replays in {which}.", $"No replays in {which}."));
                return inFolder.Count == 0 ? null : inFolder;
            }
            if (which is "all" or "alle")
            {
                var all = ReplayLocator.FindAll(SearchFolders()).Select(r => r.Path).ToList();
                if (all.Count == 0) code = Fail(NotFound, T("Keine Replays gefunden.", "No replays found."));
                return all.Count == 0 ? null : all;
            }
            return Resolve(which, out code) is { } one ? [one] : null;
        }

        private ReplayReport? Load(string? which, out int code)
        {
            var path = Resolve(which, out code);
            return path is null ? null : ReportBuilder.Build(ReplayFile.Load(path), Culture);
        }

        private static string Count(int n) => n == 1 ? "1 Replay" : $"{n} Replays";

        private string? Arg(int i) => i < _positional.Count ? _positional[i] : null;

        private string? Option(string name) => _options.TryGetValue(name, out var v) ? v[^1] : null;

        private static readonly HashSet<string> ValueOptions = new(StringComparer.OrdinalIgnoreCase)
        {
            "--format", "-f", "--out", "-o", "--folder", "--tab", "--json", "--xml", "--lang", "--language", "--sprache",
        };

        private bool ParseArgs()
        {
            for (int i = 0; i < args.Length; i++)
            {
                var a = args[i];
                if (a.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase)) continue;
                bool isLegacyCsv = a.Equals("--csv", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && !args[i + 1].StartsWith('-')
                                   && _positional.Count > 0 && _positional[0] != "orders";
                if (ValueOptions.Contains(a) || isLegacyCsv)
                {
                    if (i + 1 >= args.Length)
                    {
                        Fail(Usage, T($"{a} braucht einen Wert.", $"{a} needs a value."));
                        return false;
                    }
                    if (!_options.TryGetValue(a, out var list)) _options[a] = list = [];
                    list.Add(args[++i]);
                }
                else if (a.StartsWith('-') && a.Length > 1 && !int.TryParse(a, out _))
                {
                    _flags.Add(a);
                }
                else
                {
                    _positional.Add(a);
                }
            }
            return true;
        }

        private static int Fail(int code, string message)
        {
            Console.Error.WriteLine(message);
            return code;
        }

        private static void PrintHelp()
        {
            Console.WriteLine(IsGerman
                ? """
                ruse-replay – liest R.U.S.E.-Replays (.ruserpl2) aus

                Befehle:
                  list    [--folder <ordner>] [--fast]        Gefundene Replays, neueste zuerst, mit Nummer
                  folders [--folder <ordner>]                 Durchsuchte Ordner
                  show    <replay> [--tab <bereich>] [--tsv]  Alle Angaben mit Bezeichnung
                  orders  <replay> [--csv]                    Nur die Befehlsliste
                  export  <replay|ordner|all> --format <json|xml|csv|txt|tsv> [--out <pfad>] [--no-raw]
                  copy    <replay> [--format <text|txt|json|xml>] [--no-raw]   In die Zwischenablage

                <replay>   Pfad zur Datei, Nummer aus „list“ (1 = neuestes) oder „latest“
                <bereich>  uebersicht, spieler, regeln, karte, befehle, datei
                --out      Datei, Ordner oder „-“ für die Standardausgabe. Ohne --out gehen json/xml/txt/tsv
                           eines einzelnen Replays auf die Standardausgabe; bei mehreren Replays ist --out ein Ordner.
                --folder   Zusätzlicher Ordner (mehrfach möglich). Ordner aus dem Viewer werden mit durchsucht.
                --no-raw   JSON/XML ohne den kompletten Pickle-Baum des Startzustands
                --fast     list ohne Spielernamen (öffnet die Dateien nicht)
                --lang     Sprache: de oder en. Ohne Angabe: Umgebungsvariable RUSE_REPLAY_LANG, sonst die Windows-Sprache.

                Steam-Ordner werden automatisch gefunden (Steam\userdata\<konto>\21970).

                Beispiele:
                  ruse-replay list
                  ruse-replay show latest --tab spieler
                  ruse-replay export 1 --format json --out partie.json
                  ruse-replay export all --format csv --out C:\Exporte
                  ruse-replay copy latest --format json
                  ruse-replay show latest --lang en

                Rückgabewerte: 0 ok, 1 falscher Aufruf, 2 Lesefehler, 3 nichts gefunden
                """
                : """
                ruse-replay – reads R.U.S.E. replays (.ruserpl2)

                Commands:
                  list    [--folder <folder>] [--fast]        Replays found, newest first, numbered
                  folders [--folder <folder>]                 Folders that are searched
                  show    <replay> [--tab <tab>] [--tsv]      Every value with its label
                  orders  <replay> [--csv]                    Only the order list
                  export  <replay|folder|all> --format <json|xml|csv|txt|tsv> [--out <path>] [--no-raw]
                  copy    <replay> [--format <text|txt|json|xml>] [--no-raw]   To the clipboard

                <replay>   Path to the file, number from "list" (1 = newest) or "latest"
                <tab>      overview, players, rules, map, orders, file
                --out      File, folder or "-" for standard output. Without --out, json/xml/txt/tsv of a single
                           replay go to standard output; with several replays --out is a folder.
                --folder   Another folder to search (can be repeated). Folders added in the viewer are searched too.
                --no-raw   JSON/XML without the full pickle tree of the start state
                --fast     list without player names (does not open the files)
                --lang     Language: de or en. Default: the RUSE_REPLAY_LANG environment variable, else the Windows language.

                Steam folders are found automatically (Steam\userdata\<account>\21970).

                Examples:
                  ruse-replay list
                  ruse-replay show latest --tab players
                  ruse-replay export 1 --format json --out match.json
                  ruse-replay export all --format csv --out C:\Exports
                  ruse-replay copy latest --format json
                  ruse-replay show latest --lang de

                Exit codes: 0 ok, 1 wrong usage, 2 read error, 3 nothing found
                """);
        }
    }
}
