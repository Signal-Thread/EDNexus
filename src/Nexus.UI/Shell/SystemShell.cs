using System.ComponentModel;
using System.Diagnostics;
using Nexus.Core.Telemetry;

namespace Nexus.UI.Shell;

/// <summary>Opens links, folders and files with whatever the operating system has registered for them.</summary>
public static class SystemShell
{
    // ERROR_CANCELLED: the user said no to the elevation prompt, so there is nothing to tell them.
    private const int CancelledByUser = 1223;
    private const int MaxShownTarget = 200;

    /// <summary>
    /// Opens <paramref name="target"/>. Never throws: when it does not work the user is told, with the address or
    /// path, so they can open it themselves. True when it was opened.
    /// </summary>
    /// <param name="target">A URL, folder or file.</param>
    /// <param name="what">What it is, to complete "Could not open ...": "the logs folder".</param>
    public static bool Open(string target, string what)
    {
        var area = $"Open {what}";
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
            UserPrompts.Clear(area);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == CancelledByUser)
        {
            Failures.Report(area, ex, FailureKind.UserAction);
            return false;
        }
        catch (Exception ex)
        {
            // Some links carry a whole ship loadout; that is no use to read.
            var where = target.Length <= MaxShownTarget ? $" You can open it yourself: {target}" : "";
            Failures.Prompt(area, $"Could not open {what}.{where}", ex);
            return false;
        }
    }
}
