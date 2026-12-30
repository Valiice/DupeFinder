using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DupeFinder.Core;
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
    private readonly ChangelogWindow changelogWindow;
    private readonly Scanner scanner;
    private readonly OpenWatcher watcher;
    private readonly InventoryMover mover = new();
    private readonly RetainerMerger retainerMerger;
    private DevBridge? devBridge;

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
        this.retainerMerger = new RetainerMerger(this.scanner);

        var current = typeof(Plugin).Assembly.GetName().Version ?? new Version();
        var all = LoadChangelog();
        // Dev builds keep the csproj version, so notes for the next release would otherwise be hidden.
        var releases = pluginInterface.IsDev ? all : Changelog.Shipped(all, current);
        var seenUpTo = releases.Select(r => r.Version).Append(current).Max()!;
        this.changelogWindow = new ChangelogWindow(releases, config, () => MarkSeen(config, seenUpTo));
        this.mainWindow = new MainWindow(config, this.scanner, this.mover, this.retainerMerger) { VisibilityChanged = this.OnWatchedChanged };
        this.windowSystem.AddWindow(this.mainWindow);
        this.windowSystem.AddWindow(this.changelogWindow);

        var unseen = Changelog.Unseen(releases, config.LastSeenVersion, freshInstall: pluginInterface.Reason == PluginLoadReason.Installer);
        Diagnostics.Event($"changelog: last seen {config.LastSeenVersion ?? "none"}, running {current}, {releases.Count} releases, {unseen.Count} unseen, load reason {pluginInterface.Reason}");
        if (unseen.Count > 0)
            this.changelogWindow.Show(unseen);
        else
            MarkSeen(config, seenUpTo);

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
            this.devBridge = new DevBridge(
                "DupeFinder",
                () => new
                {
                    windowOpen = this.mainWindow.IsOpen,
                    changelogOpen = this.changelogWindow.IsOpen,
                    lastSeen = config.LastSeenVersion,
                    discordDismissed = config.DiscordNoticeDismissed,
                    showHeaderLinks = config.ShowHeaderLinks,
                    trace = Diagnostics.Enabled,
                    watched = this.watched,
                    subscribed = this.subscribed,
                    scans = this.scans,
                    anyRetainerScanned = this.scanner.AnyRetainerScanned,
                    remembered = this.scanner.Remembered.Select(p => p.Name),
                    unscanned = this.scanner.Unscanned,
                    duplicates = this.scanner.Duplicates,
                },
                new Dictionary<string, Action>
                {
                    ["open"] = this.OpenMain,
                    ["close"] = () => this.mainWindow.IsOpen = false,
                    ["trace-on"] = () => Diagnostics.Enabled = true,
                    ["trace-off"] = () => Diagnostics.Enabled = false,
                    ["scan"] = this.Scan,
                    ["changelog"] = () => this.changelogWindow.Show([]),
                    ["close-changelog"] = () => this.changelogWindow.IsOpen = false,
                    ["discord-reset"] = () => config.DiscordNoticeDismissed = false,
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
        this.mover.Stop("Plugin unloaded.");
        this.retainerMerger.Dispose();
        this.devBridge?.Dispose();
        Services.CommandManager.RemoveHandler(CommandName);
        Services.Framework.Update -= this.OnUpdate;
        this.watcher.Changed -= this.OnWatchedChanged;
        this.watcher.Dispose();
        Services.PluginInterface.UiBuilder.OpenConfigUi -= this.mainWindow.ShowSettings;
        Services.PluginInterface.UiBuilder.OpenMainUi -= this.OpenMain;
        Services.PluginInterface.UiBuilder.Draw -= this.windowSystem.Draw;
        this.windowSystem.RemoveAllWindows();
    }

    private static IReadOnlyList<Release> LoadChangelog()
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("CHANGELOG.md");
        if (stream is null)
            return [];

        using var reader = new StreamReader(stream);
        return Changelog.Parse(reader.ReadToEnd());
    }

    private static void MarkSeen(Configuration config, Version seen)
    {
        var version = seen.ToString();
        if (config.LastSeenVersion == version)
            return;

        config.LastSeenVersion = version;
        config.Save();
        Diagnostics.Event($"changelog seen up to {version}");
    }

    private void OpenMain() => this.mainWindow.IsOpen = true;

    private void OnWatchedChanged()
    {
        if (!this.mainWindow.IsOpen)
            this.mover.Stop("Stopped: window closed.");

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

        this.Subscribe(this.watched.Any || Diagnostics.Enabled || this.mover.Running);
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
        this.mover.Tick(framework.UpdateDelta);

        if (Diagnostics.Enabled && (this.sinceVerify += framework.UpdateDelta) >= VerifyInterval)
        {
            this.sinceVerify = TimeSpan.Zero;
            this.watcher.Verify();
        }

        if (!this.watched.Any)
        {
            this.Subscribe(Diagnostics.Enabled || this.mover.Running);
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