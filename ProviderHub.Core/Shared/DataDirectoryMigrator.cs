namespace ProviderHub.Core.Shared;

/// <summary>
/// One-time filesystem repairs for the local data directory
/// (%APPDATA%\Fluent\ProviderHub). All app data lives ONLY here —
/// there is intentionally no second live location, so deleting
/// this folder is a full reset. Safe to call on every startup.
/// </summary>
public static class DataDirectoryMigrator
{
    /// <summary>
    /// Copies a pre-existing data tree from the old location(s) into
    /// <paramref name="newRoot"/> — %USERPROFILE%\Documents\ProviderHub first, then the
    /// old LocalAppData fallback. Files that already exist at the destination are left
    /// alone (no overwrite), and the legacy folders are never deleted, so an older build
    /// keeps working and nothing is lost if the copy is interrupted. Safe to call on
    /// every startup: after the first run there is nothing left to copy.
    /// </summary>
    public static void MigrateLegacyRoots(string newRoot)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(newRoot);
            string target = Path.GetFullPath(newRoot).TrimEnd(Path.DirectorySeparatorChar);

            foreach (string legacyRoot in Constants.GetLegacyDataRoots())
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(legacyRoot) || !Directory.Exists(legacyRoot)) continue;
                    string source = Path.GetFullPath(legacyRoot).TrimEnd(Path.DirectorySeparatorChar);
                    if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase)) continue;
                    CopyMissingFiles(source, target);
                }
                catch
                {
                    // One unreadable legacy folder must not stop the others.
                }
            }
        }
        catch
        {
            // Migration is best effort — the app starts with an empty (new) data root.
        }
    }

    private static void CopyMissingFiles(string sourceRoot, string targetRoot)
    {
        static bool IsShortcutOrReparse(string path) =>
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

        // IgnoreInaccessible: one unreadable legacy subfolder must not abort the copy.
        // AttributesToSkip.None: the default would silently skip Hidden/System files.
        EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.None,
            MatchCasing = MatchCasing.PlatformDefault,
        };

        foreach (string file in Directory.EnumerateFiles(sourceRoot, "*", options))
        {
            try
            {
                if (IsShortcutOrReparse(file)) continue;

                string relative = Path.GetRelativePath(sourceRoot, file);
                string destination = Path.Combine(targetRoot, relative);
                if (File.Exists(destination)) continue;

                string? folder = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                File.Copy(file, destination, overwrite: false);
            }
            catch (IOException)
            {
                // Locked / vanished file — continue with the rest.
            }
            catch (UnauthorizedAccessException)
            {
                // No read or write permission — continue with the rest.
            }
        }
    }

    /// <summary>
    /// Flattens a doubly-nested secrets layout (secrets/secrets/...) produced by
    /// an earlier build that passed the secrets folder where the data root was
    /// expected: moves files one level up and removes the now-empty inner folder.
    /// Safe to call on every startup.
    /// </summary>
    public static void FlattenNestedSecretsDir(string dataRoot)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            string outer = Path.Combine(dataRoot, Constants.SecretsFolderName);
            string inner = Path.Combine(outer, Constants.SecretsFolderName);
            if (!Directory.Exists(inner)) return;
            foreach (string file in Directory.GetFiles(inner, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(inner, file);
                string dest = Path.Combine(outer, relative);
                string? destDir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
                if (!File.Exists(dest)) File.Move(file, dest);
                else File.Delete(file);
            }
            foreach (string dir in Directory.GetDirectories(inner, "*", SearchOption.AllDirectories)
                         .OrderByDescending(d => d.Length))
            {
                try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
                catch { }
            }
            try { if (!Directory.EnumerateFileSystemEntries(inner).Any()) Directory.Delete(inner); }
            catch { }
        }
        catch
        {
            // Best effort — the worst case is the old nested files stay orphaned.
        }
    }
}
