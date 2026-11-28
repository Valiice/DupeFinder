using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;

namespace DupeFinder;

internal readonly record struct Watched(bool Window, bool AtBell, bool Saddlebag)
{
    public bool Any => this.Window || this.AtBell || this.Saddlebag;
}

internal sealed class OpenWatcher : IDisposable
{
    private bool mismatched;

    public OpenWatcher()
    {
        Services.Condition.ConditionChange += this.OnConditionChange;
        Services.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, GameInventory.SaddlebagAddon, this.OnSaddlebagOpened);
        Services.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, GameInventory.SaddlebagAddon, this.OnSaddlebagClosed);
    }

    public event Action? Changed;

    public bool AtBell { get; private set; }

    public bool SaddlebagOpen { get; private set; }

    public void Dispose()
    {
        Services.AddonLifecycle.UnregisterListener(this.OnSaddlebagOpened, this.OnSaddlebagClosed);
        Services.Condition.ConditionChange -= this.OnConditionChange;
    }

    public void ReadCurrent()
    {
        this.AtBell = GameInventory.AtSummoningBell;
        this.SaddlebagOpen = GameInventory.SaddlebagOpen;
        Diagnostics.Event($"event start bell={this.AtBell} saddlebag={this.SaddlebagOpen}");
        this.Changed?.Invoke();
    }

    // A check can land in the frame where the game has changed and the event has not fired yet, so one miss is not reported.
    public void Verify()
    {
        var bell = GameInventory.AtSummoningBell;
        var saddlebag = GameInventory.SaddlebagOpen;
        var wasMismatched = this.mismatched;
        this.mismatched = bell != this.AtBell || saddlebag != this.SaddlebagOpen;
        Diagnostics.Changed("verify", this.mismatched && wasMismatched
            ? $"MISMATCH events(bell={this.AtBell} saddlebag={this.SaddlebagOpen}) game(bell={bell} saddlebag={saddlebag})"
            : "ok");
    }

    private void OnConditionChange(ConditionFlag flag, bool value)
    {
        if (flag != ConditionFlag.OccupiedSummoningBell)
            return;

        Diagnostics.Event($"event bell={value}");
        this.AtBell = value;
        this.Changed?.Invoke();
    }

    private void OnSaddlebagOpened(AddonEvent type, AddonArgs args) => this.SetSaddlebag(true);

    private void OnSaddlebagClosed(AddonEvent type, AddonArgs args) => this.SetSaddlebag(false);

    private void SetSaddlebag(bool open)
    {
        Diagnostics.Event($"event saddlebag={open}");
        this.SaddlebagOpen = open;
        this.Changed?.Invoke();
    }
}
