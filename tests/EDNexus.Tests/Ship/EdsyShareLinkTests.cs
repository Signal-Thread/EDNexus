using System.IO.Compression;
using System.Text;
using System.Text.Json;
using EDNexus.Core.Ship;
using Xunit;

namespace EDNexus.Tests.Ship;

public class EdsyShareLinkTests
{
    // Shaped like a real engineered Loadout: an FSD blueprint plus an experimental effect.
    private const string LoadoutJson = """
    { "timestamp":"2026-12-05T20:12:19Z", "event":"Loadout", "Ship":"lakonminer", "ShipID":14, "ShipName":"", "ShipIdent":"DE-19L",
      "UnladenMass":603.1, "CargoCapacity":224, "MaxJumpRange":27.85, "FuelCapacity":{ "Main":32.0, "Reserve":0.6 },
      "Modules":[
        { "Slot":"FrameShiftDrive", "Item":"int_hyperdrive_overcharge_size5_class5", "On":true, "Priority":0, "Health":1.0,
          "Engineering":{ "Engineer":"Felicity Farseer", "EngineerID":300100, "BlueprintID":128673691, "BlueprintName":"FSD_LongRange",
            "Level":5, "Quality":1.0, "ExperimentalEffect":"special_fsd_heavy", "ExperimentalEffect_Localised":"Mass Manager",
            "Modifiers":[ { "Label":"Mass", "Value":23.0, "OriginalValue":20.0, "LessIsGood":1 } ] } } ] }
    """;

    [Fact]
    public void Builds_an_edsy_import_link_that_decodes_back_to_the_same_json()
    {
        var url = EdsyShareLink.Build(LoadoutJson);

        Assert.NotNull(url);
        Assert.StartsWith("https://edsy.org/#/I=", url);

        var decoded = Decode(url![EdsyShareLink.ImportUrl.Length..]);
        // Byte-for-byte the event the journal wrote (modulo surrounding whitespace): nothing re-serialised.
        Assert.Equal(LoadoutJson.Trim(), decoded);
        using var doc = JsonDocument.Parse(decoded);
        var fsd = doc.RootElement.GetProperty("Modules")[0].GetProperty("Engineering");
        Assert.Equal("special_fsd_heavy", fsd.GetProperty("ExperimentalEffect").GetString());
        Assert.Equal(5, fsd.GetProperty("Level").GetInt32());
    }

    [Fact]
    public void Edsy_and_coriolis_carry_the_same_payload()
    {
        var edsy = EdsyShareLink.Build(LoadoutJson)!;
        var coriolis = CoriolisShareLink.Build(LoadoutJson)!;
        Assert.Equal(
            Decode(coriolis[CoriolisShareLink.ImportUrl.Length..]),
            Decode(edsy[EdsyShareLink.ImportUrl.Length..]));
    }

    [Fact]
    public void Link_uses_only_url_safe_characters()
    {
        var payload = EdsyShareLink.Build(LoadoutJson)![EdsyShareLink.ImportUrl.Length..];
        Assert.DoesNotContain('+', payload);
        Assert.DoesNotContain('/', payload);
        Assert.DoesNotContain('=', payload);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{ "event": "Docked" }""")]
    [InlineData("""{ "event": "Loadout", "Ship": "asp", "ShipID": 3 }""")]
    [InlineData("""{ "event": "Loadout", "Modules": [] }""")]
    [InlineData("""{ "event": "Loadout", "Modules": {} }""")]
    public void Refuses_input_that_is_not_a_populated_loadout(string? json)
    {
        Assert.Null(EdsyShareLink.Build(json));
    }

    internal static string Decode(string urlEncoded)
    {
        var base64 = urlEncoded.Replace("%3D", "=").Replace('-', '+').Replace('_', '/');
        var gzipped = Convert.FromBase64String(base64);
        using var input = new MemoryStream(gzipped);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return Encoding.UTF8.GetString(output.ToArray());
    }
}
