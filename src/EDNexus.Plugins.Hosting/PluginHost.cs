using System.Reflection;
using EDNexus.Plugins.Abstractions;

namespace EDNexus.Plugins.Hosting;

/// <summary>
/// Discovers the plugins installed under a plugins root and loads each one into its own
/// collectible <see cref="System.Runtime.Loader.AssemblyLoadContext"/>.
/// <para>
/// The first <see cref="LoadAll"/> repairs interrupted installs
/// (<see cref="PluginInstaller.RecoverInterrupted"/>); then, on every pass, for each
/// <c>&lt;root&gt;/&lt;id&gt;/</c> folder the host parses and validates <c>plugin.json</c>, checks the
/// folder name matches the id and the id is unique, gates on SDK / app version, loads the entry
/// assembly, instantiates the entry type and calls <see cref="IEDNexusPlugin.Initialize"/> with a
/// context from the host's factory. A bad plugin never throws out of discovery or stops the others:
/// each folder gets a <see cref="PluginLoadResult"/> saying what happened and why.
/// </para>
/// <para>
/// Loading runs plugin code (constructors and <see cref="IEDNexusPlugin.Initialize"/>) on the
/// calling thread. Exceptions from that code are contained; a stack overflow or an
/// <see cref="Environment.FailFast(string)"/> cannot be, in-process. Nor can a hang: a plugin whose
/// constructor, <see cref="IEDNexusPlugin.Initialize"/> or <see cref="IEDNexusPlugin.Shutdown"/>
/// never returns blocks the load or unload pass that called it (timeouts and dispatch belong to
/// the threading contract, #62).
/// </para>
/// <para>
/// <b>Consent.</b> The host never runs a plugin the user has not approved: every plugin that
/// passes the static checks is put to the required <c>consent</c> callback before any of its code
/// loads, and the capabilities that callback returns are the only ones handed to the context
/// factory. A callback that returns <see langword="null"/> (or throws) means "do not run it".
/// </para>
/// <para>
/// A load context isolates dependency <em>versions</em>; it is <strong>not a security
/// boundary</strong>. Plugin code runs with the host's full trust, and any assembly a plugin does
/// not ship itself (including the host's own assemblies) resolves from the host process.
/// </para>
/// </summary>
public sealed class PluginHost : IDisposable
{
    /// <summary>Largest entry assembly the host will read into memory (a hand-copied plugin is not subject to the install limits).</summary>
    internal const long MaxEntryAssemblyBytes = 64L * 1024 * 1024;

    private static readonly PluginRecoveryResult NoRecovery = new([], [], []);

    private readonly object _gate = new();
    private readonly Dictionary<string, LoadedPlugin> _loaded = new(StringComparer.Ordinal);
    private readonly Func<PluginConsentRequest, IReadOnlyCollection<string>?> _consent;
    private readonly Func<PluginManifest, IReadOnlySet<string>, IPluginContext> _contextFactory;
    private TimeSpan _unloadTimeout = TimeSpan.FromSeconds(5);
    private TimeSpan _shutdownTimeout = TimeSpan.FromSeconds(5);
    private bool _disposed;
    private bool _loading;
    private volatile PluginRecoveryResult? _recovery;
    private volatile PluginDiscoveryReport? _lastReport;
    private volatile Func<string, bool>? _loadFilter;

    /// <param name="pluginsRoot">The plugins root (see <see cref="PluginPaths.Resolve()"/>). It need not exist.</param>
    /// <param name="appVersion">The running EDNexus version, for <see cref="PluginManifest.MinAppVersion"/>.</param>
    /// <param name="consent">
    /// Required. Decides, for each plugin that passed the static checks and is about to be loaded,
    /// whether it may run and which of its declared capabilities it is granted. It receives a
    /// <see cref="PluginConsentRequest"/>: the manifest plus SHA-256 hashes of the exact entry
    /// assembly bytes the host is about to load and of the plugin folder's other files, so an
    /// approval can be bound to the code and not only to <c>plugin.json</c>. Return
    /// <see langword="null"/> to deny: the plugin is reported as <see cref="PluginLoadStatus.Denied"/>
    /// and none of its code runs. Return a collection (possibly empty) to allow it with exactly those
    /// capabilities; anything the manifest does not declare is dropped. A callback that throws also
    /// denies (<see cref="PluginLoadStatus.Failed"/>). Called on the loading thread, once per
    /// plugin per pass, before any plugin code is loaded; it must not call back into this host.
    /// There is deliberately no allow-all default: whoever wires the host must decide.
    /// </param>
    /// <param name="contextFactory">
    /// Builds the <see cref="IPluginContext"/> handed to each plugin's
    /// <see cref="IEDNexusPlugin.Initialize"/>, given the capabilities <paramref name="consent"/>
    /// granted (pass them straight to <c>PluginBridge.Attach</c>). This is the only place a plugin's
    /// context is built. If the returned context is <see cref="IDisposable"/> the host disposes it
    /// when the plugin unloads or fails to initialise, so the bridge behind it can drop the plugin's
    /// subscriptions (which would otherwise keep the plugin in memory). If it is also an
    /// <see cref="IPluginSessionControl"/> the host then waits for in-flight handlers to finish
    /// (see <see cref="UnloadTimeout"/>).
    /// </param>
    public PluginHost(
        string pluginsRoot,
        SemanticVersion appVersion,
        Func<PluginConsentRequest, IReadOnlyCollection<string>?> consent,
        Func<PluginManifest, IReadOnlySet<string>, IPluginContext> contextFactory)
    {
        ArgumentNullException.ThrowIfNull(pluginsRoot);
        ArgumentNullException.ThrowIfNull(appVersion);
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(contextFactory);
        PluginsRoot = Path.GetFullPath(pluginsRoot);
        AppVersion = appVersion;
        _consent = consent;
        _contextFactory = contextFactory;
    }

    /// <summary>The (full) plugins root this host scans.</summary>
    public string PluginsRoot { get; }

    /// <summary>The app version plugins are gated against.</summary>
    public SemanticVersion AppVersion { get; }

    /// <summary>The SDK version plugins are gated against (overridable for tests).</summary>
    internal Version HostSdkVersion { get; init; } = PluginSdk.CurrentVersion;

    /// <summary>
    /// How long unloading a plugin waits for a handler that is still running on one of its event
    /// threads (only for contexts that implement <see cref="IPluginSessionControl"/>) before
    /// reporting it as stuck. Default 5 seconds.
    /// </summary>
    public TimeSpan UnloadTimeout
    {
        get => _unloadTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            _unloadTimeout = value;
        }
    }

    /// <summary>
    /// How long unloading a plugin waits for its <see cref="IEDNexusPlugin.Shutdown"/> to return
    /// before giving up on it. <c>Shutdown</c> runs on a worker thread of its own, never the
    /// caller's. If it has not returned in time the plugin is reported as stuck
    /// (<see cref="PluginUnloadResult.Stuck"/>) and the unload carries on without it: the context is
    /// still disposed and everything else released, but the plugin's code is still executing so its
    /// load context cannot finish unloading until <c>Shutdown</c> returns (a late return, or a late
    /// exception, is discarded). Independent of <see cref="UnloadTimeout"/>, which only bounds the
    /// wait for event handlers after the context is disposed, so a plugin stuck in both can take
    /// up to the sum of the two. Default 5 seconds; zero does not wait at all.
    /// </summary>
    public TimeSpan ShutdownTimeout
    {
        get => _shutdownTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, TimeSpan.FromMilliseconds(int.MaxValue));
            _shutdownTimeout = value;
        }
    }

    /// <summary>
    /// Asks, for each valid plugin <see cref="LoadAll"/> and <see cref="LoadPlugin"/> are about to
    /// load, whether it may run (receives the plugin id). A plugin it refuses is reported as
    /// <see cref="PluginLoadStatus.Disabled"/> and none of its code is loaded; a filter that throws
    /// refuses. <see langword="null"/> (the default) allows everything. <see cref="PluginSupervisor"/>
    /// installs one that honours the persisted enable/disable choice.
    /// </summary>
    public Func<string, bool>? LoadFilter
    {
        get => _loadFilter;
        set => _loadFilter = value;
    }

    /// <summary>
    /// What install recovery did on the first <see cref="LoadAll"/>, or <see langword="null"/>
    /// before it. Recovery runs once per host. Safe to read from any thread.
    /// </summary>
    public PluginRecoveryResult? Recovery => _recovery;

    /// <summary>
    /// The report from the last <see cref="LoadAll"/>, or <see langword="null"/> before the first.
    /// Safe to read from any thread.
    /// </summary>
    public PluginDiscoveryReport? LastReport => _lastReport;

    /// <summary>A snapshot of the plugins currently loaded, in id order.</summary>
    public IReadOnlyList<LoadedPlugin> Loaded
    {
        get
        {
            lock (_gate)
                return _loaded.Values.OrderBy(p => p.Id, StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>
    /// Discovers and loads every plugin under <see cref="PluginsRoot"/>. The first call on this
    /// host first runs <see cref="PluginInstaller.RecoverInterrupted"/>, which must not run
    /// concurrently with <see cref="PluginInstaller.Install"/> on the same root: do not install
    /// plugins while the first load is in progress. Later calls (after <see cref="UnloadAll"/>)
    /// do not repeat recovery. Never throws for a bad plugin or an unreadable root; see the
    /// returned report. With no plugins root, or an empty one, nothing is loaded. A call made
    /// while another load pass is running (from another thread, or re-entrantly from plugin code)
    /// throws <see cref="InvalidOperationException"/> rather than waiting for it.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Plugins are already loaded (call <see cref="UnloadAll"/> first), or a load pass is already
    /// in progress (including a call from plugin code or the context factory during a pass).
    /// </exception>
    /// <exception cref="ObjectDisposedException">The host has been disposed.</exception>
    public PluginDiscoveryReport LoadAll()
    {
        // _gate only guards state, never plugin code, so the UI can read Loaded (and a plugin's
        // Initialize can't deadlock the host) while a pass is running. _loading makes a second or
        // re-entrant pass fail fast instead.
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loading)
                throw new InvalidOperationException("A plugin load pass is already in progress.");
            if (_loaded.Count > 0)
                throw new InvalidOperationException("Plugins are already loaded; call UnloadAll before loading again.");
            _loading = true;
        }

        try
        {
            // Must run before discovery: a replace interrupted by a crash leaves the plugin's
            // previous version in a hidden .replaced-* folder that only recovery puts back.
            var recovery = NoRecovery;
            if (_recovery is null)
            {
                recovery = PluginInstaller.RecoverInterrupted(PluginsRoot);
                _recovery = recovery;
            }
            var errors = recovery.Errors.Select(e => "plugin install recovery: " + e).ToList();

            var results = new List<PluginLoadResult>();
            foreach (var candidate in Discover(errors))
            {
                // Dispose can arrive mid-pass (app shutdown, or from a plugin's own thread): stop
                // constructing and initialising further plugins rather than load them only to unload them.
                if (IsDisposed)
                {
                    errors.Add("the host was disposed during the load pass; the remaining plugins were not loaded");
                    break;
                }
                results.Add(LoadCandidate(candidate));
            }

            var report = new PluginDiscoveryReport(PluginsRoot, recovery, errors, results);
            _lastReport = report;
            return report;
        }
        finally
        {
            lock (_gate)
                _loading = false;
        }
    }

    private bool IsDisposed
    {
        get { lock (_gate) return _disposed; }
    }

    private PluginLoadResult LoadCandidate(Candidate candidate)
    {
        PluginLoadResult result;
        try
        {
            result = candidate.Reasons.Count > 0
                ? new PluginLoadResult(candidate.Directory, candidate.Manifest, PluginLoadStatus.Rejected, candidate.Reasons, null)
                : !Allowed(candidate.Manifest!.Id)
                    ? new PluginLoadResult(candidate.Directory, candidate.Manifest, PluginLoadStatus.Disabled, ["the plugin is disabled"], null)
                    : Load(candidate.Directory, candidate.Manifest!);
        }
        catch (Exception ex)
        {
            // Backstop: Load contains plugin failures itself, so this is a host bug, but one
            // folder must still never stop the rest.
            return new PluginLoadResult(candidate.Directory, candidate.Manifest, PluginLoadStatus.Failed,
                [Describe("the host failed while loading this plugin", ex)], null);
        }

        if (result.Plugin is { } plugin)
        {
            bool disposed;
            lock (_gate)
            {
                disposed = _disposed;
                if (!disposed)
                    _loaded[plugin.Id] = plugin;
            }
            // Disposed mid-pass (e.g. app shutdown): don't leave this one running.
            if (disposed)
                plugin.Unload(ShutdownTimeout, UnloadTimeout);
        }
        return result;
    }

    private bool Allowed(string id)
    {
        var filter = _loadFilter;
        if (filter is null)
            return true;
        try { return filter(id); }
        catch { return false; }
    }

    /// <summary>
    /// Loads (or reloads, after <see cref="Unload"/>) the single plugin installed in
    /// <c>&lt;root&gt;/&lt;id&gt;/</c>, re-reading its manifest and assembly from disk, so a rebuilt
    /// plugin is picked up without restarting. Same gates and containment as <see cref="LoadAll"/>:
    /// the result says what happened and nothing plugin-related throws. It runs plugin code on the
    /// calling thread. Throws <see cref="InvalidOperationException"/> if the plugin is already
    /// loaded or a load pass is running.
    /// </summary>
    public PluginLoadResult LoadPlugin(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loading)
                throw new InvalidOperationException("A plugin load pass is already in progress.");
            if (_loaded.ContainsKey(id))
                throw new InvalidOperationException($"Plugin '{id}' is already loaded; unload it first.");
            _loading = true;
        }

        try
        {
            var missing = new PluginLoadResult(Path.Combine(PluginsRoot, id), null, PluginLoadStatus.Rejected,
                [$"no plugin folder named '{TextRules.ForDisplay(id, 150)}' is installed"], null);
            // The id becomes a path segment: it must be a plain folder name, never a path.
            if (id.Length == 0 || id.StartsWith('.') || id != Path.GetFileName(id))
                return missing;

            // Same discovery pass LoadAll uses, so the same gates apply: the folder's real name
            // must equal the manifest id (case included, even on a case-insensitive filesystem) and
            // an id claimed by two folders loads neither.
            var candidates = Discover([]);
            var candidate =
                candidates.FirstOrDefault(c => string.Equals(Path.GetFileName(c.Directory), id, StringComparison.Ordinal))
                ?? candidates.FirstOrDefault(c => string.Equals(Path.GetFileName(c.Directory), id, StringComparison.OrdinalIgnoreCase));
            if (candidate is null)
                return missing;

            var result = LoadCandidate(candidate);
            RecordInLastReport(result);
            return result;
        }
        finally
        {
            lock (_gate)
                _loading = false;
        }
    }

    /// <summary>Keeps <see cref="LastReport"/> current after a single-plugin load: replaces (or adds) that folder's result.</summary>
    private void RecordInLastReport(PluginLoadResult result)
    {
        lock (_gate)
        {
            if (_lastReport is not { } report)
                return;
            var plugins = report.Plugins.Where(p => !string.Equals(p.Directory, result.Directory, StringComparison.Ordinal)).Append(result).ToList();
            _lastReport = report with { Plugins = plugins };
        }
    }

    /// <summary>
    /// Shuts down and unloads plugin <paramref name="id"/>, or returns <see langword="null"/> when
    /// it is not loaded. Never throws for plugin misbehaviour. The load context is collected once
    /// nothing references the plugin's types — note that something outside the host (a static
    /// event such as <see cref="AppDomain.ProcessExit"/>, a running thread or timer the plugin
    /// started) can keep it alive indefinitely. A plugin whose event handler is still running
    /// after <see cref="UnloadTimeout"/> is reported as stuck (<see cref="PluginUnloadResult.Stuck"/>)
    /// rather than as cleanly unloaded.
    /// <para>
    /// Order: <see cref="IEDNexusPlugin.Shutdown"/>, then the context is disposed (which stops
    /// event delivery), then the host waits for in-flight handlers, then the load context is
    /// unloaded. Handlers may therefore still be running on the plugin's event thread while
    /// <c>Shutdown</c> runs.
    /// </para>
    /// </summary>
    public PluginUnloadResult? Unload(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        LoadedPlugin? plugin;
        lock (_gate)
        {
            if (!_loaded.Remove(id, out plugin))
                return null;
        }
        return plugin.Unload(ShutdownTimeout, UnloadTimeout);
    }

    /// <summary>
    /// Shuts down and unloads every loaded plugin. Every plugin is unloaded even if others
    /// misbehave; problems are in each result's <see cref="PluginUnloadResult.Errors"/>.
    /// </summary>
    public IReadOnlyList<PluginUnloadResult> UnloadAll()
    {
        List<LoadedPlugin> plugins;
        lock (_gate)
        {
            plugins = _loaded.Values.OrderBy(p => p.Id, StringComparer.Ordinal).ToList();
            _loaded.Clear();
        }
        var results = new List<PluginUnloadResult>(plugins.Count);
        foreach (var plugin in plugins)
            results.Add(plugin.Unload(ShutdownTimeout, UnloadTimeout)); // LoadedPlugin.Unload never throws
        return results;
    }

    /// <summary>Unloads every plugin. Shutdown errors are swallowed; call <see cref="UnloadAll"/> to see them.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        UnloadAll();
    }

    // ---- discovery -------------------------------------------------------------------------

    private sealed record Candidate(string Directory, PluginManifest? Manifest, List<string> Reasons);

    /// <summary>Every plugin folder under the root, with its manifest and any static rejection reasons.</summary>
    private List<Candidate> Discover(List<string> errors)
    {
        string[] folders;
        try
        {
            if (!System.IO.Directory.Exists(PluginsRoot))
                return [];
            folders = System.IO.Directory.GetDirectories(PluginsRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            errors.Add($"plugins folder '{PluginsRoot}' could not be read: {TextRules.ForDisplay(ex.Message)}");
            return [];
        }

        var candidates = folders
            .Select(dir => (Dir: dir, Name: Path.GetFileName(dir)))
            // .staging-*, .replaced-*, .extract-* (installer/recovery work folders) and any other
            // hidden folder: ids can never start with '.', so none of these is a plugin.
            .Where(f => !f.Name.StartsWith('.'))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => Inspect(f.Dir, f.Name))
            .ToList();

        // An id claimed by more than one folder is ambiguous (usually a botched manual copy):
        // load none of them rather than guess, and name every folder involved.
        var parsed = candidates.Where(c => c.Manifest is not null).ToList();
        foreach (var id in PluginManifestParser.FindDuplicateIds(parsed.Select(c => c.Manifest!)))
        {
            var claimants = parsed.Where(c => string.Equals(c.Manifest!.Id, id, StringComparison.OrdinalIgnoreCase)).ToList();
            var names = string.Join(", ", claimants.Select(c => $"'{TextRules.ForDisplay(Path.GetFileName(c.Directory), 150)}'"));
            foreach (var claimant in claimants)
                claimant.Reasons.Add($"plugin id '{id}' is declared by more than one folder ({names}); none of them is loaded");
        }
        return candidates;
    }

    private static Candidate Inspect(string dir, string folderName)
    {
        var manifestPath = Path.Combine(dir, PluginManifestParser.FileName);
        if (!File.Exists(manifestPath))
            return new Candidate(dir, null, [$"no {PluginManifestParser.FileName} in the plugin folder"]);

        var parsed = PluginManifestParser.ParseFile(manifestPath);
        if (parsed.Manifest is not { } manifest)
            return new Candidate(dir, null, parsed.Errors.Select(e => "invalid manifest: " + e).ToList());

        var reasons = new List<string>();
        if (!string.Equals(manifest.Id, folderName, StringComparison.Ordinal))
            reasons.Add($"folder name '{TextRules.ForDisplay(folderName, 150)}' does not match plugin id '{manifest.Id}'");
        return new Candidate(dir, manifest, reasons);
    }

    // ---- loading ---------------------------------------------------------------------------

    /// <summary>
    /// Loads one validated plugin. A <see cref="PluginLoadStatus.Failed"/> result means the host
    /// has released everything it holds for the plugin (context disposed, load context unloaded)
    /// after a best-effort <see cref="IEDNexusPlugin.Shutdown"/>; it cannot guarantee that plugin
    /// code has stopped (threads, timers or static subscriptions it started may still run).
    /// </summary>
    private PluginLoadResult Load(string dir, PluginManifest manifest)
    {
        PluginSignatureInfo? signature = null;   // set once the files are hashed
        if (PluginCompatibility.Check(manifest, AppVersion, HostSdkVersion) is { } incompatible)
            return Result(PluginLoadStatus.Incompatible, incompatible);

        if (ResolveEntryAssembly(dir, manifest.EntryAssembly, out var entryPath) is { } badPath)
            return Result(PluginLoadStatus.Rejected, badPath);

        // Read the entry assembly exactly once: the bytes that are inspected below are the bytes
        // that get loaded, whatever happens on disk while the consent prompt is up.
        byte[] image;
        try
        {
            if (new FileInfo(entryPath!).Length > MaxEntryAssemblyBytes)
                return Result(PluginLoadStatus.Rejected, $"entry assembly '{Show(manifest.EntryAssembly)}' is larger than the {MaxEntryAssemblyBytes / (1024 * 1024)} MiB limit");
            image = File.ReadAllBytes(entryPath!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result(PluginLoadStatus.Failed, Describe($"entry assembly '{Show(manifest.EntryAssembly)}' could not be read", ex));
        }

        // Built against a newer (or different-major) SDK than the manifest admits: read from the
        // assembly's metadata, so the manifest's sdkVersion is not taken on trust. No code runs.
        if (PluginAssemblyInspector.GetReferencedSdkVersion(image) is { } built
            && PluginCompatibility.CheckBuiltAgainst(built, HostSdkVersion) is { } builtAgainst)
            return Result(PluginLoadStatus.Incompatible, builtAgainst);

        // Bind the approval to the code. The entry assembly hash is of `image`, the very bytes loaded
        // below, so it cannot be raced. The other files (dependencies, native libraries, deps.json)
        // are loaded lazily by path after this point, so their hash only guards against a package
        // being swapped or updated between approvals, not against a local actor with write access
        // racing the load (who can already run code as the user). See PluginContentHash.
        var entryHash = PluginContentHash.OfAssembly(image);
        var files = PluginContentHash.OfFolder(dir, entryPath);
        if (files.Hash is null)
            return Result(files.Unreadable ? PluginLoadStatus.Failed : PluginLoadStatus.Rejected, files.Problem ?? "the plugin folder could not be hashed");

        // Verify-only (#294): the author's signature over these same hashes is recorded on the result
        // and handed to the consent callback, but an unsigned or invalid plugin is not refused for it.
        var request = new PluginConsentRequest(manifest, entryHash, files.Hash);
        signature = PluginSignature.Verify(dir, request);
        request = request with { Signature = signature };

        // Last gate before any plugin code is loaded.
        IReadOnlySet<string> granted;
        try
        {
            var decision = _consent(request);
            if (decision is null)
                return Result(PluginLoadStatus.Denied, "the user has not allowed this plugin to run");
            granted = new HashSet<string>(manifest.Capabilities.Where(c => decision.Contains(c, StringComparer.Ordinal)), StringComparer.Ordinal);
        }
        catch (Exception ex)
        {
            return Result(PluginLoadStatus.Failed, Describe("the consent check failed (the plugin was not run)", ex));
        }

        PluginLoadContext? loadContext = null;
        IPluginContext? context = null;
        IEDNexusPlugin? initializing = null;
        var stage = "loading the entry assembly";
        try
        {
            // Vets <entry>.deps.json first: the dependency resolver parses it in native code, where a
            // malformed one aborts the whole process rather than throwing (see PluginDepsJson).
            // Nothing has been created yet, so there is nothing to release on this path.
            loadContext = PluginLoadContext.Create(manifest.Id, entryPath!, out var depsProblem);
            if (loadContext is null)
                return Result(PluginLoadStatus.Rejected, depsProblem!);
            Assembly assembly;
            try
            {
                // From memory, not from the path: LoadFromAssemblyPath keeps the file open (and, on
                // Windows, locked) until the context is collected, which would stop a rebuilt
                // plugin from being copied over a running one and picked up by a reload.
                // (The plugin's own dependency DLLs are still loaded by path and stay locked.)
                // (Consequences: Assembly.Location is empty and there is no PDB; see PLUGIN_FORMAT.md.)
                using var stream = new MemoryStream(image, writable: false);
                assembly = loadContext.LoadFromStream(stream);
            }
            catch (BadImageFormatException)
            {
                return Unloaded(PluginLoadStatus.Rejected, $"entry assembly '{Show(manifest.EntryAssembly)}' is not a valid .NET assembly");
            }

            stage = "resolving the entry type";
            var type = assembly.GetType(manifest.EntryType, throwOnError: false, ignoreCase: false);
            if (CheckEntryType(type, manifest) is { } badType)
                return Unloaded(PluginLoadStatus.Rejected, badType);

            stage = "constructing the entry type";
            var instance = (IEDNexusPlugin)Activator.CreateInstance(type!)!;

            stage = "building the plugin context";
            context = _contextFactory(manifest, granted);

            stage = "Initialize";
            initializing = instance;
            instance.Initialize(context);
            initializing = null;

            var plugin = new LoadedPlugin(manifest, dir, entryPath!, loadContext, instance, context);
            return new PluginLoadResult(dir, manifest, PluginLoadStatus.Loaded, [], plugin, signature);
        }
        catch (Exception ex)
        {
            return Unloaded(PluginLoadStatus.Failed, Describe($"{stage} failed", ex));
        }

        PluginLoadResult Unloaded(PluginLoadStatus status, string reason)
        {
            var reasons = new List<string> { reason };
            try
            {
                // Initialize may have started work before throwing; give the plugin its one
                // chance to stop it before its context goes away.
                if (initializing is not null)
                    TryShutdown(initializing, ShutdownTimeout, reasons);
            }
            finally
            {
                try
                {
                    DisposeContext(context, UnloadTimeout, reasons);
                }
                finally
                {
                    TryUnloadContext(loadContext, reasons);
                }
            }
            return new PluginLoadResult(dir, manifest, status, reasons, null, signature);
        }

        PluginLoadResult Result(PluginLoadStatus status, string reason)
            => new(dir, manifest, status, [reason], null, signature);
    }

    /// <summary>
    /// Resolves <paramref name="entryAssembly"/> inside <paramref name="dir"/> with the same path
    /// rules the installer uses. Returns <see langword="null"/> and sets <paramref name="fullPath"/>
    /// when the file exists inside the folder; otherwise a reason.
    /// </summary>
    internal static string? ResolveEntryAssembly(string dir, string entryAssembly, out string? fullPath)
    {
        fullPath = null;
        // The parser already enforces this for real manifests; re-check so a hand-built manifest
        // cannot name a path outside the plugin folder. This is a lexical check
        // (PluginPathRules.ResolveInside does not resolve links): a symlink or junction someone
        // placed inside the folder by hand is followed. That crosses no trust boundary — whoever
        // can create links in the plugins root can already put any DLL there.
        if (PluginPathRules.CheckRelativePath(entryAssembly) is { } unsafePath)
            return $"entry assembly '{Show(entryAssembly)}' is not a safe relative path: {unsafePath}";
        if (PluginPathRules.ResolveInside(dir, entryAssembly) is not { } resolved)
            return $"entry assembly '{Show(entryAssembly)}' resolves outside the plugin folder";
        if (!File.Exists(resolved))
            return $"entry assembly '{Show(entryAssembly)}' was not found in the plugin folder";
        fullPath = resolved;
        return null;
    }

    private static string? CheckEntryType(Type? type, PluginManifest manifest)
    {
        var contract = typeof(IEDNexusPlugin);
        var entryType = Show(manifest.EntryType);
        if (type is null)
            return $"entry type '{entryType}' was not found in '{Show(manifest.EntryAssembly)}'";
        if (!contract.IsAssignableFrom(type))
        {
            // Same name, different type identity: the plugin defined (or somehow bound) its own copy.
            return type.GetInterfaces().Any(i => i.FullName == contract.FullName)
                ? $"entry type '{entryType}' implements a different {contract.FullName} than the host's (from '{contract.Assembly.GetName().Name}')"
                : $"entry type '{entryType}' does not implement {contract.FullName}";
        }
        if (type.IsAbstract || type.IsInterface || type.ContainsGenericParameters)
            return $"entry type '{entryType}' is abstract or generic and cannot be instantiated";
        if (type.GetConstructor(Type.EmptyTypes) is null)
            return $"entry type '{entryType}' has no public parameterless constructor";
        return null;
    }

    private static string Show(string text) => TextRules.ForDisplay(text, 200);

    /// <summary>
    /// A one-line description of an exception from plugin code. Never throws: see
    /// <see cref="Summarise"/>.
    /// </summary>
    internal static string Describe(string what, Exception ex)
    {
        var (typeName, message) = Summarise(ex);
        return $"{what}: {typeName}: {message}";
    }

    /// <summary>
    /// The type name and message of an exception from plugin code, as plain (sanitised) text.
    /// Never throws: a plugin exception can override <see cref="Exception.Message"/> (or
    /// <see cref="object.ToString"/>) to throw, so neither is read unguarded. Only text is kept:
    /// holding the exception would keep the plugin's types, and so its load context, alive.
    /// </summary>
    internal static (string TypeName, string Message) Summarise(Exception ex)
    {
        string typeName = "an exception";
        try
        {
            if (ex is TargetInvocationException { InnerException: { } inner })
                ex = inner;
            typeName = TextRules.ForDisplay(ex.GetType().FullName, 200);
            try
            {
                var message = TextRules.ForDisplay(ex.Message);
                // The runtime wraps the reason an assembly could not be bound (our own load
                // context's explanation, for one) in a generic FileLoad/FileNotFound exception.
                if (ex is FileLoadException or FileNotFoundException && ex.InnerException is { } cause)
                    message += " (cause: " + TextRules.ForDisplay(cause.Message) + ")";
                return (typeName, message);
            }
            catch
            {
                return (typeName, $"<message unavailable: {typeName}>");
            }
        }
        catch
        {
            return (typeName, "<message unavailable>");
        }
    }

    /// <summary>
    /// Calls <see cref="IEDNexusPlugin.Shutdown"/> on a dedicated worker thread and waits up to
    /// <paramref name="timeout"/> for it, recording (never throwing) a failure. Returns
    /// <see langword="true"/> (and records why) when it had not returned in time: the plugin's code is
    /// then still executing. The worker is a background thread that owns a private result holder, so
    /// a late return or exception can neither fault unobserved nor touch <paramref name="errors"/> or
    /// any other host state that has moved on.
    /// </summary>
    internal static bool TryShutdown(IEDNexusPlugin instance, TimeSpan timeout, List<string> errors)
    {
        var call = new ShutdownCall();
        var worker = new Thread(() =>
        {
            try
            {
                instance.Shutdown();
            }
            catch (Exception ex)
            {
                call.Error = Describe("Shutdown threw", ex);   // text only: never hold the exception
            }
        })
        {
            IsBackground = true,
            Name = "EDNexus plugin Shutdown",
        };
        try
        {
            worker.Start();
        }
        catch (Exception ex)
        {
            errors.Add(Describe("Shutdown could not be started", ex));
            return false;
        }

        if (worker.Join(timeout))
        {
            // Join returning true makes the worker's write to Error visible here.
            if (call.Error is { } error)
                errors.Add(error);
            return false;
        }
        errors.Add($"stuck shutdown: Shutdown did not return within {timeout.TotalSeconds:0.##}s, "
            + "so the plugin's code is still executing and its load context cannot be fully unloaded until it returns");
        return true;
    }

    /// <summary>What a <see cref="TryShutdown"/> worker reports; only read after the worker was joined.</summary>
    private sealed class ShutdownCall
    {
        public string? Error;
    }

    /// <summary>
    /// Unloads <paramref name="loadContext"/>, recording (never throwing) a failure.
    /// <see cref="System.Runtime.Loader.AssemblyLoadContext.Unload"/> raises the context's
    /// <c>Unloading</c> event synchronously, and plugin code can subscribe to it and throw.
    /// </summary>
    internal static void TryUnloadContext(PluginLoadContext? loadContext, List<string> errors)
    {
        if (loadContext is null)
            return;
        try
        {
            loadContext.Unload();
        }
        catch (Exception ex)
        {
            errors.Add(Describe("unloading the load context failed", ex));
            // The runtime raises Unloading before it starts the unload, and only once; a handler
            // that threw has aborted this attempt, so a second call finishes the unload without
            // running plugin handlers again.
            try
            {
                loadContext.Unload();
            }
            catch (Exception retry)
            {
                errors.Add(Describe("unloading the load context failed again", retry));
            }
        }
    }

    /// <summary>
    /// Disposes <paramref name="context"/> when it is disposable, recording (never throwing) a
    /// failure, then, when it is an <see cref="IPluginSessionControl"/>, waits up to
    /// <paramref name="waitTimeout"/> for the plugin's in-flight handlers to return. Returns
    /// <see langword="true"/> (and records why) when one is still running: plugin code is then still
    /// on a thread's stack and its load context cannot finish unloading.
    /// </summary>
    internal static bool DisposeContext(IPluginContext? context, TimeSpan waitTimeout, List<string> errors)
    {
        if (context is IDisposable disposable)
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception ex)
            {
                errors.Add(Describe("disposing the plugin context failed", ex));
            }
        }

        if (context is not IPluginSessionControl control)
            return false;
        try
        {
            if (control.WaitForExit(waitTimeout))
                return false;
            errors.Add($"stuck handler: a plugin event handler was still running {waitTimeout.TotalSeconds:0.##}s after the plugin was released, "
                + "so its code is still executing and its load context cannot be fully unloaded until that handler returns");
        }
        catch (Exception ex)
        {
            errors.Add(Describe("waiting for the plugin's event handlers failed", ex));
            return false;   // unknown, not observed to be stuck; the error above keeps the unload from reading as clean
        }
        return true;
    }
}
