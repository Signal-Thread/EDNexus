using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexus.Core;
using Nexus.UI.Shell;
using Nexus.UI.Telemetry;

namespace Nexus.UI.Views;

/// <summary>
/// The form behind "Send feedback" in both apps: a message and, for a reply, an email address. It says what is sent, and
/// what the user typed stays in it until it has arrived.
/// </summary>
public partial class FeedbackWindow : Window
{
    private readonly FeedbackSender? _sender;

    /// <summary>For the XAML previewer only.</summary>
    public FeedbackWindow() => InitializeComponent();

    /// <summary>Send through <paramref name="sender"/>.</summary>
    /// <param name="sender">Who sends it, and which app it is about.</param>
    /// <param name="neverSent">The end of "It does not include ...": what this app's users would worry about.</param>
    public FeedbackWindow(FeedbackSender sender, string neverSent) : this()
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
        AppWindows.UseAppIcon(this);
        MessageBox.MaxLength = FeedbackSender.MaxMessageLength;
        SentText.Text = $"Send passes on what you write here, your email address if you give one, the {sender.Identity.Name} version and "
            + $"your operating system. It goes to Sentry, the service that collects our error reports. It does not include {neverSent}.";
        MessageBox.TextChanged += (_, _) => UpdateSendButton();
        UpdateSendButton();
        if (sender.IsConfigured)
            EmailBox.TextChanged += (_, _) => ShowStatus(null);   // the complaint about the address, once it is being corrected
        else
            ShowStatus("This build has no Sentry project configured, so it can't send feedback. Please use GitHub instead.");
        Opened += (_, _) => MessageBox.Focus();
    }

    /// <summary>The page to start a public issue on instead.</summary>
    internal static string IssuesUrl(AppIdentity identity) => $"https://github.com/{identity.Repository}/issues/new/choose";

    private void UpdateSendButton()
        => SendButton.IsEnabled = _sender?.IsConfigured == true && !string.IsNullOrWhiteSpace(MessageBox.Text);

    private void ShowStatus(string? text)
    {
        StatusLine.Text = text;
        StatusLine.IsVisible = text is not null;
    }

    private void OnSend(object? sender, RoutedEventArgs e) => SendAsync().Forget("Feedback: send");

    internal async Task SendAsync()
    {
        if (_sender is null || string.IsNullOrWhiteSpace(MessageBox.Text)) return;

        var email = EmailBox.Text?.Trim();
        if (string.IsNullOrEmpty(email)) email = null;
        else if (!FeedbackSender.IsValidEmail(email))
        {
            ShowStatus("That email address doesn't look right. Correct it, or leave it empty.");
            EmailBox.Focus();
            return;
        }

        ShowStatus(null);
        SendButton.IsEnabled = MessageBox.IsEnabled = EmailBox.IsEnabled = false;
        SendButton.Content = "Sending...";
        var result = await _sender.SendAsync(MessageBox.Text.Trim(), email);
        SendButton.Content = "Send";
        MessageBox.IsEnabled = EmailBox.IsEnabled = true;
        UpdateSendButton();

        if (result != FeedbackResult.Sent)
        {
            ShowStatus("It could not be sent. Check your internet connection and try again, or use GitHub instead.");
            return;
        }
        ThanksText.Text = email is null
            ? "You left no email address, so we can't reply, but we will read it."
            : $"If we have a question or an answer, we will write to {email}.";
        FormPanel.IsVisible = false;
        ThanksPanel.IsVisible = true;
        DoneButton.Focus();
    }

    private void OnOpenGitHub(object? sender, RoutedEventArgs e)
    {
        if (_sender is not null) SystemShell.Open(IssuesUrl(_sender.Identity), "the GitHub issue page");
    }

    private void OnOpenPrivacyPolicy(object? sender, RoutedEventArgs e)
    {
        if (_sender is not null) AppWindows.OpenPrivacyPolicy(_sender.Identity);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
