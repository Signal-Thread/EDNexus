using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EDNexus.App;
using EDNexus.App.Telemetry;
using EDNexus.App.ViewModels;
using EDNexus.App.Views;
using EDNexus.Core.Settings;

// Screenshots — renders the real dashboard off-screen in developer mode and writes PNGs.
//   dotnet run --project tools/Screenshots -- [outDir] [card ids...]
// outDir defaults to docs/assets/screenshots (run from the repo root). It writes dashboard.png (the
// window at 1440x900) and card-<id>.png for each card id given, or for the cards the website shows
// when none are; pass "all" for every card. Pass "store" alone to write only the software-centre shots
// the Flatpak metainfo lists: store-<tab>.png, the whole window at its default size on the main tab and
// a few activity tabs. Images are rendered at 2x. Card data is random each run.
// Everything it touches is throwaway: settings, journal folder and plugins folder all live in a temp
// directory, so the commander's own data never appears and nothing of theirs is written. Developer
// mode keeps EDDN, Inara, Discord and the Twitch card quiet, as it does in the app.

var outDir = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine("docs", "assets", "screenshots"));
string[] siteCards = ["colonisation", "exobio", "market", "missions", "mining", "ranks"];
var wanted = args.Length > 1 ? args[1..] : siteCards;
var allCards = wanted.Contains("all", StringComparer.OrdinalIgnoreCase);
var store = wanted is ["store"];
string[] storeTabs = ["trading", "onfoot", "exploration"];
// Flathub asks for windows of at most 1000x700 (2000x1400 at 2x); 980x660 is the app's own default size.
var (width, height) = store ? (980, 660) : (1440, 900);
Directory.CreateDirectory(outDir);

var scratch = Directory.CreateTempSubdirectory("ednexus-shots-");
var journal = Directory.CreateDirectory(Path.Combine(scratch.FullName, "journal"));
var plugins = Directory.CreateDirectory(Path.Combine(scratch.FullName, "plugins"));
Environment.SetEnvironmentVariable("EDNEXUS_JOURNAL_DIR", journal.FullName);
Environment.SetEnvironmentVariable("EDNEXUS_PLUGINS_DIR", plugins.FullName);
Environment.SetEnvironmentVariable("EDNEXUS_DEVTOOLS", "true");

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

var settingsStore = new SettingsStore(Path.Combine(scratch.FullName, "settings.json"));
var settings = settingsStore.Load();
settings.CrashReportingEnabled = false;
settings.AutoDownloadUpdates = false;
settings.Reporting.Eddn.Enabled = false;
settings.Reporting.Inara.Enabled = false;
settings.Discord.Enabled = false;
settings.Twitch.StreamCardEnabled = false;
settings.Overlay.Enabled = false;
settings.Voice.Enabled = false;
settings.Modes.Enabled = store; // off by default in the app; the store shots show the activity tabs
settings.Modes.AutoSwitch = false;

using var crash = new CrashReporting();
var boot = new Bootstrap(settingsStore, settings, crash);
// On before anything starts: cards that load once (Galnet) pick their sample source on the first
// refresh, and reporting is suppressed from the very first event.
boot.Dev.Enabled = true;
var vm = new MainWindowViewModel(boot);
var window = new MainWindow { DataContext = vm, Width = width, Height = height };
window.Show();
vm.Start();

// Wait for the (empty) journal replay to finish; randomizing before then is silently ignored.
var ready = DateTime.UtcNow + TimeSpan.FromSeconds(60);
while (vm.JournalStatus.Length == 0 || vm.JournalStatus.StartsWith('⏳'))
{
    if (DateTime.UtcNow > ready)
    {
        Console.Error.WriteLine($"The engine did not finish starting: {vm.JournalStatus}");
        return 1;
    }
    Pump(TimeSpan.FromMilliseconds(200));
}
if (!vm.JournalStatus.StartsWith('●') || !vm.JournalStatus.Contains(journal.FullName, StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine($"The engine is not watching the sample journal folder: {vm.JournalStatus}");
    return 1;
}
Pump(TimeSpan.FromMilliseconds(500));
vm.RandomizeAllCommand.Execute(null);
Pump(TimeSpan.FromSeconds(2));
// Pictures of the usual look: a sample that raises an alert would turn every card's frame red.
for (var i = 0; i < 40 && vm.AlertText.Length > 0; i++)
{
    vm.RandomizeCardCommand.Execute("ship");
    Pump(TimeSpan.FromMilliseconds(50));
}

// The status line says "Watching" even when the engine's start failed and was only logged, so
// check that the sample events actually reached the dashboard before saving anything.
if (vm.CommanderName is "—" or "")
{
    Console.Error.WriteLine("The sample data did not reach the dashboard; nothing was saved.");
    return 1;
}

// Hide the developer-mode bar and per-card dice for the picture only; developer mode itself stays on.
// Likewise the marker on the simulated radio.
vm.RadioIsSimulated = false;
// And the Site Surveys note that developer mode does not save.
vm.Cards.OfType<SiteSurveysCardViewModel>().Single().SaveWarning = "";
// The status line would show the temp folder (and so the local user name): show the usual wording.
vm.DevMode = false;
vm.JournalStatus = "● Watching  Elite Dangerous journal";
Pump(TimeSpan.FromMilliseconds(150), tickTimers: false);
if (store)
{
    Save(window, Path.Combine(outDir, "store-dashboard.png"));
    foreach (var mode in storeTabs)
    {
        if (vm.WorkspaceTabs.FindModeTab(mode) is not { } tab || !vm.WorkspaceTabs.Select(tab, remember: false))
        {
            Console.Error.WriteLine($"No tab for the activity mode '{mode}'.");
            return 1;
        }
        Pump(TimeSpan.FromMilliseconds(400), tickTimers: false);
        Save(window, Path.Combine(outDir, $"store-{mode}.png"));
    }
    return Finish();
}
Save(window, Path.Combine(outDir, "dashboard.png"));

// Each card on its own: a tall window lays every card out without scrolling.
window.Height = 4000;
Pump(TimeSpan.FromMilliseconds(400), tickTimers: false);
vm.DevMode = false;
Pump(TimeSpan.FromMilliseconds(150), tickTimers: false);
var host = window.GetVisualDescendants().OfType<ItemsControl>().First(c => c.Name == "CardHost");
foreach (var presenter in host.GetRealizedContainers().OfType<ContentPresenter>())
{
    if (presenter.DataContext is not CardViewModel card || !presenter.IsVisible || presenter.Bounds.Height < 10) continue;
    if (!allCards && !wanted.Contains(card.Id, StringComparer.OrdinalIgnoreCase)) continue;
    Save(presenter, Path.Combine(outDir, $"card-{card.Id}.png"));
}

return Finish();

int Finish()
{
    window.Close();
    vm.Dispose();
    try { scratch.Delete(recursive: true); } catch (IOException) { /* a handle still open; temp is cleaned eventually */ }
    return 0;
}

// Render a visual at 2x so the pictures stay sharp on high-DPI screens.
static void Save(Visual visual, string path)
{
    const double scale = 2;
    var size = visual.Bounds.Size;
    using var bitmap = new RenderTargetBitmap(
        new PixelSize((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale)),
        new Vector(96 * scale, 96 * scale));
    bitmap.Render(visual);
    bitmap.Save(path, new PngBitmapEncoderOptions());
    Console.WriteLine($"wrote {path} ({bitmap.PixelSize.Width}x{bitmap.PixelSize.Height})");
}

// Run the UI thread (timers, bindings, layout, render) for a stretch of wall-clock time.
static void Pump(TimeSpan duration, bool tickTimers = true)
{
    var until = DateTime.UtcNow + duration;
    do
    {
        if (tickTimers) Dispatcher.UIThread.RunJobs();
        else Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(25);
    } while (DateTime.UtcNow < until);
}
