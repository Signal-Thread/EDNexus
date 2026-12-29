using EDNexus.Core.Settings;
using Nexus.Core.Telemetry;

namespace EDNexus.Core.Twitch;

/// <summary>
/// A snapshot of the current Twitch session, safe to read from a UI thread without touching
/// <see cref="AppSettings"/> directly.
/// </summary>
public sealed record TwitchSessionState(bool LoggedIn, string? Username, string? ChannelId);

/// <summary>
/// Owns the desktop side of the EBS-mediated Twitch login flow: builds the EBS's authorization URL,
/// opens the commander's browser, runs a temporary loopback listener for the redirect, exchanges the
/// resulting code (with PKCE) for the EBS's long-lived opaque token, and persists it via
/// <see cref="SettingsStore"/> (the same convention as the Inara API key).
/// </summary>
/// <remarks>
/// Standalone by design — this does not depend on the journal bus, <c>EngineHost</c>, or any UI. The
/// desktop app never talks to <c>*.twitch.tv</c> directly: the EBS is the registered Twitch
/// application and performs the real Twitch OAuth handshake server-side, so there is no client-side
/// Twitch token refresh here — the EBS keeps the underlying Twitch grant alive on its own. If the EBS
/// ever reports the token as no longer valid (e.g. the commander revoked access on Twitch), the
/// caller should treat that the same as "logged out" and prompt <see cref="LoginAsync"/> again.
/// Call it on the thread that edits the settings: it stays there across its waits, because it changes
/// and saves the shared <see cref="AppSettings"/> after them.
/// </remarks>
public sealed class TwitchAuthService
{
    /// <summary>The <see cref="UserPrompts"/> key of "sign in to Twitch again"; taken down by signing in or out.</summary>
    internal const string SignInPrompt = "Twitch: sign-in refused";

    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly TwitchOAuthOptions _options;
    private readonly IEbsAuthApiClient _api;
    private readonly IBrowserLauncher _browser;
    private readonly IOAuthCallbackListener _listener;
    private readonly EbsCleanupQueue? _cleanup;
    private long _sessionIntent;

    /// <param name="cleanup">
    /// Where a revoke the EBS did not acknowledge goes to be retried. Without one, a failed revoke
    /// leaves the token valid on the EBS and the card on the air.
    /// </param>
    public TwitchAuthService(
        AppSettings settings,
        SettingsStore store,
        TwitchOAuthOptions options,
        IEbsAuthApiClient? api = null,
        IBrowserLauncher? browser = null,
        IOAuthCallbackListener? listener = null,
        EbsCleanupQueue? cleanup = null)
    {
        _cleanup = cleanup;
        _settings = settings;
        _store = store;
        _options = options;
        _api = api ?? new EbsAuthApiClient();
        _browser = browser ?? new SystemBrowserLauncher();
        _listener = listener ?? new LoopbackOAuthCallbackListener();
    }

    private TwitchSettings Twitch => _settings.Twitch;

    /// <summary>
    /// Prevents an in-flight sign-in from committing after this service is superseded by a new backend binding.
    /// The eventual unused token is revoked against this service's original backend.
    /// </summary>
    public void InvalidatePendingSignIn() => Interlocked.Increment(ref _sessionIntent);

    /// <summary>True once a broadcaster identity and EBS-issued token are on file.</summary>
    public bool IsLoggedIn => !string.IsNullOrWhiteSpace(Twitch.Token) && !string.IsNullOrWhiteSpace(Twitch.ChannelId);

    /// <summary>The current EBS-issued bearer token, if logged in.</summary>
    public string? Token => IsLoggedIn ? Twitch.Token : null;

    /// <summary>A UI/consumer-friendly snapshot of the current session.</summary>
    public TwitchSessionState State => new(IsLoggedIn, Twitch.Username, Twitch.ChannelId);

    /// <summary>
    /// Runs the full desktop↔EBS login flow: opens the browser to the EBS's authorization page
    /// (which in turn drives the real Twitch consent flow), waits on a temporary loopback listener
    /// for the redirect, exchanges the resulting code (with PKCE) for the EBS's long-lived token, and
    /// persists the result. Never throws for flow failures (cancellation, denial, timeout, transport
    /// errors) — those come back as a non-success <see cref="TwitchAuthResult"/>.
    /// </summary>
    public async Task<TwitchAuthResult> LoginAsync(CancellationToken ct = default)
    {
        // The code, the PKCE verifier and the token the EBS answers with would all cross in cleartext.
        if (!TwitchOAuthOptions.IsSecureEbsUrl(_options.EbsBaseUrl))
            return TwitchAuthResult.Failed(TwitchAuthStatus.Error, TwitchOAuthOptions.InsecureEbsUrlMessage);

        var intent = Interlocked.Increment(ref _sessionIntent);
        var backend = Twitch.EbsBaseUrl;
        var verifier = PkceUtility.GenerateCodeVerifier();
        var challenge = PkceUtility.ComputeCodeChallenge(verifier);
        var state = PkceUtility.GenerateState();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_options.LoginTimeout);

        // Listening is confirmed before the browser opens: a redirect that arrives before anything
        // is bound is lost, and a bind failure has to be reported rather than leave the commander
        // approving a login that can never complete.
        IOAuthCallbackSession session;
        try
        {
            session = _listener.Listen(new Uri(_options.RedirectUri), state, timeoutCts.Token);
        }
        catch (Exception ex)
        {
            Failures.Report("Twitch: sign in", ex);
            return TwitchAuthResult.Failed(TwitchAuthStatus.Error, $"Could not start the local OAuth callback listener: {ex.Message}");
        }

        // The redirect actually bound, which is not the configured one if its port was taken.
        string redirectUri;
        IReadOnlyDictionary<string, string> callback;
        // Disposed as soon as the callback is in (or the attempt fails), so the port is free again
        // whatever went wrong — including the browser failing to open.
        using (session)
        {
            redirectUri = session.RedirectUri.ToString();
            try
            {
                _browser.Open(BuildAuthorizeUrl(redirectUri, challenge, state));
            }
            catch (Exception ex)
            {
                Failures.Report("Twitch: sign in", ex);
                return TwitchAuthResult.Failed(TwitchAuthStatus.Error, $"Could not open the default browser: {ex.Message}");
            }

            try
            {
                callback = await session.Callback;
            }
            catch (OperationCanceledException)
            {
                return ct.IsCancellationRequested
                    ? TwitchAuthResult.Failed(TwitchAuthStatus.Cancelled)
                    : TwitchAuthResult.Failed(TwitchAuthStatus.Timeout);
            }
            catch (Exception ex)
            {
                Failures.Report("Twitch: sign in", ex);
                return TwitchAuthResult.Failed(TwitchAuthStatus.Error, ex.Message);
            }
        }

        if (callback.TryGetValue("error", out var error))
        {
            var denied = string.Equals(error, "access_denied", StringComparison.OrdinalIgnoreCase);
            var message = callback.GetValueOrDefault("error_description", error);
            return TwitchAuthResult.Failed(denied ? TwitchAuthStatus.Denied : TwitchAuthStatus.Error, message);
        }

        if (!callback.TryGetValue("state", out var returnedState) || !string.Equals(returnedState, state, StringComparison.Ordinal))
            return TwitchAuthResult.Failed(TwitchAuthStatus.Error, "State mismatch on the OAuth callback — aborting to be safe.");

        if (!callback.TryGetValue("code", out var code) || string.IsNullOrWhiteSpace(code))
            return TwitchAuthResult.Failed(TwitchAuthStatus.Error, "The EBS did not return an authorization code.");

        try
        {
            var token = await _api.ExchangeCodeAsync(_options.TokenEndpoint, code, verifier, redirectUri, ct);
            var sameBackend = string.Equals(backend, Twitch.EbsBaseUrl, StringComparison.OrdinalIgnoreCase);
            if (!sameBackend || intent != Interlocked.Read(ref _sessionIntent) || ct.IsCancellationRequested)
            {
                // The returned bearer belongs to the EBS we started with, not the address in
                // Settings now. Nor should a late response bring back an already ended session.
                // Keep any newer matching token in use; otherwise revoke only the unused token.
                if (!sameBackend || !string.Equals(Twitch.Token, token.Token, StringComparison.Ordinal))
                {
                    if (_cleanup is not null)
                        _cleanup.Enqueue(EbsCleanupKind.Revoke, _options.RevokeEndpoint, token.Token);
                    else
                    {
                        using var revokeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        try { await _api.RevokeAsync(_options.RevokeEndpoint, token.Token, revokeTimeout.Token); }
                        catch (Exception ex) { Failures.Report("Twitch: discard superseded sign-in", ex); }
                    }
                }

                return TwitchAuthResult.Failed(TwitchAuthStatus.Cancelled, "The sign-in was superseded or its backend changed.");
            }
            Persist(token);
            return TwitchAuthResult.Ok(token.Username, token.ChannelId);
        }
        catch (EbsAuthApiException ex)
        {
            // A 4xx is a refused sign-in (the code expired or was already used): signing in again fixes it.
            Failures.Report("Twitch: sign in", ex, ex.StatusCode is >= 400 and < 500 ? FailureKind.UserAction : null);
            return TwitchAuthResult.Failed(TwitchAuthStatus.Error, ex.Message);
        }
        catch (OperationCanceledException)
        {
            return TwitchAuthResult.Failed(TwitchAuthStatus.Cancelled);
        }
    }

    /// <summary>
    /// Ends the local session and publishing at once, records its revoke before sending it, and
    /// asks the EBS to take the card off the air. A later sign-in is independent: no continuation
    /// of this sign-out clears its settings or disables a fresh opt-in.
    /// </summary>
    public async Task LogoutAsync(CancellationToken ct = default)
    {
        InvalidatePendingSignIn();
        var token = Twitch.Token;
        var endpoint = _options.RevokeEndpoint;
        var shouldRevoke = !string.IsNullOrWhiteSpace(token) && TwitchOAuthOptions.IsSecureEbsUrl(endpoint);

        // Stop new publishes before the network wait. Save the cleared session and its cleanup
        // entry together so a crash during the revoke can still be repaired on next launch.
        Twitch.StreamCardEnabled = false;
        Twitch.Token = null;
        Twitch.ChannelId = null;
        Twitch.Username = null;
        var entry = shouldRevoke ? _cleanup?.Enqueue(EbsCleanupKind.Revoke, endpoint, token!) : null;
        _store.Save(_settings);
        UserPrompts.Clear(SignInPrompt);

        if (!shouldRevoke) return;
        try
        {
            if (_cleanup is not null) await _cleanup.WhenWrittenAsync(ct);
            await _api.RevokeAsync(endpoint, token!, ct);
            if (entry is not null) _cleanup!.CompleteRevoke(entry);
        }
        catch (Exception ex)
        {
            // Already recorded, including cancellation and failures before a response.
            Failures.Report("Twitch: sign out", ex);
        }
    }

    private void Persist(EbsTokenResponse token)
    {
        Twitch.Token = token.Token;
        Twitch.ChannelId = token.ChannelId;
        Twitch.Username = token.Username;
        _store.Save(_settings);
        UserPrompts.Clear(SignInPrompt);
    }

    private string BuildAuthorizeUrl(string redirectUri, string codeChallenge, string state) =>
        $"{_options.AuthorizeEndpoint}" +
        $"?redirect_uri={Uri.EscapeDataString(redirectUri)}" +
        $"&response_type=code" +
        $"&state={Uri.EscapeDataString(state)}" +
        $"&code_challenge={Uri.EscapeDataString(codeChallenge)}" +
        $"&code_challenge_method=S256";
}
