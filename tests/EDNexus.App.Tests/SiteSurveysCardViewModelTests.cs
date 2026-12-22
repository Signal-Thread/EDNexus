using System.Globalization;
using System.Text;
using EDNexus.App.ViewModels;
using EDNexus.Core;
using SignalThread.Elite.Journal;
using EDNexus.Core.SiteSurveys;

namespace EDNexus.App.Tests;

public sealed class SiteSurveysCardViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ednexus-sitecard-" + Guid.NewGuid().ToString("N"));
    private readonly EngineHost _host;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;
    private readonly SiteSurveysCardViewModel _card;

    public SiteSurveysCardViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _host = new EngineHost(_dir);   // never started; no settings, so nothing is saved
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        _card = new SiteSurveysCardViewModel(new DashboardContext(
            () => _host, () => false, new Random(3), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));
        _card.Update(_host.State);
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _uiCulture;
        _host.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private void Publish(string json)
    {
        Assert.True(JournalEntry.TryParse(json, historical: false, out var e));
        _host.Bus.Publish(e);
        _card.Update(_host.State);
    }

    private void Approach(int index = 1) => Publish(
        $$"""{ "timestamp":"2026-12-01T12:0{{index}}:00Z", "event":"ApproachSettlement", "Name":"$Ancient:#index={{index}};", "Name_Localised":"Ruins {{index}}", "BodyName":"Sys A 1", "Latitude":0, "Longitude":0 }""");

    private void Stand(double lon, string body = "Sys A 1") => Publish(string.Create(CultureInfo.InvariantCulture,
        $$"""{ "timestamp":"2026-12-01T12:10:00Z", "event":"Status", "Flags":2097152, "Flags2":17, "BodyName":"{{body}}", "PlanetRadius":1000000, "Latitude":0, "Longitude":{{lon}}, "Heading":90 }"""));

    [Fact]
    public void Adding_needs_a_position_and_the_card_says_why_not()
    {
        Assert.False(_card.HasSite);
        Assert.False(_card.AddPointCommand.CanExecute(null));

        Approach();
        Assert.True(_card.HasSite);
        Assert.False(_card.AddPointCommand.CanExecute(null));
        Assert.StartsWith("Needs a surface position", _card.PositionText);

        Stand(0.01, body: "Sys A 2");
        Assert.False(_card.AddPointCommand.CanExecute(null));
        Assert.Contains("Sys A 1", _card.PositionText);

        Stand(1);
        Assert.False(_card.AddPointCommand.CanExecute(null));
        Assert.Equal("You are 17.5 km from this site. Points can be added within 10 km.", _card.PositionText);

        Stand(0.01);
        Assert.True(_card.AddPointCommand.CanExecute(null));
        Assert.Equal("175 m from the site’s logged position, bearing 090°", _card.PositionText);
    }

    [Fact]
    public void The_map_only_shows_when_there_is_something_on_it()
    {
        Approach();
        Assert.False(_card.ShowMap);
        Stand(1);   // on the body, but 17.5 km off
        Assert.False(_card.ShowMap);
        Stand(0.01);
        Assert.True(_card.ShowMap);
        _card.AddPointCommand.Execute(null);
        Stand(0.01, body: "Sys A 2");
        Assert.True(_card.ShowMap);
    }

    [Fact]
    public void A_deleted_point_can_be_put_back_in_place()
    {
        Approach();
        Stand(0.01);
        foreach (var name in new[] { "One", "Two" })
        {
            _card.NewName = name;
            _card.AddPointCommand.Execute(null);
        }
        var before = _host.SiteSurveys.Sites.Single().Points;

        _card.Points[0].DeleteCommand.Execute(null);
        Assert.Equal("Deleted One", _card.DeletedText);
        _card.UndoDeleteCommand.Execute(null);
        Assert.Equal(before, _host.SiteSurveys.Sites.Single().Points);
        Assert.Equal(["One", "Two"], _card.Points.Select(p => p.Title));
        Assert.Equal("", _card.DeletedText);

        _card.Points[0].DeleteCommand.Execute(null);
        _card.AddPointCommand.Execute(null);   // moving on drops the offer
        Assert.Equal("", _card.DeletedText);
    }

    [Fact]
    public void An_added_point_is_listed_and_mapped_and_rows_survive_walking()
    {
        Approach();
        Stand(0.01);
        _card.NewKind = _card.Kinds.Single(k => k.Kind == SitePointKind.Obelisk);
        _card.NewName = "North row";
        _card.NewNote = "active";
        _card.AddPointCommand.Execute(null);

        var row = Assert.Single(_card.Points);
        Assert.Equal((1, "North row", "Obelisk · active", "0 m · 000°"), (row.Number, row.Title, row.Detail, row.Range));
        Assert.Equal(1, Assert.Single(_card.Map!.Points).Number);
        Assert.Equal(("", ""), (_card.NewName, _card.NewNote));
        Assert.Equal("Point 1 recorded.", _card.Status);

        Stand(0.02);
        Assert.Same(row, Assert.Single(_card.Points));   // an open menu on the row is not torn down
        Assert.Equal("175 m · 270°", row.Range);

        row.DeleteCommand.Execute(null);
        Assert.Empty(_card.Points);
        Assert.False(_card.HasPoints);
    }

    private void Settlement(int id, string? services = "\"dock\",\"missions\"") => Publish(
        $$"""{ "timestamp":"2026-12-01T12:{{id % 60:00}}:00Z", "event":"ApproachSettlement", "Name":"Works {{id}}", "MarketID":{{id}}, {{(services is null ? "" : $"\"StationServices\":[{services}], \"StationEconomy_Localised\":\"Agriculture\", \"StationEconomy\":\"x\",")}} "BodyName":"Sys A 1", "Latitude":0, "Longitude":0 }""");

    [Fact]
    public void A_settlement_shows_at_once_but_is_only_kept_when_something_is_recorded()
    {
        Settlement(1);
        Assert.True(_card.HasSite);
        Assert.False(_card.IsKept);
        Assert.Equal("Settlement, Agriculture · 0.0000° N, 0.0000° E · Not saved until you add a point or a note", _card.SiteDetail);
        Assert.Equal([SitePointKind.Console, SitePointKind.DataPort, SitePointKind.Supplies], _card.Kinds.Take(3).Select(k => k.Kind));

        _card.SiteNote = "L";
        _card.Update(_host.State);
        Assert.True(_card.IsKept);
        Assert.Equal("L", _card.SiteNote);
        Assert.Contains("Last visited", _card.SiteDetail);
    }

    [Fact]
    public void The_picker_holds_dozens_of_kept_records_latest_first_and_none_for_places_passed()
    {
        for (var i = 1; i <= 50; i++)
        {
            Settlement(i);
            if (i % 2 == 0) _card.SiteNote = "kept";
        }
        Settlement(51);
        Assert.Equal(26, _card.Sites.Count);
        Assert.Equal(["Works 51 · Sys A 1", "Works 50 · Sys A 1", "Works 48 · Sys A 1"], _card.Sites.Take(3).Select(s => s.Text));

        _card.Selected = _card.Sites.Single(s => s.Text.StartsWith("Works 2 "));
        Assert.True(_card.IsKept);
        Assert.Equal("kept", _card.SiteNote);
    }

    [Fact]
    public void A_place_the_game_does_not_describe_is_offered()
    {
        Settlement(1, services: null);
        Assert.False(_card.HasSite);
        Assert.Contains("Works 1", _card.OfferHint);
        _card.StartOfferedCommand.Execute(null);
        Assert.True(_card.IsKept);
        Assert.Equal("", _card.OfferHint);
        Assert.StartsWith("Settlement · ", _card.SiteDetail);
    }

    [Fact]
    public void Notes_belong_to_the_selected_site()
    {
        Approach(1);
        _card.SiteNote = "first ";
        Approach(2);
        Assert.Equal("", _card.SiteNote);
        Assert.StartsWith("Ruins 2", _card.Selected!.Text);
        _card.Selected = _card.Sites.Single(s => s.Text.StartsWith("Ruins 1"));
        Assert.Equal("first ", _card.SiteNote);
        Assert.Equal("", _host.SiteSurveys.Sites[1].Note);
    }

    [Fact]
    public async Task Export_delete_and_import_bring_the_survey_back()
    {
        Approach();
        Stand(0.01);
        _card.AddPointCommand.Execute(null);

        var saved = new MemoryStream();
        string? suggested = null;
        _card.PickExport = name => { suggested = name; return Task.FromResult<PickedFile?>(new PickedFile("shared.json", saved)); };
        await _card.ExportCommand.ExecuteAsync(null);
        Assert.Equal("Ruins-1-Sys-A-1.ednexus-site.json", suggested);
        Assert.Equal("Exported to shared.json.", _card.Status);

        var asked = "";
        _card.Confirm = m => { asked = m; return Task.FromResult(false); };
        await _card.DeleteSiteCommand.ExecuteAsync(null);
        Assert.True(_card.HasSite);
        Assert.Contains("points (1)", asked);
        _card.Confirm = _ => Task.FromResult(true);
        await _card.DeleteSiteCommand.ExecuteAsync(null);
        Assert.False(_card.HasSite);

        _card.PickImport = () => Task.FromResult<PickedFile?>(new PickedFile("shared.json", new MemoryStream(saved.ToArray())));
        await _card.ImportCommand.ExecuteAsync(null);
        Assert.Equal("Imported Ruins 1. New points: 1.", _card.Status);
        Assert.True(Assert.Single(_card.Points).Imported);
        Assert.Contains("not visited yet", _card.SiteDetail);
        await _card.ImportCommand.ExecuteAsync(null);
        Assert.Equal("Imported Ruins 1. New points: 0. Already held and left as they were: 1.", _card.Status);
    }

    [Fact]
    public async Task Every_import_error_has_its_own_text()
    {
        var texts = Enum.GetValues<SiteImportError>().Where(e => e != SiteImportError.None)
            .Select(e => Resources.SiteSurveysStrings.ImportResult(new SiteImportResult(e, 7), "")).ToList();
        Assert.Equal(texts.Count, texts.Distinct().Count());
        Assert.All(texts, t => { Assert.StartsWith("Not imported: ", t); Assert.DoesNotContain("{", t); });

        _card.PickImport = () => Task.FromResult<PickedFile?>(new PickedFile("x.json", new MemoryStream(Encoding.UTF8.GetBytes("{}"))));
        await _card.ImportCommand.ExecuteAsync(null);
        Assert.Equal("Not imported: this is not an EDNexus site survey file.", _card.Status);
        _card.PickImport = () => throw new IOException("in use");
        await _card.ImportCommand.ExecuteAsync(null);
        Assert.Equal("Could not read the file: in use", _card.Status);
    }

    [Fact]
    public void Every_point_kind_a_site_offers_has_a_name()
        => Assert.All(Enum.GetValues<SitePointKind>(), k => Assert.False(Resources.SiteSurveysStrings.Kind(k).StartsWith("Kind")));
}
