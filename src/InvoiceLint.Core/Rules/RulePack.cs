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
    /// The rule pack embedded in this assembly, extracted once to a cache folder under the
    /// temp directory. Safe to call from several threads and processes.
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

    private static RulePack ExtractDefault()
    {
        var bytes = ReadEmbeddedZip();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (hash != ExpectedSha256)
            throw new InvalidOperationException($"Embedded rule pack hash {hash} does not match the pinned {ExpectedSha256}.");

        var target = Path.Combine(Path.GetTempPath(), "InvoiceLint", "rules", hash);
        if (!File.Exists(Path.Combine(target, ScenariosFile)))
            ExtractAtomically(bytes, target);
        return FromDirectory(target, DefaultVersion);
    }

    private static byte[] ReadEmbeddedZip()
    {
        using var stream = typeof(RulePack).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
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
        catch (IOException) when (File.Exists(Path.Combine(target, ScenariosFile)))
        {
            Directory.Delete(staging, recursive: true);
        }
    }
}
