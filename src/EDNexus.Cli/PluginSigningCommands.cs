using System.Security.Cryptography;
using EDNexus.Plugins.Hosting;

namespace EDNexus.Cli;

/// <summary>
/// The plugin author's signing tools (#294): generate a P-256 key, sign a finished plugin folder
/// (writes its <c>plugin.sig</c>), and check a folder's signature the way the host does. None of them
/// loads plugin code or reads a journal.
/// </summary>
internal static class PluginSigningCommands
{
    /// <summary>
    /// Writes a new private key as unencrypted PKCS#8 PEM to <paramref name="keyPath"/> (refusing to
    /// overwrite; owner-only permissions on Linux and macOS) and prints its fingerprint.
    /// </summary>
    /// <returns>0 on success, 1 on failure.</returns>
    public static int GenerateKey(string keyPath, TextWriter output, TextWriter error)
    {
        using var key = PluginSignature.CreateKey();
        try
        {
            var full = Path.GetFullPath(keyPath);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(full, options))
            using (var writer = new StreamWriter(stream))
                writer.Write(key.ExportPkcs8PrivateKeyPem());
            output.WriteLine($"Wrote signing key  : {full}");
            output.WriteLine($"Key fingerprint    : {PluginSignature.KeyFingerprint(key)}");
            output.WriteLine("Keep this file private and backed up; publish the fingerprint so commanders can recognise your plugins.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error.WriteLine($"Could not write the key to '{keyPath}': {ex.Message}");
            return 1;
        }
    }

    /// <summary>Signs <paramref name="pluginFolder"/> with the PEM key in <paramref name="keyPath"/> and prints the result.</summary>
    /// <returns>0 when the folder now verifies as signed, 1 otherwise.</returns>
    public static int Sign(string pluginFolder, string keyPath, string? signer, TextWriter output, TextWriter error)
    {
        using var key = ECDsa.Create();
        try
        {
            key.ImportFromPem(File.ReadAllText(keyPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or CryptographicException)
        {
            error.WriteLine($"Could not read an ECDSA private key (PEM) from '{keyPath}': {ex.Message}");
            return 1;
        }

        try
        {
            var result = PluginSignature.Sign(pluginFolder, key, signer);
            output.WriteLine($"Wrote {Path.Combine(Path.GetFullPath(pluginFolder), PluginSignature.FileName)}");
            output.WriteLine($"Signature : {result}");
            if (result.KeyFingerprint is { } fp)
                output.WriteLine($"Key       : {fp}");
            return result.Status == PluginSignatureStatus.Signed ? 0 : 1;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            error.WriteLine(PluginLogText.Sanitise(ex.Message));
            return 1;
        }
    }

    /// <summary>Checks <paramref name="pluginFolder"/>'s signature as the host would and prints it.</summary>
    /// <returns>0 when signed, 1 when unsigned, invalid, or the folder is not a readable plugin.</returns>
    public static int Verify(string pluginFolder, TextWriter output, TextWriter error)
    {
        if (!PluginConsentRequest.TryRead(pluginFolder, out var request, out var problem))
        {
            error.WriteLine($"Cannot read plugin folder '{pluginFolder}': {PluginLogText.Sanitise(problem)}");
            return 1;
        }
        var signature = request!.Signature;
        output.WriteLine($"Plugin    : {request.Manifest.Id} {request.Manifest.Version}");
        output.WriteLine($"Signature : {PluginLogText.Sanitise(signature.ToString())}");
        if (signature.KeyFingerprint is { } fp)
            output.WriteLine($"Key       : {fp}");
        return signature.Status == PluginSignatureStatus.Signed ? 0 : 1;
    }
}
