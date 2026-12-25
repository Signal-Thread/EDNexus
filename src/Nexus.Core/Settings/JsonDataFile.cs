using System.Text.Json;
using Nexus.Core.Telemetry;

namespace Nexus.Core.Settings;

/// <summary>
/// One JSON file of app data: read leniently, written atomically, never throwing, and never quietly losing what
/// is on disk. A file that cannot be understood is set aside (and reported) rather than overwritten; one that
/// cannot be opened is left alone, and saving is refused so an empty document does not replace it.
/// Thread-safe.
/// </summary>
/// <typeparam name="T">The document.</typeparam>
public sealed class JsonDataFile<T> where T : class, new()
{
    private readonly string _what;
    private readonly JsonSerializerOptions _options;
    private readonly Func<T, T?> _accept;
    private readonly Action<string, string> _move;
    private readonly object _gate = new();
    private bool _unreadable;

    /// <param name="path">The file.</param>
    /// <param name="what">What it holds, as the user would say it: "Ground targets".</param>
    /// <param name="options">How it is serialized.</param>
    /// <param name="accept">Repairs what was read, or returns null when the document cannot be used (an unknown version).</param>
    /// <param name="move">Stands in for setting a bad file aside, in tests.</param>
    public JsonDataFile(string path, string what, JsonSerializerOptions options, Func<T, T?>? accept = null, Action<string, string>? move = null)
    {
        Path = path;
        _what = what;
        _options = options;
        _accept = accept ?? (static data => data);
        _move = move ?? File.Move;
    }

    /// <summary>The file's full path (it may not exist yet).</summary>
    public string Path { get; }

    private string LoadArea => $"{_what}: load";
    private string SaveArea => $"{_what}: save";

    /// <summary>The saved document; a new one when there is none or it cannot be used.</summary>
    public T Load()
    {
        lock (_gate)
        {
            _unreadable = false;
            try
            {
                if (!File.Exists(Path)) return new();
                if (JsonSerializer.Deserialize<T>(File.ReadAllText(Path), _options) is { } data && _accept(data) is { } usable)
                {
                    UserPrompts.Clear(LoadArea);
                    return usable;
                }
                SetAside(new InvalidDataException($"{System.IO.Path.GetFileName(Path)} holds a document this version cannot use."));
            }
            catch (JsonException ex)
            {
                SetAside(ex);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _unreadable = true;
                Failures.Prompt(LoadArea,
                    $"{_what} could not be read, so changes to it are not being saved. Close whatever is using {Path}, then restart the app.", ex);
            }
            return new();
        }
    }

    /// <summary>Writes the document (temp file, then swap). Returns false instead of throwing.</summary>
    public bool TrySave(T data)
    {
        lock (_gate)
        {
            if (_unreadable) return false;   // the user has been told, by Load
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                var tmp = Path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(data, _options));
                File.Move(tmp, Path, overwrite: true);
                UserPrompts.Clear(SaveArea);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Failures.Prompt(SaveArea,
                    $"{_what} could not be saved: {ex.Message} Check that the disk is not full and that you can write to {System.IO.Path.GetDirectoryName(Path)}.", ex);
                return false;
            }
            catch (Exception ex)   // often runs on a timer thread, where anything uncaught would end the app
            {
                Failures.Report(SaveArea, ex);
                return false;
            }
        }
    }

    private void SetAside(Exception reason)
    {
        Failures.Report(LoadArea, reason);
        try
        {
            _move(Path, $"{Path}.corrupt-{DateTime.UtcNow:yyyyMMddTHHmmssfff}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _unreadable = true;   // still there, so still not to be overwritten
            Failures.Report($"{_what}: set the damaged file aside", ex);
        }
    }
}
