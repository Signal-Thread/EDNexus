using SignalThread.Elite.Journal;

namespace EDNexus.Core.Journal;

/// <summary>
/// Keeps <c>EDNEXUS_JOURNAL_DIR</c> working. The variable that points at a non-standard journal folder is now
/// <see cref="JournalPaths.OverrideEnvVar"/>, named after the game because the library that reads it isn't only EDNexus's.
/// </summary>
public static class LegacyJournalFolder
{
    /// <summary>The name EDNexus used before.</summary>
    public const string EnvVar = "EDNEXUS_JOURNAL_DIR";

    /// <summary>
    /// Copies the old variable to the new one for this process, unless the new one is set. Call it first thing at
    /// startup, before anything looks for the journal folder.
    /// </summary>
    public static void Apply() => Apply(Environment.GetEnvironmentVariable, Environment.SetEnvironmentVariable);

    internal static void Apply(Func<string, string?> get, Action<string, string?> set)
    {
        if (string.IsNullOrWhiteSpace(get(JournalPaths.OverrideEnvVar)) && get(EnvVar) is { } old && !string.IsNullOrWhiteSpace(old))
            set(JournalPaths.OverrideEnvVar, old);
    }
}
