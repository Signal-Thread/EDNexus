using System.Diagnostics;
using VerseNexus.App.Services;

namespace VerseNexus.App.ViewModels;

// The in-game overlay HUD: the dashboard's live picture as a panel (ScOverlayContent), drawn by the shared
// overlay window, shown only while Star Citizen (or VerseNexus) is in front unless that is switched off.
public sealed partial class MainWindowViewModel
{
    private readonly ScOverlayAlerts _overlayAlerts = new();

    /// <summary>
    /// Flashes <paramref name="text"/> at the top of the overlay for about <see cref="ScOverlayAlerts.DefaultLifetime"/>
    /// (8 s), e.g. alongside a spoken alert. Safe from any thread.
    /// </summary>
    public void ShowStarCitizenAlert(string text) => _overlayAlerts.Add(text);

    /// <summary>Called once from <see cref="Start"/>: shows the overlay when it is switched on.</summary>
    private void StartOverlay()
    {
        if (_boot.Settings.Overlay.Enabled) _boot.Overlay.Show();
        UpdateOverlay();
    }

    /// <summary>Per refresh tick (UI thread).</summary>
    private void UpdateOverlay()
    {
        if (!_boot.Settings.Overlay.Enabled) return;
        try
        {
            var sc = StarCitizen;
            _boot.Overlay.Update(ScOverlayContent.BuildPanel(sc.OverlaySnapshot, sc.OverlaySession, _overlayAlerts.Current(),
                _boot.Settings.OverlayShowsNetwork));
        }
        catch (Exception ex)
        {
            // An odd frame must not take the 250 ms tick down.
            Trace.TraceWarning("Overlay update failed: " + ex.Message);
        }
    }

    private void StopOverlay()
    {
        _overlayAlerts.Clear();
        _boot.Overlay.Hide();
    }
}
