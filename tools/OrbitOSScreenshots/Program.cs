using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OrbitOS.App;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using OrbitOS.App.Views;

// OrbitOSScreenshots: renders the real dashboard off-screen on sample data and writes PNGs.
//   dotnet run --project tools/OrbitOSScreenshots -- <outDir>
// Writes calm.png, warning.png and critical.png (each the first sample scenario found in that state) of the
// Overview tab, the same with -combat for the Combat tab, and one tab-<n>.png per other tab, at 2x. Sample data is random, so pictures differ between runs.
// The settings file lives in a temp directory; nothing of the player's is read or written.

var outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "orbitos-shots");
Directory.CreateDirectory(outDir);
var scratch = Directory.CreateTempSubdirectory("orbitos-shots-");

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

var store = new OrbitOSSettingsStore(Path.Combine(scratch.FullName, "settings.json"));
var settings = store.Load();
settings.AutoDownloadUpdates = false;
settings.UseCommunityData = false;
settings.CommunityDataPrompted = true;
settings.Discord.Enabled = false;
settings.Overlay.Enabled = false;
settings.Voice.Enabled = false;

var vm = new MainWindowViewModel(new Bootstrap(store, settings, new OrbitOS.App.Telemetry.CrashReporting(), sampleData: true));
var window = new MainWindow { DataContext = vm, Width = 1440, Height = 1000 };
window.Show();
vm.Start();
Pump(TimeSpan.FromSeconds(1));

foreach (var (name, wanted) in new (string, Func<bool>)[]
{
    ("critical", () => vm.StarCitizen.HasShip && vm.StarCitizen.IsAlertCritical),
    ("warning", () => vm.StarCitizen.HasShip && vm.StarCitizen.HasAlerts && !vm.StarCitizen.IsAlertCritical),
    ("calm", () => vm.StarCitizen.HasShip && !vm.StarCitizen.HasAlerts),
})
{
    for (var i = 0; i < 1000 && !wanted(); i++)
    {
        vm.StarCitizen.ShuffleCommand.Execute(null);
        vm.StarCitizen.Refresh();
    }
    if (!wanted())
    {
        Console.Error.WriteLine($"No {name} scenario came up.");
        continue;
    }
    Pump(TimeSpan.FromMilliseconds(400));
    Save(window, Path.Combine(outDir, name + ".png"));
    // The combat console, where the ship drawing is.
    vm.SelectTabByIndexCommand.Execute("3");
    Pump(TimeSpan.FromMilliseconds(300));
    Save(window, Path.Combine(outDir, name + "-combat.png"));
    vm.SelectTabByIndexCommand.Execute("1");
}

// Fill the Mining and Salvage cards (sample prices, no network).
vm.StarCitizen.RockSignature = "10,755";
vm.StarCitizen.WreckSignature = "12,000";
vm.StarCitizen.MiningMarket.Material = "Gold";
foreach (var market in new[] { vm.StarCitizen.MiningMarket, vm.StarCitizen.SalvageMarket })
{
    market.Load = "32";
    market.GetPricesCommand.Execute(null);
}

for (var tab = 2; tab <= vm.StarCitizen.WorkspaceTabs.Tabs.Count; tab++)
{
    vm.SelectTabByIndexCommand.Execute(tab.ToString(System.Globalization.CultureInfo.InvariantCulture));
    Pump(TimeSpan.FromMilliseconds(300));
    Save(window, Path.Combine(outDir, $"tab-{tab}.png"));
}

window.Close();
vm.Dispose();
try { scratch.Delete(recursive: true); } catch (IOException) { /* a handle still open; temp is cleaned eventually */ }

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
static void Pump(TimeSpan duration)
{
    var until = DateTime.UtcNow + duration;
    do
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(25);
    } while (DateTime.UtcNow < until);
}
