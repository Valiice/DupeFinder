using FFXIVClientStructs.FFXIV.Client.Game;
using Item = Lumina.Excel.Sheets.Item;

namespace DupeFinder;

internal sealed unsafe class InventoryMover
{
    private static readonly TimeSpan MoveDelay = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(2);
    private const int MaxAttempts = 2;

    private readonly HashSet<(uint ItemId, bool Hq)> only = [];
    private readonly HashSet<(InventoryType Container, int Slot)> failed = [];
    private bool all;
    private SlotStack? from;
    private SlotStack? to;
    private TimeSpan timer;
    private int attempts;
    private int moved;
    private int freed;

    public bool Running { get; private set; }

    public string Status { get; private set; } = string.Empty;

    public void StartAll()
    {
        this.only.Clear();
        this.all = true;
        this.Begin();
    }

    public void StartItem(uint itemId, bool hq)
    {
        this.only.Clear();
        this.only.Add((itemId, hq));
        this.all = false;
        this.Begin();
    }

    public void Stop(string status)
    {
        if (!this.Running)
            return;

        this.Running = false;
        this.from = null;
        this.to = null;
        this.failed.Clear();
        this.Status = status;
        Diagnostics.Event($"mover stopped: {status}");
    }

    public void Tick(TimeSpan delta)
    {
        if (!this.Running)
            return;

        this.timer += delta;

        if (this.from is { } pending)
        {
            this.Confirm(pending);
            return;
        }

        if (this.timer < MoveDelay)
            return;

        this.timer = TimeSpan.Zero;
        this.Step();
    }

    private void Begin()
    {
        this.from = null;
        this.to = null;
        this.timer = TimeSpan.Zero;
        this.attempts = 0;
        this.moved = 0;
        this.freed = 0;
        this.failed.Clear();
        this.Running = true;
        this.Status = "Merging...";
        Diagnostics.Event(this.all ? "mover start all" : $"mover start {string.Join(',', this.only)}");
    }

    private void Step()
    {
        var stacks = ReadAccessible();
        if (stacks is null)
        {
            this.Stop("Stopped: the inventory could not be read.");
            return;
        }

        var move = this.Pick(stacks);
        if (move is null)
        {
            this.Stop(this.moved == 0 ? "Nothing to merge." : $"Merged {this.moved} stacks, freed {this.freed} slots.");
            return;
        }

        this.from = move.Value.From;
        this.to = move.Value.To;
        this.timer = TimeSpan.Zero;
        this.Issue(move.Value.From, move.Value.To);
    }

    private void Confirm(SlotStack pending)
    {
        if (!IsAccessible(pending.Container))
        {
            this.Stop("Stopped: the container closed.");
            return;
        }

        var stacks = ReadAccessible();
        if (stacks is null)
        {
            this.Stop("Stopped: the inventory could not be read.");
            return;
        }

        var now = stacks.FirstOrDefault(s => s.Container == pending.Container && s.Slot == pending.Slot);
        if (now.ItemId != pending.ItemId || now.Quantity != pending.Quantity)
        {
            this.moved++;
            if (now.ItemId == 0)
                this.freed++;
            this.from = null;
            this.to = null;
            this.attempts = 0;
            this.timer = TimeSpan.Zero;
            return;
        }

        if (this.timer < ConfirmTimeout)
            return;

        if (++this.attempts >= MaxAttempts)
        {
            this.failed.Add((pending.Container, pending.Slot));
            this.from = null;
            this.to = null;
            this.attempts = 0;
            this.timer = TimeSpan.Zero;
            return;
        }

        this.timer = TimeSpan.Zero;
        this.Issue(pending, this.to!.Value);
    }

    // Smallest stack into the largest stack that still has room. A source is only
    // picked when it is smaller than the target, so a full stack never swaps with a
    // partial one forever.
    private (SlotStack From, SlotStack To)? Pick(List<SlotStack> stacks)
    {
        var sheet = Services.DataManager.GetExcelSheet<Item>();
        foreach (var group in stacks.GroupBy(s => (s.ItemId, s.Hq)))
        {
            if (!this.all && !this.only.Contains(group.Key))
                continue;

            var size = Math.Max((int)(sheet.GetRowOrDefault(group.Key.ItemId)?.StackSize ?? 1), 1);
            if (size <= 1)
                continue;

            var ordered = group
                .Where(s => !this.failed.Contains((s.Container, s.Slot)))
                .OrderByDescending(s => s.Quantity)
                .ToList();
            if (ordered.Count < 2)
                continue;

            var target = ordered.FirstOrDefault(s => s.Quantity < size);
            if (target.ItemId == 0)
                continue;

            var source = ordered.LastOrDefault(s =>
                (s.Container != target.Container || s.Slot != target.Slot) && s.Quantity < target.Quantity);
            if (source.ItemId == 0)
                continue;

            return (source, target);
        }

        return null;
    }

    private void Issue(SlotStack from, SlotStack to)
    {
        var manager = InventoryManager.Instance();
        if (manager == null)
            return;

        var result = manager->MoveItemSlot(from.Container, (ushort)from.Slot, to.Container, (ushort)to.Slot);
        Diagnostics.Event($"move {from.ItemId}{(from.Hq ? "hq" : string.Empty)} x{from.Quantity} {from.Container}:{from.Slot} -> {to.Container}:{to.Slot} result={result}");
    }

    private static bool IsAccessible(InventoryType container) => container switch
    {
        InventoryType.Inventory1 or InventoryType.Inventory2 or InventoryType.Inventory3 or InventoryType.Inventory4 => true,
        InventoryType.SaddleBag1 or InventoryType.SaddleBag2 or InventoryType.PremiumSaddleBag1 or InventoryType.PremiumSaddleBag2 => GameInventory.SaddlebagOpen,
        _ => RetainerAccessible(),
    };

    private static bool RetainerAccessible() =>
        GameInventory.RetainerOpen && GameInventory.AtSummoningBell &&
        GameInventory.Active() is { } retainer &&
        GameInventory.ReadSlots(GameInventory.RetainerPages) is { } pages && pages.Count == retainer.ItemCount;

    private static List<SlotStack>? ReadAccessible()
    {
        var stacks = GameInventory.ReadSlots(GameInventory.Bags);
        if (stacks is null)
            return null;

        if (GameInventory.SaddlebagOpen && GameInventory.ReadSlots(GameInventory.SaddleBags) is { } bag)
            stacks.AddRange(bag);

        if (RetainerAccessible() && GameInventory.ReadSlots(GameInventory.RetainerPages) is { } pages)
            stacks.AddRange(pages);

        return stacks;
    }
}