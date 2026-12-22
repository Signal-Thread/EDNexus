using Avalonia.Controls;

namespace Nexus.UI.Views;

/// <summary>What the dashboard shows in place of a popped-out card: its title and a way to dock it back.</summary>
public partial class PoppedOutRow : UserControl
{
    /// <summary>Creates the row; its data context is the card.</summary>
    public PoppedOutRow() => InitializeComponent();
}
