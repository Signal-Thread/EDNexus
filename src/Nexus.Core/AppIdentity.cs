using System.Text.RegularExpressions;
using Nexus.Core.Settings;

namespace Nexus.Core;

/// <summary>
/// Who the running app is, for the shared code that writes its name somewhere: release asset names,
/// HTTP user agents, the per-user data folder, the default backup folder and the single-instance key.
/// Each app declares one instance (EDNexus: <c>EDNexus.Core.EDNexusApp.Identity</c>) and passes it in,
/// so <c>Nexus.*</c> never hardcodes a product name (ADR 0001).
/// </summary>
public sealed partial record AppIdentity
{
    /// <summary>The GitHub organisation the apps' repositories are in.</summary>
    private const string Owner = "Signal-Thread";

    /// <summary>Declare an app.</summary>
    /// <param name="name">Product name, e.g. <c>EDNexus</c>. Letters, digits, '.', '_' and '-' only: it goes into file and folder names.</param>
    /// <param name="assetPrefix">Prefix of the app's release assets (<c>&lt;prefix&gt;-&lt;version&gt;-setup.exe</c>); defaults to <paramref name="name"/>.</param>
    /// <param name="dataFolderName">Folder under the per-user data folder; defaults to <paramref name="name"/>.</param>
    /// <param name="singleInstanceKey">Key for the single-instance lock and Windows AUMID; defaults to <paramref name="name"/>.</param>
    /// <param name="repository"><c>owner/name</c> of the GitHub repository the app updates from; defaults to the one named after the app.</param>
    public AppIdentity(string name, string? assetPrefix = null, string? dataFolderName = null,
        string? singleInstanceKey = null, string? repository = null)
    {
        Name = Validate(name, nameof(name));
        AssetPrefix = Validate(assetPrefix ?? name, nameof(assetPrefix));
        DataFolderName = Validate(dataFolderName ?? name, nameof(dataFolderName));
        SingleInstanceKey = Validate(singleInstanceKey ?? name, nameof(singleInstanceKey));
        Repository = repository ?? $"{Owner}/{name}";
        if (Repository.Split('/') is not [{ Length: > 0 }, { Length: > 0 }])
            throw new ArgumentException($"'{Repository}' is not an owner/name repository.", nameof(repository));
    }

    /// <summary>Product name shown to users and sent in user agents.</summary>
    public string Name { get; }

    /// <summary>Prefix of the app's own release assets. The updater takes no other app's assets.</summary>
    public string AssetPrefix { get; }

    /// <summary>The app's folder under <see cref="AppDataPaths.AppDataDirectory()"/> (settings, caches, plugins).</summary>
    public string DataFolderName { get; }

    /// <summary>Key for the single-instance lock and the Windows AppUserModelID.</summary>
    public string SingleInstanceKey { get; }

    /// <summary><c>owner/name</c> of the GitHub repository the app updates from.</summary>
    public string Repository { get; }

    /// <summary>
    /// The app's published privacy policy: <c>docs/privacy.html</c> of <see cref="Repository"/>, on GitHub Pages. The
    /// installer, the winget manifest and the docs carry the same address; a test in each repository keeps them equal.
    /// </summary>
    public string PrivacyPolicyUrl
        => Repository.Split('/') is [var owner, var repo] ? $"https://{owner.ToLowerInvariant()}.github.io/{repo}/privacy.html" : "";

    /// <summary>User agent for one component, e.g. <c>EDNexus-Updater</c> for <c>UserAgent("Updater")</c>.</summary>
    public string UserAgent(string component) => $"{Name}-{component}";

    /// <summary>
    /// The app's own data folder: <see cref="DataFolderName"/> under <see cref="AppDataPaths.AppDataDirectory()"/>,
    /// or <see langword="null"/> when the OS reports no per-user data folder.
    /// </summary>
    public string? DataDirectory()
        => AppDataPaths.AppDataDirectory() is { } root ? Path.Combine(root, DataFolderName) : null;

    /// <summary>
    /// A path under the app's folder in <see cref="Environment.SpecialFolder.LocalApplicationData"/> (logs,
    /// downloaded updates, the last crash file). The same folder as <see cref="DataDirectory"/> wherever the OS
    /// reports one; kept separate because these paths never had the home-folder fallback.
    /// </summary>
    public string LocalDataPath(params string[] parts)
        => Path.Combine([Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolderName, .. parts]);

    /// <summary>Default keybind backup folder relative to OneDrive: <c>Backups\&lt;Name&gt;\Keybinds</c>.</summary>
    public string KeybindBackupRelativeFolder => Path.Combine("Backups", Name, "Keybinds");

    /// <summary>Matches the app's Windows installer asset, <c>&lt;AssetPrefix&gt;-&lt;version&gt;-setup.exe</c>.</summary>
    public Regex InstallerAssetPattern()
        => new($"^{Regex.Escape(AssetPrefix)}-[0-9A-Za-z._+\\-]+-setup\\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Validate(string value, string param)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, param);
        if (!SafeName().IsMatch(value))
            throw new ArgumentException($"'{value}' may only contain letters, digits, '.', '_' and '-'.", param);
        return value;
    }

    [GeneratedRegex("^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeName();
}
