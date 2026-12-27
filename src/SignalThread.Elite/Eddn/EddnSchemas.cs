namespace SignalThread.Elite.Eddn;

/// <summary>
/// EDDN schema references and the set of journal events the network accepts on the journal schema.
/// Sending an event outside <see cref="JournalWhitelist"/> to it gets the whole message rejected, so the
/// transformer routes those to their own schema (or drops them) before upload.
/// </summary>
public static class EddnSchemas
{
    private const string Base = "https://eddn.edcd.io/schemas";

    /// <summary>Journal events in <see cref="JournalWhitelist"/>.</summary>
    public const string Journal = Base + "/journal/1";
    /// <summary>A station's commodity market, from <c>Market.json</c>.</summary>
    public const string Commodity = Base + "/commodity/3";
    /// <summary>A station's outfitting stock, from <c>Outfitting.json</c>.</summary>
    public const string Outfitting = Base + "/outfitting/2";
    /// <summary>A station's ships for sale, from <c>Shipyard.json</c>.</summary>
    public const string Shipyard = Base + "/shipyard/2";
    /// <summary>A fleet carrier's bartender stock, from <c>FCMaterials.json</c>.</summary>
    public const string FcMaterialsJournal = Base + "/fcmaterials_journal/1";
    /// <summary>A plotted route, from <c>NavRoute.json</c>.</summary>
    public const string NavRoute = Base + "/navroute/1";
    /// <summary>The <c>CodexEntry</c> event.</summary>
    public const string CodexEntry = Base + "/codexentry/1";
    /// <summary>The <c>ApproachSettlement</c> event.</summary>
    public const string ApproachSettlement = Base + "/approachsettlement/1";
    /// <summary>The <c>FSSDiscoveryScan</c> event.</summary>
    public const string FssDiscoveryScan = Base + "/fssdiscoveryscan/1";
    /// <summary>The <c>FSSAllBodiesFound</c> event.</summary>
    public const string FssAllBodiesFound = Base + "/fssallbodiesfound/1";
    /// <summary>The <c>FSSBodySignals</c> event.</summary>
    public const string FssBodySignals = Base + "/fssbodysignals/1";
    /// <summary>A run of <c>FSSSignalDiscovered</c> events.</summary>
    public const string FssSignalDiscovered = Base + "/fsssignaldiscovered/1";
    /// <summary>The <c>NavBeaconScan</c> event.</summary>
    public const string NavBeaconScan = Base + "/navbeaconscan/1";
    /// <summary>The <c>ScanBaryCentre</c> event.</summary>
    public const string ScanBaryCentre = Base + "/scanbarycentre/1";

    /// <summary>
    /// The test form of <paramref name="schemaRef"/>: EDDN validates it like the live one but listeners
    /// ignore it. Required for data from non-live game clients and while testing the sending code.
    /// </summary>
    public static string Test(string schemaRef) => schemaRef + "/test";

    /// <summary>
    /// Journal events permitted on the <see cref="Journal"/> schema (its <c>event</c> enum). Every other
    /// uploadable event has its own schema — sending it here gets the message rejected with a 400.
    /// </summary>
    public static readonly IReadOnlySet<string> JournalWhitelist = new HashSet<string>(StringComparer.Ordinal)
    {
        "Docked", "FSDJump", "CarrierJump", "Location", "Scan", "SAASignalsFound",
    };
}
