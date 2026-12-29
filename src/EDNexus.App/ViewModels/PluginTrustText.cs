namespace EDNexus.App.ViewModels;

/// <summary>
/// What approving a plugin means, in the words every install and approval surface shows. Kept in one
/// place so they cannot drift: a permission gates only the API EDNexus hands to a plugin
/// (<see cref="EDNexus.Plugins.Abstractions.IPluginContext"/>), while its code runs in-process with
/// everything the app can reach.
/// </summary>
public static class PluginTrustText
{
    /// <summary>The trust model, shown above the plugin list.</summary>
    public const string Summary =
        "A plugin you allow runs inside EDNexus and is not sandboxed: it can reach anything EDNexus can on this computer, "
        + "including your files and the network. Permissions only control what EDNexus itself gives a plugin, such as journal "
        + "events and commander state; leaving one unticked does not stop its code from getting the same data another way. "
        + "Allow a plugin only if you trust its author and where you got it.";

    /// <summary>How approval works, shown under <see cref="Summary"/>.</summary>
    public const string Approval =
        "A plugin runs only after you allow it here. Changing any of its files (an update included) asks for your approval again. "
        + "Changes here apply immediately.";

    /// <summary>Heading over one plugin's permission tick boxes.</summary>
    public const string PermissionsHeading = "PERMISSIONS IT ASKS EDNEXUS FOR";

    /// <summary>Shown beside each plugin's approve button, whether or not the plugin asks for any permission.</summary>
    public const string ApproveNote =
        "Permissions limit what EDNexus gives this plugin, not what its code can do on your computer. Allow it only if you trust its author.";

    /// <summary>The approve button's tooltip.</summary>
    public const string ApproveTip =
        "Approves these exact files to run inside EDNexus, gives the plugin the ticked permissions, and starts it now";
}
