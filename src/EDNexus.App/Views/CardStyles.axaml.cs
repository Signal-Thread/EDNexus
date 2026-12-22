using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace EDNexus.App.Views;

/// <summary>The Elite-only card styles, as an object a pop-out window can be given.</summary>
public partial class CardStyles : Styles
{
    /// <summary>Loads the styles.</summary>
    public CardStyles() => AvaloniaXamlLoader.Load(this);
}
