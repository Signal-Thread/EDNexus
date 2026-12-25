using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using Nexus.Core.Telemetry;

namespace Nexus.Core.Backup;

/// <summary>What happened to one game's keybinds in a backup run.</summary>
public enum KeybindBackupOutcome
{
    /// <summary>No keybind files were found for the game (not installed, or never rebound).</summary>
    NothingFound,

    /// <summary>The newest snapshot already holds exactly these files; nothing was written.</summary>
    Unchanged,

    /// <summary>A new snapshot was written.</summary>
    Saved,

    /// <summary>The backup failed; see <see cref="KeybindBackupResult.Error"/>.</summary>
    Failed,
}

/// <summary>The result of backing up one game's keybinds.</summary>
public sealed record KeybindBackupResult(
    string Game, KeybindBackupOutcome Outcome, int FileCount, string? SnapshotFolder, string? Error = null);

/// <summary>
/// Writes keybind files into dated snapshot folders: <c>&lt;backup&gt;\&lt;game&gt;\yyyy-MM-dd_HHmmss\...</c>. A new
/// snapshot is only made when the files differ from the newest one, so a folder in OneDrive stays small and each
/// snapshot is a real change. Snapshots past <c>keep</c> are deleted, oldest first. Never touches the game's own files.
/// </summary>
public sealed class KeybindBackupService
{
    /// <summary>Written into each snapshot: a hash of the files it holds, so the next run need not re-read them.</summary>
    public const string FingerprintFileName = "snapshot.sha256";

    private const string SnapshotFormat = "yyyy-MM-dd_HHmmss";
    private const string PartialSuffix = ".partial";

    private readonly Func<DateTime> _now;

    /// <param name="now">The clock that names snapshots (local time). Defaults to <see cref="DateTime.Now"/>.</param>
    public KeybindBackupService(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.Now);

    /// <summary>Back up one game's <paramref name="files"/> under <paramref name="backupRoot"/>\<paramref name="game"/>.</summary>
    public KeybindBackupResult Backup(string backupRoot, string game, IReadOnlyList<KeybindFile> files, int keep)
    {
        if (files.Count == 0) return new(game, KeybindBackupOutcome.NothingFound, 0, null);
        var gameDir = Path.Combine(backupRoot, game);
        try
        {
            // Read every file once, up front: the game may rewrite one while we copy, and the hash must match
            // the bytes that land in the snapshot.
            var contents = files
                .OrderBy(f => f.RelativePath, StringComparer.Ordinal)
                .Select(f => (f.RelativePath, Bytes: ReadSettled(f.FullPath)))
                .ToList();
            var fingerprint = Fingerprint(contents);

            Directory.CreateDirectory(gameDir);
            var newest = Snapshots(gameDir).FirstOrDefault();
            if (newest is not null && ReadFingerprint(newest) == fingerprint)
                return new(game, KeybindBackupOutcome.Unchanged, contents.Count, newest);

            var target = UniqueSnapshotPath(gameDir);
            var partial = target + PartialSuffix;
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
            foreach (var (relative, bytes) in contents)
            {
                var dest = Path.Combine(partial, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllBytes(dest, bytes);
            }
            File.WriteAllText(Path.Combine(partial, FingerprintFileName), fingerprint);
            Directory.Move(partial, target);

            Prune(gameDir, Math.Max(1, keep));
            return new(game, KeybindBackupOutcome.Saved, contents.Count, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Failures.Report("Keybind backup: copy", ex);
            return new(game, KeybindBackupOutcome.Failed, files.Count, null, ex.Message);
        }
    }

    /// <summary>
    /// Reads a game file without getting in the game's way: it may write, replace or delete the file meanwhile
    /// (<see cref="File.ReadAllBytes(string)"/> would make such a write fail on Windows). Throws when the file is
    /// being saved right now, so a half-written one is left for the next run.
    /// </summary>
    private static byte[] ReadSettled(string path)
    {
        var bytes = ReadShared(path);
        if (!bytes.AsSpan().SequenceEqual(ReadShared(path)))
            throw new IOException($"{Path.GetFileName(path)} changed while it was being read.");
        // Cut short: either the game is part-way through saving it, or it is simply broken. Reading without write
        // sharing tells them apart on Windows (it fails while a writer has the file open), and a file that is just
        // broken must not stop the backup of all the others.
        return LooksCutShort(bytes) ? File.ReadAllBytes(path) : bytes;
    }

    private static byte[] ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var bytes = new MemoryStream();
        fs.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>True for an empty file and for XML that is not well formed; other text can't be judged.</summary>
    private static bool LooksCutShort(byte[] bytes)
    {
        using var decoder = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
        var text = decoder.ReadToEnd().TrimStart();
        if (text.Length == 0) return true;
        if (text[0] != '<') return false;
        try
        {
            using var xml = XmlReader.Create(new StringReader(text),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            while (xml.Read()) { }
            return false;
        }
        catch (XmlException) { return true; }
    }

    /// <summary>Completed snapshot folders of a game, newest first.</summary>
    public static IReadOnlyList<string> Snapshots(string gameDir)
    {
        if (!Directory.Exists(gameDir)) return [];
        return Directory.EnumerateDirectories(gameDir)
            .Where(d => IsSnapshotName(Path.GetFileName(d)))
            .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>A hash over every file's path and bytes, independent of the order given.</summary>
    internal static string Fingerprint(IEnumerable<(string RelativePath, byte[] Bytes)> files)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (relative, bytes) in files.OrderBy(f => f.RelativePath, StringComparer.Ordinal))
        {
            sha.AppendData(Encoding.UTF8.GetBytes(relative + "\n"));
            sha.AppendData(SHA256.HashData(bytes));
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    private static string? ReadFingerprint(string snapshot)
    {
        var file = Path.Combine(snapshot, FingerprintFileName);
        try { return File.Exists(file) ? File.ReadAllText(file).Trim() : null; }
        catch (IOException ex) { Failures.Report("Keybind backup: read fingerprint", ex); return null; }
    }

    private string UniqueSnapshotPath(string gameDir)
    {
        var name = _now().ToString(SnapshotFormat, CultureInfo.InvariantCulture);
        var path = Path.Combine(gameDir, name);
        for (var i = 2; Directory.Exists(path); i++)
            path = Path.Combine(gameDir, $"{name}-{i}");
        return path;
    }

    private static void Prune(string gameDir, int keep)
    {
        foreach (var old in Snapshots(gameDir).Skip(keep))
        {
            try { Directory.Delete(old, recursive: true); }
            catch (IOException ex) { Failures.Report("Keybind backup: prune", ex); }
            catch (UnauthorizedAccessException ex) { Failures.Report("Keybind backup: prune", ex); }
        }
        // A run that died mid-copy leaves a .partial folder; it was never a snapshot.
        foreach (var partial in Directory.EnumerateDirectories(gameDir, "*" + PartialSuffix))
        {
            try { Directory.Delete(partial, recursive: true); }
            catch (IOException ex) { Failures.Report("Keybind backup: prune", ex); }
            catch (UnauthorizedAccessException ex) { Failures.Report("Keybind backup: prune", ex); }
        }
    }

    private static bool IsSnapshotName(string name)
    {
        var stamp = name.Length > SnapshotFormat.Length && name[SnapshotFormat.Length] == '-'
            ? name[..SnapshotFormat.Length]
            : name;
        return DateTime.TryParseExact(stamp, SnapshotFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }
}
