using Dalamud.Configuration;
using Dalamud.Plugin;

namespace DupeFinder;

public enum SortBy
{
    Name,
    SlotsFreed,
    Total,
}

public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool IncludeInventory { get; set; } = true;

    public bool IncludeSaddlebag { get; set; } = true;

    public SortBy Sort { get; set; }

    public bool DebugTrace { get; set; }

    public string? LastSeenVersion { get; set; }

    public bool DiscordNoticeDismissed { get; set; }

    public bool ShowHeaderLinks { get; set; } = true;

    public static Configuration Load(IDalamudPluginInterface pluginInterface) =>
        pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

    public void Save() => Services.PluginInterface.SavePluginConfig(this);
}
