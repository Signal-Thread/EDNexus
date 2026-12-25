using System.Globalization;
using System.Resources;

namespace OrbitOS.App.Resources;

/// <summary>
/// Typed access to <c>StarCitizenStrings.resx</c>: the EXPERIMENTAL Star Citizen dashboard's card titles and
/// default workspace tab names. Looked up per call against <see cref="CultureInfo.CurrentUICulture"/>.
/// </summary>
public static class StarCitizenStrings
{
    private static readonly ResourceManager Resources =
        new("OrbitOS.App.Resources.StarCitizenStrings", typeof(StarCitizenStrings).Assembly);

    /// <summary>Card title: the RSI handle, aUEC, activity and seat.</summary>
    public static string CardPilot => Get(nameof(CardPilot));
    /// <summary>Card title: the character's vitals.</summary>
    public static string CardVitals => Get(nameof(CardVitals));
    /// <summary>Card title: the vehicle being flown.</summary>
    public static string CardFlight => Get(nameof(CardFlight));
    /// <summary>Card title: weapons, countermeasures and warnings.</summary>
    public static string CardCombat => Get(nameof(CardCombat));
    /// <summary>Card title: shields by face and hull around the ship outline.</summary>
    public static string CardShipStatus => Get(nameof(CardShipStatus));
    /// <summary>Card title: session and performance (shard, ping, server and client FPS).</summary>
    public static string CardPerformance => Get(nameof(CardPerformance));
    /// <summary>Card title: ship specs from the community wiki.</summary>
    public static string CardSpecs => Get(nameof(CardSpecs));
    /// <summary>Card title: trade runs.</summary>
    public static string CardTrade => Get(nameof(CardTrade));
    /// <summary>Card title: rock signatures, ore prices and refineries.</summary>
    public static string CardMining => Get(nameof(CardMining));
    /// <summary>Card title: wreck signatures and salvage prices.</summary>
    public static string CardSalvage => Get(nameof(CardSalvage));
    /// <summary>Card title: aUEC earned this session.</summary>
    public static string CardEarnings => Get(nameof(CardEarnings));
    /// <summary>Card title: location and jurisdiction.</summary>
    public static string CardLocation => Get(nameof(CardLocation));
    /// <summary>Card title: contracts.</summary>
    public static string CardContracts => Get(nameof(CardContracts));
    /// <summary>Card title: injuries, crime and deaths.</summary>
    public static string CardHealth => Get(nameof(CardHealth));
    /// <summary>Card title: the party.</summary>
    public static string CardParty => Get(nameof(CardParty));
    /// <summary>Card title: the merged event timeline.</summary>
    public static string CardTimeline => Get(nameof(CardTimeline));
    /// <summary>Card title: buttons that press game actions (opt-in).</summary>
    public static string CardActions => Get(nameof(CardActions));
    /// <summary>Alert: the game wants a passphrase and none is known.</summary>
    public static string ProblemNeedsPassphrase => Get(nameof(ProblemNeedsPassphrase));
    /// <summary>Alert: the game refused the passphrase.</summary>
    public static string ProblemPassphraseRefused => Get(nameof(ProblemPassphraseRefused));
    /// <summary>Alert: Game Telemetry was never turned on in the game.</summary>
    public static string ProblemTelemetryOff => Get(nameof(ProblemTelemetryOff));
    /// <summary>Alert: the game is running, but its log was not found.</summary>
    public static string ProblemNoGameLog => Get(nameof(ProblemNoGameLog));
    /// <summary>Alert: reading the log keeps failing.</summary>
    public static string ProblemGameLogUnreadable => Get(nameof(ProblemGameLogUnreadable));

    /// <summary>Default tab holding every card.</summary>
    public static string TabOverview => Get(nameof(TabOverview));
    /// <summary>Default tab for flying and fighting.</summary>
    public static string TabFlight => Get(nameof(TabFlight));
    /// <summary>Default tab for walking around (follows the player off a ship).</summary>
    public static string TabFoot => Get(nameof(TabFoot));
    /// <summary>Default tab for trading.</summary>
    public static string TabTrade => Get(nameof(TabTrade));
    /// <summary>Default tab for the session: earnings, contracts, crime, party, timeline.</summary>
    public static string TabSession => Get(nameof(TabSession));
    /// <summary>Default tab for mining.</summary>
    public static string TabMining => Get(nameof(TabMining));
    /// <summary>Default tab for salvage.</summary>
    public static string TabSalvage => Get(nameof(TabSalvage));
    /// <summary>Name a commander can give a tab to have combat switch to it.</summary>
    public static string TabCombat => Get(nameof(TabCombat));
    /// <summary>Name a commander can give a tab to have scanning switch to it.</summary>
    public static string TabScan => Get(nameof(TabScan));

    /// <summary>Tooltip on a card's width toggle.</summary>
    public static string WidthTip => Get(nameof(WidthTip));
    /// <summary>Tooltip on a card's collapse toggle.</summary>
    public static string CollapseTip => Get(nameof(CollapseTip));

    /// <summary>
    /// The independence disclaimer the Star Citizen Developer Terms require on every release. Exact wording:
    /// keep it in step with the README and docs/STAR_CITIZEN.md.
    /// </summary>
    public static string Disclaimer => Get(nameof(Disclaimer));
    /// <summary>
    /// What OrbitOS does with data, shown in the first-run prompt and Settings:
    /// local only, the two opt-ins, and the support/privacy contact.
    /// </summary>
    public static string ModeDisclosure => Get(nameof(ModeDisclosure));
    /// <summary>The About notice (Settings and the open-source window): compatibility statement plus disclaimer.</summary>
    public static string AboutNotice => Get(nameof(AboutNotice));
    /// <summary>Support and privacy contact address.</summary>
    public const string SupportContact = "support@signal-and-thread.com";

    private static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;
}
