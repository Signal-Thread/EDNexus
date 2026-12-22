using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Nexus.UI.Views;

namespace Nexus.UI.Dashboard;

/// <summary>
/// The slim row the dashboard shows in place of a card that is in its own window. Put it first in the card host's
/// data templates, so it is chosen over the card's own.
/// </summary>
public sealed class PoppedOutCardTemplate : IDataTemplate
{
    /// <inheritdoc />
    public bool Match(object? data) => data is DashboardCard { IsPoppedOut: true };

    /// <inheritdoc />
    public Control Build(object? param) => new PoppedOutRow();
}
