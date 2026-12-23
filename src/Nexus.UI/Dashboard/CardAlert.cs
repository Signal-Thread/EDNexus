namespace Nexus.UI.Dashboard;

/// <summary>How a card's frame is lit.</summary>
public enum CardAlert
{
    /// <summary>Nothing wrong: a quiet frame with brand-coloured corners.</summary>
    None,

    /// <summary>Something on this card needs attention soon. Only this card lights up.</summary>
    Warning,

    /// <summary>There is a critical alert, on another card. Every frame turns red so it is seen from anywhere.</summary>
    Alarm,

    /// <summary>The critical alert is about this card.</summary>
    Critical,
}

/// <summary>Works out how each card's frame is lit from the alerts that hold right now.</summary>
public static class CardAlerts
{
    /// <summary>Light the frames of <paramref name="cards"/>.</summary>
    /// <param name="cards">Every card, shown or not.</param>
    /// <param name="alerts">The alerts that hold: the card each is about (null for none in particular), and whether it is critical.</param>
    /// <returns>What is shown for the dashboard as a whole: <see cref="CardAlert.None"/>, Warning or Critical.</returns>
    public static CardAlert Apply(IEnumerable<DashboardCard> cards, IReadOnlyCollection<(string? CardId, bool Critical)> alerts)
    {
        var critical = alerts.Where(a => a.Critical).Select(a => a.CardId).ToHashSet();
        var warned = alerts.Where(a => !a.Critical).Select(a => a.CardId).ToHashSet();
        foreach (var card in cards)
        {
            card.Alert = critical.Contains(card.Id) ? CardAlert.Critical
                : critical.Count > 0 ? CardAlert.Alarm
                : warned.Contains(card.Id) ? CardAlert.Warning
                : CardAlert.None;
        }

        return critical.Count > 0 ? CardAlert.Critical : warned.Count > 0 ? CardAlert.Warning : CardAlert.None;
    }
}
