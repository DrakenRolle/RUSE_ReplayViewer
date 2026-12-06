using RuseReplay.Core.Localization;
using Microsoft.Win32;
using RuseReplay.Core.Format;

namespace RuseReplay.Core.Discovery;

/// <summary>A folder that is searched for replays, and why.</summary>
public sealed record ReplayFolder(string Path, string Label, bool IsAutomatic);

/// <summary>A replay file found on disk.</summary>
public sealed record ReplayLocation(string Path, string Source, DateTime Modified, long Size)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>Finds R.U.S.E. replays. Steam keeps them in Steam\userdata\&lt;account&gt;\21970\local.</summary>
public static class ReplayLocator
{
    /// <summary>Steam app id of R.U.S.E.</summary>
    public const string AppId = "21970";

    public static IEnumerable<string> SteamRoots()
    {
        var candidates = new List<string?>();
        if (OperatingSystem.IsWindows())
        {
            candidates.Add(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string);
            candidates.Add(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string);
            candidates.Add(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath", null) as string);
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            candidates.Add(Path.Combine(home, ".steam", "steam"));
            candidates.Add(Path.Combine(home, ".local", "share", "Steam"));
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            string full;
            try
            {
                full = Path.GetFullPath(OperatingSystem.IsWindows() ? c.Replace('/', '\\') : c);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }
            if (Directory.Exists(full) && seen.Add(full)) yield return full;
        }
    }

    /// <summary>The R.U.S.E. folders of every Steam account on this PC.</summary>
    public static List<ReplayFolder> AutomaticFolders()
    {
        var result = new List<ReplayFolder>();
        foreach (var steam in SteamRoots())
        {
            var userdata = Path.Combine(steam, "userdata");
            if (!Directory.Exists(userdata)) continue;
            foreach (var account in SafeDirectories(userdata))
            {
                var game = Path.Combine(account, AppId);
                if (Directory.Exists(game))
                    result.Add(new ReplayFolder(game, $"{Loc.T("Steam-Konto", "Steam account")} {Path.GetFileName(account)}", true));
            }
        }
        return result;
    }

    /// <summary>All replays below a folder (subfolders included).</summary>
    public static List<string> FindReplays(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        try
        {
            return [.. Directory.EnumerateFiles(folder, "*" + ReplayFile.Extension, new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                MaxRecursionDepth = 6,
                MatchCasing = MatchCasing.CaseInsensitive,
            })];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Every replay in the given folders, newest first, each file once.</summary>
    public static List<ReplayLocation> FindAll(IEnumerable<ReplayFolder> folders)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<ReplayLocation>();
        foreach (var folder in folders)
        {
            foreach (var path in FindReplays(folder.Path))
            {
                if (!seen.Add(Path.GetFullPath(path))) continue;
                try
                {
                    var info = new FileInfo(path);
                    list.Add(new ReplayLocation(info.FullName, folder.Label, info.LastWriteTime, info.Length));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // The file went away while listing.
                }
            }
        }
        list.Sort((a, b) => b.Modified.CompareTo(a.Modified));
        return list;
    }

    private static IEnumerable<string> SafeDirectories(string path)
    {
        try
        {
            return Directory.GetDirectories(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
