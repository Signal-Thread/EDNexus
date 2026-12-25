using System.Net.Mail;
using System.Reflection;
using Nexus.Core;
using Nexus.Core.Telemetry;
using Sentry;

namespace Nexus.UI.Telemetry;

/// <summary>What became of a message the user sent.</summary>
public enum FeedbackResult
{
    /// <summary>Sentry accepted it.</summary>
    Sent,

    /// <summary>It did not arrive (no network, Sentry down or refusing it); the reason is in the log. Worth trying again.</summary>
    Failed,

    /// <summary>This build has no DSN, so there is nowhere to send it.</summary>
    NotConfigured,
}

/// <summary>
/// Sends what the user wrote in <see cref="Views.FeedbackWindow"/> to Sentry. Pressing Send is the consent, so it works
/// whether or not they agreed to crash reports or usage statistics. For the same reason it never touches the client those
/// use (<see cref="CrashReporter"/>): each message gets a client of its own that carries only the message, the email address
/// if one was given, the app and its version, and the operating system. No install id, breadcrumbs or logs.
/// </summary>
public sealed class FeedbackSender
{
    /// <summary>The longest message Sentry accepts.</summary>
    public const int MaxMessageLength = 4096;

    private readonly AppIdentity _identity;
    private readonly string? _dsn;
    private readonly string _release;
    private readonly TimeSpan _timeout;

    /// <summary>Send as <paramref name="identity"/>, with the DSN and version of its assembly <paramref name="app"/>.</summary>
    public FeedbackSender(AppIdentity identity, Assembly app)
        : this(identity, SentryConfig.ResolveDsn(identity, app), app.GetName().Version?.ToString() ?? "0.0.0", TimeSpan.FromSeconds(20)) { }

    internal FeedbackSender(AppIdentity identity, string? dsn, string release, TimeSpan timeout)
    {
        _identity = identity;
        _dsn = dsn;
        _release = release;
        _timeout = timeout;
    }

    /// <summary>The app the feedback is about.</summary>
    public AppIdentity Identity => _identity;

    /// <summary>False: this build has nowhere to send feedback.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_dsn);

    /// <summary>Whether <paramref name="email"/> can be replied to. Sentry refuses feedback with a malformed address.</summary>
    public static bool IsValidEmail(string email)
        => MailAddress.TryCreate(email, out var parsed) && parsed.Address == email && parsed.Host.Contains('.');

    /// <summary>
    /// Send <paramref name="message"/> and wait until Sentry has answered, so the user can be told the truth about it.
    /// </summary>
    /// <param name="message">What the user wrote. Sent as it is.</param>
    /// <param name="email">Where to reply, or null.</param>
    public async Task<FeedbackResult> SendAsync(string message, string? email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        if (!IsConfigured) return FeedbackResult.NotConfigured;

        try
        {
            // The SDK sends in the background and swallows failures; only its HTTP handler sees the answer.
            var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var options = new SentryOptions
            {
                Dsn = _dsn,
                SendDefaultPii = false,
                ReportAssembliesMode = ReportAssembliesMode.None,   // the list of loaded files, plugins included
                AttachStacktrace = false,
                Release = _release,
                Environment = "production",
                CreateHttpMessageHandler = () => new AnswerHandler(answer),
            };
            options.SetBeforeSendFeedback(KeepOnlyWhatTheFormSays);

            using var client = new SentryClient(options);
            var scope = new Scope(options);
            scope.SetTag("app", _identity.Name);   // the apps share a Sentry project
            client.CaptureFeedback(new SentryFeedback(message, email), out var captured, scope);
            if (captured != CaptureFeedbackResult.Success)
                throw new InvalidOperationException($"The Sentry SDK did not take the feedback: {captured}");

            await answer.Task.WaitAsync(_timeout).ConfigureAwait(false);
            System.Diagnostics.Trace.TraceInformation("Feedback: sent");
            return FeedbackResult.Sent;
        }
        catch (Exception ex)
        {
            Failures.Report("Feedback: send", ex);
            return FeedbackResult.Failed;
        }
    }

    // The SDK adds details of the PC (memory, language, time zone, runtime) that the form does not mention.
    internal static SentryEvent KeepOnlyWhatTheFormSays(SentryEvent e)
    {
        e.ServerName = null;
        e.User = new SentryUser();
        foreach (var key in e.Contexts.Keys.Where(k => k is not ("feedback" or "os" or "trace")).ToArray())
            e.Contexts.Remove(key);
        return e;
    }

    /// <summary>Passes the request on and reports how it was answered.</summary>
    private sealed class AnswerHandler(TaskCompletionSource answer) : DelegatingHandler(new HttpClientHandler())
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            try
            {
                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) answer.TrySetResult();
                else answer.TrySetException(new HttpRequestException($"Sentry answered {(int)response.StatusCode}", null, response.StatusCode));
                return response;
            }
            catch (Exception ex)
            {
                answer.TrySetException(ex);
                throw;
            }
        }
    }
}
