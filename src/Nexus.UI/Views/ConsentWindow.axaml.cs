using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Nexus.UI.Views;

/// <summary>The wording of one opt-in prompt: what is asked, what would be sent, and what never is. Each app writes its own.</summary>
/// <param name="Title">Window title, e.g. "Help improve EDNexus".</param>
/// <param name="Heading">The question.</param>
/// <param name="Body">What the opt-in is for and that it is off unless turned on.</param>
/// <param name="Sent">What would be sent, one bullet per line.</param>
/// <param name="NeverSent">What is never sent, one bullet per line.</param>
/// <param name="EnableLabel">The opt-in button.</param>
public sealed record ConsentPrompt(string Title, string Heading, string Body, string Sent, string NeverSent, string EnableLabel);

/// <summary>Asks for one opt-in (crash reports, usage statistics). Closes with true (enable) or false (decline).</summary>
public partial class ConsentWindow : Window
{
    /// <summary>For the XAML previewer only: an empty prompt.</summary>
    public ConsentWindow() : this(new ConsentPrompt("", "", "", "", "", "Enable")) { }

    /// <summary>Show <paramref name="prompt"/>.</summary>
    public ConsentWindow(ConsentPrompt prompt)
    {
        InitializeComponent();
        AppWindows.UseAppIcon(this);
        Title = prompt.Title;
        HeadingText.Text = prompt.Heading;
        BodyText.Text = prompt.Body;
        SentText.Text = prompt.Sent;
        NeverSentText.Text = prompt.NeverSent;
        EnableButton.Content = prompt.EnableLabel;
    }

    private void OnOpenPrivacyPolicy(object? sender, RoutedEventArgs e) => AppWindows.OpenPrivacyPolicy();
    private void OnEnable(object? sender, RoutedEventArgs e) => Close(true);
    private void OnDecline(object? sender, RoutedEventArgs e) => Close(false);
}
