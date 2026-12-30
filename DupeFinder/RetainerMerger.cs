using System.Diagnostics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using DupeFinder.Core;
using Item = Lumina.Excel.Sheets.Item;

namespace DupeFinder;

internal sealed class RetainerMerger(Scanner scanner)
{
    private const ulong Bags = ulong.MaxValue;
    private const ulong Saddlebag = 0;

    private static readonly TimeSpan WindowTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MoveTimeout = TimeSpan.FromSeconds(2);

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Dictionary<string, long> throttles = new();
    private readonly Random rng = new();
    private readonly List<string> skipped = [];

    private IEnumerator<Wait>? flow;
    private Wait? current;
    private bool stopRequested;
    private int moved;
    private int freed;

    public bool Running { get; private set; }

    public string Status { get; private set; } = string.Empty;

    private long Now => this.clock.ElapsedMilliseconds;

    public void Start()
    {
        if (this.Running)
            return;

        if (!Services.ClientState.IsLoggedIn)
        {
            this.Status = "Not logged in.";
            return;
        }

        if (Services.Condition[ConditionFlag.InCombat])
        {
            this.Status = "In combat.";
            return;
        }

        if (!GameUi.IsReady(GameUi.RetainerList))
        {
            this.Status = "Open the retainer list at a summoning bell first.";
            return;
        }

        if (GameUi.RetainerCount() == 0)
        {
            this.Status = "No retainers found.";
            return;
        }

        this.moved = 0;
        this.freed = 0;
        this.skipped.Clear();
        this.stopRequested = false;
        this.Running = true;
        this.Status = "Starting...";
        this.flow = this.Flow().GetEnumerator();
        Services.Framework.Update += this.Tick;
        Diagnostics.Event("retainer merger start");
    }

    public void Stop(string status)
    {
        if (!this.Running)
            return;

        this.End(status);
    }

    public void Dispose() => this.End(null);

    private void End(string? status)
    {
        if (!this.Running)
            return;

        this.Running = false;
        Services.Framework.Update -= this.Tick;
        this.flow?.Dispose();
        this.flow = null;
        this.current = null;
        this.Status = status ?? (this.moved == 0 ? "Nothing to merge." : $"Moved {this.moved} stacks, freed {this.freed} slots.");
        Diagnostics.Event($"retainer merger stopped: {this.Status}");
    }

    private void Tick(IFramework _)
    {
        try
        {
            var midMove = this.current is { IsMove: true, Succeeded: false } && this.Now < this.current.DeadlineMs;
            if (!midMove)
            {
                if (this.stopRequested)
                {
                    this.End("Stopped.");
                    return;
                }

                if (Services.Condition[ConditionFlag.InCombat])
                {
                    this.End("Stopped: combat started.");
                    return;
                }
            }

            if (this.current != null)
            {
                if (this.Now < this.current.DelayUntilMs)
                    return;

                if (this.current.Until != null)
                {
                    if (this.current.Until())
                    {
                        this.current.Succeeded = true;
                    }
                    else if (this.Now < this.current.DeadlineMs)
                    {
                        return;
                    }
                    else if (!this.current.Soft)
                    {
                        this.End($"Stopped: timed out while {this.current.Label}.");
                        return;
                    }
                }
                else
                {
                    this.current.Succeeded = true;
                }
            }

            if (this.flow == null)
                return;

            if (!this.flow.MoveNext())
            {
                this.End(null);
                return;
            }

            this.current = this.flow.Current;
        }
        catch (Exception e)
        {
            Diagnostics.Event($"retainer merger error: {e}");
            this.End($"Stopped: {e.Message}");
        }
    }

    private IEnumerable<Wait> Flow()
    {
        var plan = this.BuildPlan();
        if (plan.Count == 0)
        {
            this.Status = "Nothing to merge.";
            yield break;
        }

        foreach (var job in plan)
            foreach (var w in this.RunJob(job))
                yield return w;
    }

    private sealed record Job(ulong TargetKey, string TargetName, List<Source> Sources);

    private sealed record Source(ulong Key, string Name, uint ItemId, bool Hq, int Quantity);

    private List<Job> BuildPlan()
    {
        var indices = RetainerIndices();
        var places = new Dictionary<ulong, (string Name, List<Pile> Stacks)>();

        foreach (var (id, place) in scanner.RememberedById)
        {
            if (indices.ContainsKey(id))
                places[id] = (place.Name, [.. place.Stacks]);
        }

        if (GameInventory.Read(GameInventory.Bags) is { } bags)
            places[Bags] = (Place.Inventory, bags);

        if (GameInventory.SaddlebagOpen && GameInventory.Read(GameInventory.SaddleBags) is { } saddle)
            places[Saddlebag] = (Place.Saddlebag, saddle);

        var sheet = Services.DataManager.GetExcelSheet<Item>();
        var jobs = new List<Job>();

        foreach (var group in places
            .SelectMany(p => p.Value.Stacks.Select(s => (Key: p.Key, Name: p.Value.Name, Pile: s)))
            .GroupBy(x => (x.Pile.ItemId, x.Pile.Hq))
            .Where(g => g.Count() > 1))
        {
            var size = Math.Max((int)(sheet.GetRowOrDefault(group.Key.ItemId)?.StackSize ?? 1), 1);
            if (size <= 1)
                continue;

            var ordered = group.OrderByDescending(x => x.Pile.Quantity).ToList();
            var target = ordered[0];
            var sources = ordered.Skip(1)
                .Select(x => new Source(x.Key, x.Name, x.Pile.ItemId, x.Pile.Hq, x.Pile.Quantity))
                .ToList();
            if (sources.Count == 0)
                continue;

            jobs.Add(new Job(target.Key, target.Name, sources));
        }

        return jobs;
    }

    private static Dictionary<ulong, int> RetainerIndices()
    {
        var map = new Dictionary<ulong, int>();
        var count = GameUi.RetainerCount();
        for (var i = 0; i < count; i++)
        {
            if (GameUi.RetainerInfo(i) is { } info)
                map[info.Id] = i;
        }

        return map;
    }

    private IEnumerable<Wait> RunJob(Job job)
    {
        var indices = RetainerIndices();

        foreach (var source in job.Sources)
        {
            if (source.Key != Bags)
            {
                if (source.Key == Saddlebag)
                {
                    if (!GameInventory.SaddlebagOpen)
                    {
                        this.skipped.Add(source.Name);
                        continue;
                    }
                }
                else if (indices.TryGetValue(source.Key, out var index))
                {
                    foreach (var w in this.OpenRetainer(index, source.Name))
                        yield return w;

                    var ok = false;
                    foreach (var w in this.Withdraw(source.ItemId, source.Hq, r => ok = r))
                        yield return w;

                    foreach (var w in this.CloseRetainer())
                        yield return w;

                    if (!ok)
                    {
                        this.skipped.Add(source.Name);
                        continue;
                    }
                }
                else
                {
                    this.skipped.Add(source.Name);
                    continue;
                }
            }

            if (job.TargetKey == Bags)
            {
                foreach (var w in this.MergeInBags(source.ItemId, source.Hq))
                    yield return w;
            }
            else if (job.TargetKey == Saddlebag)
            {
                foreach (var w in this.DepositSaddlebag(source.ItemId, source.Hq))
                    yield return w;
            }
            else if (indices.TryGetValue(job.TargetKey, out var targetIndex))
            {
                foreach (var w in this.OpenRetainer(targetIndex, job.TargetName))
                    yield return w;

                foreach (var w in this.Deposit(source.ItemId, source.Hq))
                    yield return w;

                foreach (var w in this.CloseRetainer())
                    yield return w;
            }
        }
    }

    private IEnumerable<Wait> OpenRetainer(int index, string name)
    {
        yield return this.Until(() => GameUi.IsReady(GameUi.RetainerList), "waiting for the retainer list");
        yield return this.HumanDelay();
        yield return this.Until(() => this.Throttle("select", 1000) && GameUi.SelectRetainer(index), $"selecting {name}");
        yield return this.Until(() =>
        {
            if (GameUi.IsReady(GameUi.SelectString))
                return true;
            if (this.Throttle("talk", 500))
                GameUi.ClickTalk();
            return false;
        }, $"opening {name}");
        yield return this.HumanDelay();
        yield return this.Until(() => this.Throttle("entrust", 1000) && GameUi.SelectStringEntry(GameUi.AddonText(2378, true)), "choosing 'Entrust or withdraw items'");
        yield return this.Until(() => GameUi.IsRetainerInventoryOpen() && GameInventory.ReadSlots(GameInventory.RetainerPages) != null, $"loading {name}'s inventory");
        yield return this.HumanDelay();
    }

    private IEnumerable<Wait> CloseRetainer()
    {
        yield return this.Until(() =>
        {
            if (!GameUi.IsRetainerInventoryOpen())
                return GameUi.IsReady(GameUi.SelectString);
            if (this.Throttle("closeinv", 1000))
                GameUi.CloseRetainerInventory();
            return false;
        }, "closing the item window");
        yield return this.HumanDelay();
        yield return this.Until(() => this.Throttle("quit", 1000) && GameUi.SelectStringEntry(GameUi.AddonText(2383, false)), "choosing 'Quit'");
        yield return this.Until(() =>
        {
            if (GameUi.IsReady(GameUi.RetainerList))
                return true;
            if (this.Throttle("leave", 500))
            {
                GameUi.ClickTalk();
                GameUi.ClickYes();
            }

            return false;
        }, "returning to the retainer list");
        yield return this.HumanDelay();
    }

    private IEnumerable<Wait> Withdraw(uint itemId, bool hq, Action<bool> result)
    {
        var pages = GameInventory.ReadSlots(GameInventory.RetainerPages);
        if (pages is null)
        {
            result(false);
            yield break;
        }

        var stack = pages
            .Where(s => s.ItemId == itemId && s.Hq == hq)
            .OrderBy(s => s.Quantity)
            .FirstOrDefault();
        if (stack.ItemId == 0)
        {
            result(false);
            yield break;
        }

        if (GameInventory.FirstEmpty(GameInventory.Bags) is not { } free)
        {
            result(false);
            yield break;
        }

        var ok = false;
        foreach (var w in this.Move(new SlotRef(stack.Container, stack.Slot), new SlotRef(free.Container, free.Slot), $"withdraw {itemId}", r => ok = r))
            yield return w;
        result(ok);
    }

    private IEnumerable<Wait> Deposit(uint itemId, bool hq)
    {
        var bag = GameInventory.ReadSlots(GameInventory.Bags);
        if (bag is null)
            yield break;

        var carried = bag
            .Where(s => s.ItemId == itemId && s.Hq == hq)
            .OrderBy(s => s.Quantity)
            .FirstOrDefault();
        if (carried.ItemId == 0)
            yield break;

        var pages = GameInventory.ReadSlots(GameInventory.RetainerPages);
        if (pages is null)
            yield break;

        var size = StackSize(itemId);
        var target = pages
            .Where(s => s.ItemId == itemId && s.Hq == hq && s.Quantity < size)
            .OrderByDescending(s => s.Quantity)
            .FirstOrDefault();

        SlotRef to;
        if (target.ItemId != 0)
            to = new SlotRef(target.Container, target.Slot);
        else if (GameInventory.FirstEmpty(GameInventory.RetainerPages) is { } empty)
            to = new SlotRef(empty.Container, empty.Slot);
        else
            yield break;

        foreach (var w in this.Move(new SlotRef(carried.Container, carried.Slot), to, $"deposit {itemId}", _ => { }))
            yield return w;
    }

    private IEnumerable<Wait> MergeInBags(uint itemId, bool hq)
    {
        var bag = GameInventory.ReadSlots(GameInventory.Bags);
        if (bag is null)
            yield break;

        var stacks = bag
            .Where(s => s.ItemId == itemId && s.Hq == hq)
            .OrderByDescending(s => s.Quantity)
            .ToList();
        if (stacks.Count < 2)
            yield break;

        var size = StackSize(itemId);
        var target = stacks.FirstOrDefault(s => s.Quantity < size);
        if (target.ItemId == 0)
            yield break;

        var source = stacks.LastOrDefault(s => s.Container != target.Container || s.Slot != target.Slot);
        if (source.ItemId == 0)
            yield break;

        foreach (var w in this.Move(new SlotRef(source.Container, source.Slot), new SlotRef(target.Container, target.Slot), $"merge {itemId}", _ => { }))
            yield return w;
    }

    private IEnumerable<Wait> DepositSaddlebag(uint itemId, bool hq)
    {
        if (!GameInventory.SaddlebagOpen)
            yield break;

        var bag = GameInventory.ReadSlots(GameInventory.Bags);
        if (bag is null)
            yield break;

        var carried = bag
            .Where(s => s.ItemId == itemId && s.Hq == hq)
            .OrderBy(s => s.Quantity)
            .FirstOrDefault();
        if (carried.ItemId == 0)
            yield break;

        var saddle = GameInventory.ReadSlots(GameInventory.SaddleBags);
        if (saddle is null)
            yield break;

        var size = StackSize(itemId);
        var target = saddle
            .Where(s => s.ItemId == itemId && s.Hq == hq && s.Quantity < size)
            .OrderByDescending(s => s.Quantity)
            .FirstOrDefault();

        SlotRef to;
        if (target.ItemId != 0)
            to = new SlotRef(target.Container, target.Slot);
        else if (GameInventory.FirstEmpty(GameInventory.SaddleBags) is { } empty)
            to = new SlotRef(empty.Container, empty.Slot);
        else
            yield break;

        foreach (var w in this.Move(new SlotRef(carried.Container, carried.Slot), to, $"deposit {itemId}", _ => { }))
            yield return w;
    }

    private IEnumerable<Wait> Move(SlotRef from, SlotRef to, string what, Action<bool> result)
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var before = GameInventory.ReadSlot(from);
            if (before is null)
            {
                result(true);
                yield break;
            }

            GameInventory.Move(from, to);
            var w = this.Until(() => !Equals(GameInventory.ReadSlot(from), before), $"moving {what}", MoveTimeout, soft: true);
            w.IsMove = true;
            yield return w;

            if (w.Succeeded)
            {
                this.moved++;
                if (GameInventory.ReadSlot(from) is null)
                    this.freed++;
                result(true);
                yield break;
            }
        }

        this.skipped.Add(what);
        result(false);
    }

    private static int StackSize(uint itemId) =>
        Math.Max((int)(Services.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId)?.StackSize ?? 1), 1);

    private Wait Until(Func<bool> cond, string label, TimeSpan? timeout = null, bool soft = false) => new()
    {
        Until = cond,
        Label = label,
        Soft = soft,
        DeadlineMs = this.Now + (long)(timeout ?? WindowTimeout).TotalMilliseconds,
    };

    private Wait Delay(int ms) => new() { DelayUntilMs = this.Now + ms, Label = "delay" };

    private Wait HumanDelay()
    {
        const int b = 300;
        return this.Delay(b + this.rng.Next(-b / 4, b / 4 + 1));
    }

    private bool Throttle(string key, int ms)
    {
        if (this.throttles.TryGetValue(key, out var t) && this.Now < t)
            return false;

        this.throttles[key] = this.Now + ms;
        return true;
    }

    private sealed class Wait
    {
        public Func<bool>? Until;
        public long DeadlineMs;
        public long DelayUntilMs;
        public bool Soft;
        public string Label = string.Empty;
        public bool Succeeded;
        public bool IsMove;
    }
}