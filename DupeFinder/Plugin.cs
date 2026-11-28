using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DupeFinder.Windows;

namespace DupeFinder;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/dupes";
    private static readonly TimeSpan ClosedInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan OpenInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan VerifyInterval = TimeSpan.FromSeconds(1);

    private readonly WindowSystem windowSystem = new("DupeFinder");
    private readonly MainWindow mainWindow;
    private readonly Scanner scanner;
    private readonly OpenWatcher watcher;

    private Watched watched;
    private bool subscribed;
    private int scans;
    private TimeSpan sinceScan;
    private TimeSpan sinceVerify;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Services>();
        var config = Configuration.Load(pluginInterface);
        Diagnostics.Start(config.DebugTrace);
        this.scanner = new Scanner(config);
        this.mainWindow = new MainWindow(config, this.scanner) { VisibilityChanged = this.OnWatchedChanged };
        this.windowSystem.AddWindow(this.mainWindow);
        this.watcher = new OpenWatcher();

        // Dalamud never calls Dispose on a plugin whose ctor threw, so tear down ourselves.
        try
        {
            pluginInterface.UiBuilder.Draw += this.windowSystem.Draw;
            pluginInterface.UiBuilder.OpenMainUi += this.OpenMain;
            pluginInterface.UiBuilder.OpenConfigUi += this.mainWindow.ShowSettings;
            this.watcher.Changed += this.OnWatchedChanged;
            Services.CommandManager.AddHandler(CommandName, new CommandInfo((_, _) => this.mainWindow.Toggle())
            {
                HelpMessage = "Show or hide the Dupe Finder window.",
            });

            // The constructor runs off the framework thread, where game state must not be read.
            Services.Framework.RunOnFrameworkThread(this.watcher.ReadCurrent);
        }
        catch
        {
            this.Teardown();
            throw;
        }
    }

    public void Dispose() => this.Teardown();

    private void Teardown()
    {
        Services.CommandManager.RemoveHandler(CommandName);
        Services.Framework.Update -= this.OnUpdate;
        this.watcher.Changed -= this.OnWatchedChanged;
        this.watcher.Dispose();
        Services.PluginInterface.UiBuilder.OpenConfigUi -= this.mainWindow.ShowSettings;
        Services.PluginInterface.UiBuilder.OpenMainUi -= this.OpenMain;
        Services.PluginInterface.UiBuilder.Draw -= this.windowSystem.Draw;
        this.windowSystem.RemoveAllWindows();
    }

    private void OpenMain() => this.mainWindow.IsOpen = true;

    private void OnWatchedChanged()
    {
        // One read with the old state keeps a change made just before closing; one with the new state shows it at once.
        var wasScanning = this.watched.Any;
        if (wasScanning)
            this.Scan();
        this.watched = new Watched(this.mainWindow.IsOpen, this.watcher.AtBell, this.watcher.SaddlebagOpen);
        this.Scan();

        if (this.watched.Any != wasScanning)
        {
            Diagnostics.Event(wasScanning ? $"scanning stopped after {this.scans} scans" : $"scanning started {this.watched}");
            this.scans = 0;
        }

        this.Subscribe(this.watched.Any || Diagnostics.Enabled);
    }

    private void Subscribe(bool wanted)
    {
        if (wanted == this.subscribed)
            return;

        this.subscribed = wanted;
        if (wanted)
            Services.Framework.Update += this.OnUpdate;
        else
            Services.Framework.Update -= this.OnUpdate;
    }

    private void OnUpdate(IFramework framework)
    {
        if (Diagnostics.Enabled && (this.sinceVerify += framework.UpdateDelta) >= VerifyInterval)
        {
            this.sinceVerify = TimeSpan.Zero;
            this.watcher.Verify();
        }

        if (!this.watched.Any)
        {
            this.Subscribe(Diagnostics.Enabled);
            return;
        }

        this.sinceScan += framework.UpdateDelta;
        if (this.sinceScan >= (this.watched.Window ? OpenInterval : ClosedInterval))
            this.Scan();
    }

    private void Scan()
    {
        this.sinceScan = TimeSpan.Zero;
        this.scans++;
        this.scanner.Update(this.watched);
    }
}
