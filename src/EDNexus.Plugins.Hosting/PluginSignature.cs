using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EDNexus.Plugins.Hosting;

/// <summary>What <see cref="PluginSignature.Verify"/> found for one plugin folder.</summary>
public enum PluginSignatureStatus
{
    /// <summary>There is no <c>plugin.sig</c>: nothing says who built these files.</summary>
    Unsigned,

    /// <summary><c>plugin.sig</c> is well formed and its signature matches the plugin's manifest and files.</summary>
    Signed,

    /// <summary>
    /// <c>plugin.sig</c> exists but is malformed, uses an unsupported scheme, or its signature does not
    /// match the plugin as it is on disk (a file or the manifest changed after signing, or it was
    /// signed for a different plugin).
    /// </summary>
    Invalid,
}

/// <summary>The recorded outcome of checking a plugin's signature. Informational only: nothing is refused because of it.</summary>
/// <param name="Status">Signed, unsigned or invalid.</param>
/// <param name="KeyFingerprint">
/// For <see cref="PluginSignatureStatus.Signed"/>: the lowercase hex SHA-256 of the signing key's
/// SubjectPublicKeyInfo (DER). This, not <paramref name="Signer"/>, identifies who signed.
/// </param>
/// <param name="Signer">
/// For <see cref="PluginSignatureStatus.Signed"/>: the optional name the key holder put in the
/// signature. It is covered by the signature, so it cannot be changed without the key, but it is the
/// key holder's own claim: EDNexus does not verify who holds a key.
/// </param>
/// <param name="Problem">For <see cref="PluginSignatureStatus.Invalid"/>: why, safe to display.</param>
public sealed record PluginSignatureInfo(PluginSignatureStatus Status, string? KeyFingerprint, string? Signer, string? Problem)
{
    /// <summary>The result for a folder with no <c>plugin.sig</c>.</summary>
    public static PluginSignatureInfo Unsigned { get; } = new(PluginSignatureStatus.Unsigned, null, null, null);

    /// <summary>The first 16 hex digits of <see cref="KeyFingerprint"/>, for display; null unless signed.</summary>
    public string? KeyId => KeyFingerprint is { Length: >= 16 } fp ? fp[..16] : KeyFingerprint;

    internal static PluginSignatureInfo Invalid(string problem)
        => new(PluginSignatureStatus.Invalid, null, null, TextRules.ForDisplay(problem, 300));

    /// <summary>One line for logs and the CLI, e.g. <c>signed (key 0123456789abcdef, signer "Jane")</c>.</summary>
    public override string ToString() => Status switch
    {
        PluginSignatureStatus.Signed => Signer is null
            ? $"signed (key {KeyId})"
            : $"signed (key {KeyId}, signer \"{Signer}\" as stated by the key holder)",
        PluginSignatureStatus.Invalid => $"invalid signature ({Problem})",
        _ => "unsigned",
    };
}

/// <summary>
/// Author signatures for plugins: an ECDSA P-256 / SHA-256 signature, in <c>plugin.sig</c> at the
/// root of the plugin folder, over the same content fingerprint a consent grant is bound to (the
/// <see cref="PluginManifestFingerprint"/>, the entry assembly hash and the files hash of
/// <see cref="PluginConsentRequest"/>). Verify only: the result is recorded and shown, and nothing
/// is refused for being unsigned or invalid.
/// </summary>
/// <remarks>
/// <para>
/// <b>File.</b> <c>plugin.sig</c> is UTF-8 JSON, at most <see cref="MaxFileBytes"/> bytes:
/// <c>{ "format": "EDNexus.PluginSignature.v1", "algorithm": "ECDSA-P256-SHA256", "publicKey": "&lt;base64 DER SubjectPublicKeyInfo&gt;",
/// "signer": "&lt;optional name&gt;", "signature": "&lt;base64 64-byte r||s (IEEE P1363)&gt;" }</c>.
/// It is excluded from <see cref="PluginContentHash.OfFolder"/>, so adding, replacing or removing it
/// changes neither the files hash nor an existing consent grant.
/// </para>
/// <para>
/// <b>Signed message</b> (<see cref="Message"/>): the concatenation, each item as an int32
/// little-endian UTF-8 byte length followed by the bytes (a missing signer is the length -1 with no
/// bytes), of: the format tag, the algorithm name, the manifest fingerprint, the entry assembly hash,
/// the files hash (all three lowercase hex) and the signer name. The ECDSA signature is over that
/// message with SHA-256.
/// </para>
/// <para>
/// <b>Trust.</b> There is no certificate authority or key registry: a valid signature proves only that
/// whoever holds the private key whose fingerprint is shown signed exactly these files. Commanders
/// recognise an author by that fingerprint (published by the author).
/// </para>
/// </remarks>
public static class PluginSignature
{
    /// <summary>The signature file's name, at the root of the plugin folder.</summary>
    public const string FileName = "plugin.sig";

    /// <summary>The <c>format</c> value this host understands.</summary>
    public const string Format = "EDNexus.PluginSignature.v1";

    /// <summary>The only supported <c>algorithm</c>: ECDSA over NIST P-256 with SHA-256.</summary>
    public const string Algorithm = "ECDSA-P256-SHA256";

    /// <summary>A larger <c>plugin.sig</c> is invalid without being parsed.</summary>
    public const int MaxFileBytes = 16 * 1024;

    /// <summary>Longest signer name accepted.</summary>
    public const int MaxSignerLength = 100;

    private const string P256Oid = "1.2.840.10045.3.1.7";
    private const int SignatureBytes = 64;

    /// <summary>The bytes that are signed for <paramref name="request"/> under <paramref name="signer"/> (see the type remarks).</summary>
    public static byte[] Message(PluginConsentRequest request, string? signer)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var buffer = new MemoryStream();
        Field(buffer, Format);
        Field(buffer, Algorithm);
        Field(buffer, PluginManifestFingerprint.Compute(request.Manifest));
        Field(buffer, request.EntryAssemblyHash);
        Field(buffer, request.FilesHash);
        Field(buffer, signer);
        return buffer.ToArray();
    }

    /// <summary>Creates a new P-256 signing key. Export it with <see cref="AsymmetricAlgorithm.ExportPkcs8PrivateKeyPem"/>.</summary>
    public static ECDsa CreateKey() => ECDsa.Create(ECCurve.NamedCurves.nistP256);

    /// <summary>The lowercase hex SHA-256 of <paramref name="key"/>'s DER SubjectPublicKeyInfo: the key's identity.</summary>
    public static string KeyFingerprint(ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Convert.ToHexStringLower(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
    }

    /// <summary>
    /// Checks <c>plugin.sig</c> in <paramref name="pluginDirectory"/> against <paramref name="request"/>
    /// (the manifest and hashes read from that same folder). Never throws for anything about the
    /// folder or the file: every problem is an <see cref="PluginSignatureStatus.Invalid"/> result.
    /// </summary>
    public static PluginSignatureInfo Verify(string pluginDirectory, PluginConsentRequest request)
    {
        ArgumentNullException.ThrowIfNull(pluginDirectory);
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            var path = Path.Combine(Path.GetFullPath(pluginDirectory), FileName);
            var info = new FileInfo(path);
            if (!info.Exists)
                return Directory.Exists(path) ? PluginSignatureInfo.Invalid($"{FileName} is a folder, not a file") : PluginSignatureInfo.Unsigned;
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget is not null)
                return PluginSignatureInfo.Invalid($"{FileName} is a link, which is not followed");
            if (info.Length > MaxFileBytes)
                return PluginSignatureInfo.Invalid($"{FileName} is larger than {MaxFileBytes} bytes");
            var bytes = ReadBounded(path);
            return bytes is null
                ? PluginSignatureInfo.Invalid($"{FileName} is larger than {MaxFileBytes} bytes")
                : VerifyContent(bytes, request);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return PluginSignatureInfo.Invalid($"{FileName} could not be read: {ex.Message}");
        }
    }

    /// <summary>Checks the contents of a <c>plugin.sig</c> against <paramref name="request"/>. Never throws for bad content.</summary>
    internal static PluginSignatureInfo VerifyContent(ReadOnlyMemory<byte> content, PluginConsentRequest request)
    {
        try
        {
            using var doc = JsonDocument.Parse(content, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return PluginSignatureInfo.Invalid($"{FileName} is not a JSON object");
            if (ReadString(root, "format") is not Format)
                return PluginSignatureInfo.Invalid($"{FileName} has an unknown format (expected \"{Format}\")");
            if (ReadString(root, "algorithm") is not Algorithm)
                return PluginSignatureInfo.Invalid($"{FileName} uses an unsupported algorithm (expected \"{Algorithm}\")");

            string? signer = null;
            if (root.TryGetProperty("signer", out var signerElement) && signerElement.ValueKind != JsonValueKind.Null)
            {
                if (signerElement.ValueKind != JsonValueKind.String)
                    return PluginSignatureInfo.Invalid("the signer name is not a string");
                signer = signerElement.GetString()!;
                if (CheckSigner(signer) is { } badSigner)
                    return PluginSignatureInfo.Invalid("the signer name " + badSigner);
            }

            if (ReadString(root, "publicKey") is not { } publicKeyText || ReadString(root, "signature") is not { } signatureText)
                return PluginSignatureInfo.Invalid($"{FileName} is missing its public key or signature");
            var spki = Convert.FromBase64String(publicKeyText);
            var signature = Convert.FromBase64String(signatureText);
            if (signature.Length != SignatureBytes)
                return PluginSignatureInfo.Invalid($"the signature is not {SignatureBytes} bytes");

            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(spki, out var read);
            if (read != spki.Length)
                return PluginSignatureInfo.Invalid("the public key has trailing data");
            if (!IsP256(key))
                return PluginSignatureInfo.Invalid("the public key is not a P-256 key");

            if (!key.VerifyData(Message(request, signer), signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return PluginSignatureInfo.Invalid("the signature does not match this plugin's manifest and files (changed after signing, or signed for something else)");

            return new PluginSignatureInfo(PluginSignatureStatus.Signed, KeyFingerprint(key), signer, null);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException or ArgumentException)
        {
            return PluginSignatureInfo.Invalid($"{FileName} is malformed: {ex.Message}");
        }
    }

    /// <summary>
    /// Signs the plugin in <paramref name="pluginDirectory"/> as it is on disk now with
    /// <paramref name="key"/> and writes (replacing) its <c>plugin.sig</c>. Sign last: any later
    /// change to the manifest or a file other than <c>plugin.sig</c> and <c>data/</c> invalidates it.
    /// </summary>
    /// <param name="pluginDirectory">The finished plugin folder (the one that gets zipped or installed).</param>
    /// <param name="key">A P-256 private key.</param>
    /// <param name="signer">Optional name to embed (covered by the signature); no control or invisible characters, at most <see cref="MaxSignerLength"/> characters.</param>
    /// <returns>The verification result of the file just written (signed, unless the folder changed meanwhile).</returns>
    /// <exception cref="ArgumentException">The key is not P-256 or holds no private key, or the signer name is not acceptable.</exception>
    /// <exception cref="InvalidOperationException">The folder is not a readable, hashable plugin, or <c>plugin.sig</c> could not be written.</exception>
    public static PluginSignatureInfo Sign(string pluginDirectory, ECDsa key, string? signer = null)
    {
        ArgumentNullException.ThrowIfNull(pluginDirectory);
        ArgumentNullException.ThrowIfNull(key);
        if (!IsP256(key))
            throw new ArgumentException("The signing key must be an ECDSA P-256 key.", nameof(key));
        if (signer is not null && CheckSigner(signer) is { } badSigner)
            throw new ArgumentException("The signer name " + badSigner + ".", nameof(signer));
        if (!PluginConsentRequest.TryRead(pluginDirectory, out var request, out var problem))
            throw new InvalidOperationException($"Cannot sign '{pluginDirectory}': {problem}");

        byte[] signature;
        try
        {
            signature = key.SignData(Message(request!, signer), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException ex)
        {
            throw new ArgumentException("The signing key cannot sign (it must include the private key): " + ex.Message, nameof(key), ex);
        }

        var path = Path.Combine(Path.GetFullPath(pluginDirectory), FileName);
        var existing = new FileInfo(path);
        if (existing.Exists && ((existing.Attributes & FileAttributes.ReparsePoint) != 0 || existing.LinkTarget is not null))
            throw new InvalidOperationException($"{FileName} in '{pluginDirectory}' is a link; remove it first.");
        if (Directory.Exists(path))
            throw new InvalidOperationException($"{FileName} in '{pluginDirectory}' is a folder; remove it first.");

        using var json = new MemoryStream();
        using (var writer = new Utf8JsonWriter(json, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("format", Format);
            writer.WriteString("algorithm", Algorithm);
            writer.WriteString("publicKey", Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
            if (signer is not null)
                writer.WriteString("signer", signer);
            writer.WriteString("signature", Convert.ToBase64String(signature));
            writer.WriteEndObject();
        }

        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, json.ToArray());
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            throw new InvalidOperationException($"Could not write {FileName}: {ex.Message}", ex);
        }
        return Verify(pluginDirectory, request!);
    }

    private static string? CheckSigner(string signer)
    {
        if (signer.Length == 0 || signer.Trim().Length == 0)
            return "is empty";
        if (signer.Length > MaxSignerLength)
            return $"is longer than {MaxSignerLength} characters";
        return TextRules.FindInvisibleOrInvalid(signer, allowLineBreaks: false);
    }

    private static bool IsP256(ECDsa key)
    {
        if (key.KeySize != 256)
            return false;
        try
        {
            var curve = key.ExportParameters(includePrivateParameters: false).Curve;
            return curve.IsNamed
                && (curve.Oid.Value == P256Oid || curve.Oid.FriendlyName is "nistP256" or "ECDSA_P256" or "secp256r1" or "prime256v1");
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static string? ReadString(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // Reads at most MaxFileBytes; null if the file holds more (it may have grown since its length was read).
    private static byte[]? ReadBounded(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[MaxFileBytes + 1];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
            total += read;
        return total > MaxFileBytes ? null : buffer[..total];
    }

    private static void Field(Stream stream, string? value)
    {
        Span<byte> length = stackalloc byte[4];
        if (value is null)
        {
            BinaryPrimitives.WriteInt32LittleEndian(length, -1);
            stream.Write(length);
            return;
        }
        var bytes = Encoding.UTF8.GetBytes(value);
        BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
        stream.Write(length);
        stream.Write(bytes);
    }
}
