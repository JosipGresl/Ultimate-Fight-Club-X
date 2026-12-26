namespace Ultimate_Fight_Club_X.Services;

/// <summary>
/// Scans are health data, so copies must not stay on the phone. An opened scan has to be a file for a moment (the PDF
/// or photo viewer is another app), and the camera and the file picker leave a copy too. All of it is removed as soon
/// as it is not needed: when the person comes back to the app, signs out, or starts the app again.
/// </summary>
public static class ScanCache
{
    private static string Folder => Path.Combine(FileSystem.CacheDirectory, "scans");

    /// <summary>A path for the scan that is about to be opened. The one opened before it is removed.</summary>
    public static string NewFile(string name)
    {
        Clear();
        Directory.CreateDirectory(Folder);
        return Path.Combine(Folder, name);
    }

    public static void Clear()
    {
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // still open: the next time gets it
    }

    /// <summary>Removes the copy the camera or the picker made. A file outside the app's own cache is the person's and stays.</summary>
    public static void DeleteCopy(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var cache = Path.GetFullPath(FileSystem.CacheDirectory) + Path.DirectorySeparatorChar;
            if (Path.GetFullPath(path).StartsWith(cache, StringComparison.Ordinal) && File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
    }
}
