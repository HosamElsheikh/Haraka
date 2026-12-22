namespace Haraka;

/// <summary>
/// The shared folder as you type or paste it: a path (C:\…, \\server\share, file://…, %OneDrive%\…) or the web address of
/// a folder in your own OneDrive for work, which is turned into the same folder on this PC. Nothing goes online: OneDrive
/// notes in the registry which address each of its folders has.
/// </summary>
public static class FolderLink
{
    /// <summary>The folder on this PC, or null and why not. Haraka's own folder inside it is added.</summary>
    public static string? Resolve(string text, IEnumerable<(string Url, string Path)> libraries, out string problem)
    {
        problem = "";
        text = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"').Trim());
        string? folder = null;
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            folder = FromWeb(uri!, libraries);
            if (folder is null)
            {
                problem = L.T("This link can't be matched to a folder on this PC. Paste the folder's path from File Explorer instead (right-click the folder, Copy as path).");
                return null;
            }
        }
        else
        {
            if (uri is { IsFile: true }) text = uri.LocalPath;
            try { if (Path.IsPathFullyQualified(text)) folder = Path.GetFullPath(text); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { }
            if (folder is null)
            {
                problem = L.T("Type the whole path, like C:\\Users\\me\\OneDrive, or paste the folder's OneDrive link.");
                return null;
            }
        }
        folder = Path.TrimEndingDirectorySeparator(folder);
        return string.Equals(Path.GetFileName(folder), "Haraka", StringComparison.OrdinalIgnoreCase) ? folder : Path.Combine(folder, "Haraka");
    }

    static string? FromWeb(Uri uri, IEnumerable<(string Url, string Path)> libraries)
    {
        // The browser's address keeps the folder in ?id=/personal/me/Documents/…; "/:f:/r/…" is a direct link. Other
        // sharing links ("/:f:/g/…", 1drv.ms) hold only a code, which only Microsoft can look up.
        string path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (path.StartsWith("/:f:/r/", StringComparison.OrdinalIgnoreCase)) path = path["/:f:/r".Length..];
        foreach (var part in uri.Query.TrimStart('?').Split('&'))
            if (part.StartsWith("id=", StringComparison.OrdinalIgnoreCase)) path = Uri.UnescapeDataString(part[3..].Replace('+', ' '));

        foreach (var (url, local) in libraries.OrderByDescending(l => l.Url.Length))
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var library) || !string.Equals(library.Host, uri.Host, StringComparison.OrdinalIgnoreCase)) continue;
            string root = Uri.UnescapeDataString(library.AbsolutePath).TrimEnd('/') + "/";
            if (!(path.TrimEnd('/') + "/").StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            string inside = path.Length > root.Length ? path[root.Length..].Trim('/').Replace('/', Path.DirectorySeparatorChar) : "";
            string home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(local));
            string full = Path.GetFullPath(Path.Combine(home, inside));
            if (full == home || full.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return full;   // never outside it
        }
        return null;
    }

    /// <summary>
    /// Your own OneDrive libraries: web address and folder on this PC. Not the folders others shared with you: for those
    /// OneDrive notes only the address of the whole library, not of the folder you have.
    /// </summary>
    public static List<(string Url, string Path)> Libraries()
    {
        var found = new List<(string, string)>();
        try
        {
            using var root = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\SyncEngines\Providers\OneDrive");
            foreach (var name in root?.GetSubKeyNames() ?? [])
            {
                using var key = root!.OpenSubKey(name);
                if (key?.GetValue("LibraryType") is "mysite" or "personal" && key!.GetValue("UrlNamespace") is string url && key.GetValue("MountPoint") is string path)
                    found.Add((url, path));
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return found.Distinct().ToList();
    }
}
