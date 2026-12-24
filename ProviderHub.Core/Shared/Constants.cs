namespace ProviderHub.Core.Shared;

public static class Constants
{
    public const string AppDataFolderName = "ProviderHub";

    /// <summary>Vendor folder that groups this author's apps under Roaming AppData.</summary>
    public const string VendorFolderName = "Fluent";

    public const string SecretsFolderName = "secrets";
    public const string DatabaseFileName = "providerhub.db";
    public const string LogFolderName = "logs";

    private static readonly Lazy<string> ResolvedRoot = new(ResolveDataRoot, isThreadSafe: true);

    /// <summary>
    /// Data root, resolved once per process. Candidates, in order:
    ///   1. %APPDATA%\Fluent\ProviderHub        — the normal location
    ///   2. %USERPROFILE%\Documents\ProviderHub — where builds before the move kept it
    ///   3. %LOCALAPPDATA%\Fluent\ProviderHub   — last resort
    /// A candidate is accepted only after a probe file can be created in it. A folder that
    /// exists but rejects file creation makes SQLite answer "unable to open database file"
    /// and the UI then looks empty, exactly like data loss — so a writable folder wins over
    /// a fixed one. Deleting the chosen folder is still a full reset.
    /// </summary>
    public static string GetDataRoot() => ResolvedRoot.Value;

    private static string ResolveDataRoot()
    {
        // Explicit override (portable installs, tests, or a drive that is known to be
        // writable when the usual profile folders are not).
        string? overridden = Environment.GetEnvironmentVariable("PROVIDERHUB_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overridden)) return overridden.Trim();

        List<string> candidates = CandidateRoots();
        foreach (string candidate in candidates)
        {
            if (IsWritable(candidate)) return candidate;
        }
        return candidates[0];
    }

    private static List<string> CandidateRoots()
    {
        List<string> roots = new(3);
        AddCandidate(roots, Environment.SpecialFolder.ApplicationData, VendorFolderName, AppDataFolderName);
        AddCandidate(roots, Environment.SpecialFolder.MyDocuments, AppDataFolderName);
        AddCandidate(roots, Environment.SpecialFolder.LocalApplicationData, VendorFolderName, AppDataFolderName);
        return roots;
    }

    private static void AddCandidate(List<string> roots, Environment.SpecialFolder folder, params string[] parts)
    {
        try
        {
            string baseDir = Environment.GetFolderPath(folder);
            if (string.IsNullOrWhiteSpace(baseDir)) return;

            string full = baseDir;
            foreach (string part in parts) full = Path.Combine(full, part);
            if (!roots.Contains(full, StringComparer.OrdinalIgnoreCase)) roots.Add(full);
        }
        catch
        {
            // This special folder is unavailable on the machine — skip the candidate.
        }
    }

    private static bool IsWritable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, ".write-probe-" + Environment.ProcessId.ToString());
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Where earlier builds kept their data, most relevant first: Documents\ProviderHub
    /// (the layout used until the move to Roaming) and the bare LocalAppData fallback
    /// that was used when Documents was unavailable. Read only by the one-time migration.
    /// </summary>
    public static IReadOnlyList<string> GetLegacyDataRoots()
    {
        List<string> roots = new(2);
        try
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrWhiteSpace(docs)) roots.Add(Path.Combine(docs, AppDataFolderName));
        }
        catch
        {
            // No Documents folder — nothing to migrate from there.
        }
        try
        {
            roots.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppDataFolderName));
        }
        catch
        {
            // No LocalAppData either — nothing to migrate.
        }
        return roots;
    }

    public const string DefaultTestModel = "gpt-4o-mini";
    public const int DefaultTestTimeoutSeconds = 30;
    public const int DefaultMaxParallelTests = 10;
    public const int DefaultAutoLockSeconds = 300;
    public const int DefaultPageSize = 100;

    public const string FingerprintSecretSalt = "providerhub:v1:keysalt:";

    public const string CredMgrTargetPrefixCloudflareToken = "ProviderHub/CloudflareToken/";
    public const string CredMgrTargetPrefixWorkerSecret = "ProviderHub/WorkerSecret/";
}
