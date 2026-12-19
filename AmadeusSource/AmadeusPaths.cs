namespace AmadeusStandalone;

/// <summary>
/// Finds the Amadeus home folder (the one that holds amadeus_sprites, e.g. D:\AmadeusClaude) and keeps
/// her memories in one shared amadeus_data folder there, so every build (dotnet run, Release, publish)
/// talks to the same Kurisu.
/// </summary>
public static class AmadeusPaths
{
    public const string SpritesFolderName = "amadeus_sprites";
    public const string DataFolderName = "amadeus_data";

    /// <summary>
    /// The folder Amadeus.exe is in. Usually the same as AppContext.BaseDirectory, but the one-file Amadeus.exe
    /// runs from a copy of its files that it unpacks into Temp, and her memories are never in there.
    /// </summary>
    public static string AppFolder
    {
        get
        {
            string? exe = Environment.ProcessPath;
            // Started as "dotnet Amadeus.dll": the process is dotnet itself, so its folder says nothing about her
            bool isDotnetHost = string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(exe) && !isDotnetHost && Path.GetDirectoryName(exe) is { Length: > 0 } folder)
                return folder;
            return AppContext.BaseDirectory;
        }
    }

    /// <summary>The nearest folder above the app (or the current directory) that contains amadeus_sprites.</summary>
    public static string? FindHome()
    {
        foreach (string start in new[] { AppFolder, AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, SpritesFolderName)))
                    return dir.FullName;
            }
        }
        return null;
    }

    /// <summary>
    /// Returns the data folder to use. Without a home folder this is amadeus_data next to the app, as before.
    /// The first time the shared folder is used, the most recently used existing amadeus_data is copied into it
    /// (the old folder stays as a backup).
    /// </summary>
    public static string ResolveDataDir(Action<string>? log = null)
    {
        string nextToApp = Path.Combine(AppFolder, DataFolderName);
        string? home = FindHome();
        if (home is null) return nextToApp;

        string shared = Path.Combine(home, DataFolderName);
        if (Directory.Exists(shared)) return shared;

        string? source = FindMostRecentDataDir(home, nextToApp, exclude: shared);
        if (source is not null)
        {
            Directory.CreateDirectory(shared);
            foreach (string file in Directory.EnumerateFiles(source))
                File.Copy(file, Path.Combine(shared, Path.GetFileName(file)), overwrite: false);

            log?.Invoke($"Her memories now live in {shared} (copied from {source}; the old folder was kept as a backup).");
        }

        return shared;
    }

    private static string? FindMostRecentDataDir(string home, string nextToApp, string exclude)
    {
        var candidates = new List<string>();
        if (Directory.Exists(nextToApp)) candidates.Add(nextToApp);

        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 7,
                IgnoreInaccessible = true
            };
            candidates.AddRange(Directory.EnumerateDirectories(home, DataFolderName, options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Searching is best effort
        }

        return candidates
            .Where(d => !string.Equals(Path.GetFullPath(d), Path.GetFullPath(exclude), StringComparison.OrdinalIgnoreCase))
            .Where(d => Directory.EnumerateFiles(d).Any())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(LastUsedUtc)
            .FirstOrDefault();
    }

    // The conversation file changes on every exchange, so it says best which copy she was last used from
    private static DateTime LastUsedUtc(string dataDir)
    {
        string session = Path.Combine(dataDir, "session_history.json");
        if (File.Exists(session)) return File.GetLastWriteTimeUtc(session);
        return Directory.EnumerateFiles(dataDir).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
    }
}
