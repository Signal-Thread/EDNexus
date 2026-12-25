namespace Nexus.Core.Telemetry;

/// <summary>Something only the user can put right.</summary>
/// <param name="Key">Identifies the problem, so it is shown once and can be taken down when it is fixed.</param>
/// <param name="Message">What went wrong and what to do about it.</param>
public sealed record UserPrompt(string Key, string Message);

/// <summary>
/// The problems currently waiting for the user, for the main window to show. Raised through
/// <see cref="Failures.Prompt"/>. Thread-safe.
/// </summary>
public static class UserPrompts
{
    private static readonly object Gate = new();
    private static readonly List<UserPrompt> Open = [];

    // Dismissed problems stay quiet for the session, until they are fixed and come back.
    private static readonly HashSet<string> Dismissed = new(StringComparer.Ordinal);

    /// <summary>Raised, on any thread, when <see cref="Current"/> changes.</summary>
    public static event Action? Changed;

    /// <summary>What is waiting for the user, oldest first.</summary>
    public static IReadOnlyList<UserPrompt> Current
    {
        get { lock (Gate) return Open.ToArray(); }
    }

    /// <summary>Shows a problem, or updates the message of one already shown. True when it was not showing before.</summary>
    internal static bool Raise(string key, string message)
    {
        bool isNew;
        lock (Gate)
        {
            if (Dismissed.Contains(key)) return false;
            var prompt = new UserPrompt(key, message);
            var at = Open.FindIndex(p => p.Key == key);
            if (at >= 0 && Open[at] == prompt) return false;
            isNew = at < 0;
            if (isNew) Open.Add(prompt);
            else Open[at] = prompt;
        }
        Changed?.Invoke();
        return isNew;
    }

    /// <summary>The problem is fixed: take it down, and show it again if it comes back.</summary>
    public static void Clear(string key)
    {
        bool removed;
        lock (Gate)
        {
            Dismissed.Remove(key);
            removed = Open.RemoveAll(p => p.Key == key) > 0;
        }
        if (removed) Changed?.Invoke();
    }

    /// <summary>The user has seen it: take it down and stay quiet about it until it is fixed.</summary>
    public static void Dismiss(string key)
    {
        lock (Gate)
        {
            if (Open.RemoveAll(p => p.Key == key) == 0) return;
            Dismissed.Add(key);
        }
        Changed?.Invoke();
    }
}
