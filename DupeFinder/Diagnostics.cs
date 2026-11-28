namespace DupeFinder;

internal static class Diagnostics
{
    // Own file because dalamud.log stops at its size cap until the next game start.
    public static readonly string TracePath = Path.Combine(Services.PluginInterface.ConfigDirectory.FullName, "trace.log");

    private const long MaxTraceBytes = 5 * 1024 * 1024;

    private static readonly Dictionary<string, string> Last = [];

    public static bool Enabled { get; set; }

    public static void Start(bool enabled)
    {
        Enabled = enabled;
        try
        {
            if (File.Exists(TracePath) && new FileInfo(TracePath).Length > MaxTraceBytes)
                File.Move(TracePath, Path.ChangeExtension(TracePath, ".old.log"), overwrite: true);
        }
        catch (IOException e)
        {
            Services.Log.Warning(e, "Could not rotate the DupeFinder trace");
        }

        Event("plugin loaded");
    }

    public static void Event(string what)
    {
        if (!Enabled)
            return;

        try
        {
            File.AppendAllText(TracePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {what}{Environment.NewLine}");
        }
        catch (IOException e)
        {
            Services.Log.Warning(e, "Could not write the DupeFinder trace");
        }
    }

    public static void Changed(string key, string now)
    {
        if (!Enabled || (Last.TryGetValue(key, out var last) && last == now))
            return;
        Last[key] = now;
        Event($"{key} {now}");
    }
}
