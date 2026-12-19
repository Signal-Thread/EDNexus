using System.Diagnostics;
using EDNexus.App.Services.StarCitizen;
using EDNexus.Core.Overlay.Widgets;

namespace EDNexus.App.ViewModels;

// EXPERIMENTAL Star Citizen mode: the in-game overlay HUD. While in SC mode the overlay window shows the SC
// panel (ScOverlayContent) instead of the Elite lines, the Elite widgets are hidden, and "only while the game
// is in front" follows StarCitizen.exe instead of Elite. Leaving SC mode hands the overlay back to Elite.
public sealed partial class MainWindowViewModel
{
    private readonly ScOverlayAlerts _scOverlayAlerts = new();
    private bool _scOverlayActive;

    /// <summary>
    /// Flashes <paramref name="text"/> at the top of the Star Citizen overlay for about
    /// <see cref="ScOverlayAlerts.DefaultLifetime"/> (8 s), e.g. alongside a spoken alert. Safe from any thread.
    /// Outside Star Citizen mode nothing draws it, and it has expired by the time SC mode could.
    /// </summary>
    public void ShowStarCitizenAlert(string text) => _scOverlayAlerts.Add(text);

    /// <summary>Called once from <c>StartStarCitizenMode</c>: takes the overlay over at once if the app starts in SC mode.</summary>
    private void StartStarCitizenOverlay() => UpdateStarCitizenOverlay();

    /// <summary>Per refresh tick (UI thread), from <c>RefreshStarCitizen</c>.</summary>
    private void UpdateStarCitizenOverlay()
    {
        try
        {
            if (!IsStarCitizenMode)
            {
                if (_scOverlayActive) StopStarCitizenOverlay();
                return;
            }

            if (!_scOverlayActive)
            {
                _scOverlayActive = true;
                _boot.Overlay.SetGameProcessNames(ScOverlayContent.GameProcessNames);
                _boot.Overlay.UpdateWidgets(OverlayWidgetFrame.Empty); // the Elite widgets have nothing to say here
            }

            if (!_boot.Settings.Overlay.Enabled) return;
            var sc = _starCitizen;
            _boot.Overlay.Update(ScOverlayContent.Build(sc?.OverlaySnapshot, sc?.OverlaySession, _scOverlayAlerts.Current(),
                _boot.Settings.StarCitizen.OverlayShowsNetwork));
        }
        catch (Exception ex)
        {
            // An odd frame must not take the 250 ms tick down.
            Trace.TraceWarning("Star Citizen: overlay update failed: " + ex.Message);
        }
    }

    /// <summary>Hands the overlay back to Elite (its focus rule; the next Elite tick redraws its content).</summary>
    private void StopStarCitizenOverlay()
    {
        if (!_scOverlayActive) return;
        _scOverlayActive = false;
        _scOverlayAlerts.Clear();
        _boot.Overlay.SetGameProcessNames(null);
    }
}
