using System.IO.Compression;
using System.Security.Cryptography;

namespace InvoiceLint.Rules;

/// <summary>
/// A KoSIT validator configuration on disk: <c>scenarios.xml</c> plus the XSD and XSLT
/// resources it refers to.
/// </summary>
public sealed class RulePack
{
    private const string ResourceName = "InvoiceLint.RulePack.zip";
    private const string ExpectedSha256 = "2530cd107c414511c5d0462ec10f886910395abfca820db82e83d70bf01221a8";
    private const string DefaultVersion = "xrechnung-3.0.2-2026-08-31";
    private const string ScenariosFile = "scenarios.xml";

    private static readonly Lazy<RulePack> Default = new(ExtractDefault, LazyThreadSafetyMode.ExecutionAndPublication);

    private RulePack(string rootDirectory, string version)
    {
        RootDirectory = rootDirectory;
        Version = version;
    }

    /// <summary>Absolute path of the directory that holds <c>scenarios.xml</c>.</summary>
    public string RootDirectory { get; }

    /// <summary>Identifies the rule set, e.g. <c>xrechnung-3.0.2-2026-08-31</c>.</summary>
    public string Version { get; }

    /// <summary>
    /// The rule pack embedded in this assembly, extracted once to a per-user cache folder and
    /// checked against the zip's file list on every process start. Safe to call from several
    /// threads and processes.
    /// </summary>
    public static RulePack LoadDefault() => Default.Value;

    /// <summary>Uses an already-extracted KoSIT configuration.</summary>
    /// <param name="path">Directory containing <c>scenarios.xml</c>.</param>
    /// <param name="version">Label for the rule set; defaults to the directory name.</param>
    public static RulePack FromDirectory(string path, string? version = null)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(Path.Combine(full, ScenariosFile)))
            throw new InvalidOperationException($"No {ScenariosFile} in '{full}'. Point to an extracted KoSIT validator configuration.");
        return new RulePack(full, version ?? new DirectoryInfo(full).Name);
    }

    /// <summary>
    /// Per-user cache folder: <c>%LOCALAPPDATA%\InvoiceLint\rules</c> on Windows,
    /// <c>~/.local/share/InvoiceLint/rules</c> on Linux. Never a folder shared between users.
    /// </summary>
    internal static string DefaultCacheRoot
    {
        get
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrEmpty(local)
                ? Path.Combine(Path.GetTempPath(), $"InvoiceLint-{Environment.UserName}", "rules")
                : Path.Combine(local, "InvoiceLint", "rules");
        }
    }

    internal static byte[] EmbeddedZip()
    {
        using var stream = typeof(RulePack).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    /// Makes sure <paramref name="cacheRoot"/>/&lt;sha256&gt; holds every file of the zip with the
    /// right size, re-extracting when anything is missing or changed (temp cleaners delete
    /// rarely-read files).
    /// </summary>
    internal static RulePack ExtractTo(byte[] zip, string cacheRoot)
    {
        var target = Path.Combine(cacheRoot, Convert.ToHexStringLower(SHA256.HashData(zip)));
        if (!IsComplete(zip, target))
        {
            TryDelete(target);
            ExtractAtomically(zip, target);
        }
        return FromDirectory(target, DefaultVersion);
    }

    private static RulePack ExtractDefault()
    {
        var bytes = EmbeddedZip();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (hash != ExpectedSha256)
            throw new InvalidOperationException($"Embedded rule pack hash {hash} does not match the pinned {ExpectedSha256}.");
        return ExtractTo(bytes, DefaultCacheRoot);
    }

    private static bool IsComplete(byte[] zip, string target)
    {
        if (!Directory.Exists(target))
            return false;
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        foreach (var entry in archive.Entries.Where(e => !e.FullName.EndsWith('/')))
        {
            var file = new FileInfo(Path.Combine(target, entry.FullName));
            if (!file.Exists || file.Length != entry.Length)
                return false;
        }
        return true;
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another process may be repairing it; the move below then sees a complete folder.
        }
    }

    // Extract next to the target, then rename: a reader never sees a half-written folder,
    // and a process that loses the race just discards its copy.
    private static void ExtractAtomically(byte[] zip, string target)
    {
        var staging = $"{target}.{Guid.NewGuid():N}.tmp";
        using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            archive.ExtractToDirectory(staging);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(staging, target);
        }
        catch (IOException) when (IsComplete(zip, target))
        {
            Directory.Delete(staging, recursive: true);
        }
    }
}
