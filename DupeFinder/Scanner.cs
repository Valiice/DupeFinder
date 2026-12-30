using DupeFinder.Core;
using Item = Lumina.Excel.Sheets.Item;

namespace DupeFinder;

internal sealed class Scanner(Configuration config)
{
    private readonly PlaceStore store = new();
    private ulong settledRetainer;
    private List<Pile>? carried;
    private bool saddlebagCounted;
    private bool stale;

    public IReadOnlyList<Duplicate> Duplicates { get; private set; } = [];

    public IReadOnlyList<string> Unscanned { get; private set; } = [];

    public IReadOnlyCollection<Place> Remembered => this.store.Places;

    public IReadOnlyDictionary<ulong, Place> RememberedById => this.store.All;

    public bool AnyRetainerScanned => this.store.AnyRetainer;

    public void Update(Watched watched)
    {
        var character = Services.PlayerState.ContentId;
        if (character != this.store.Character)
        {
            this.store.Open(character);
            this.settledRetainer = 0;
            this.stale = true;
        }

        if (character == 0)
        {
            this.Duplicates = [];
            this.Unscanned = [];
            return;
        }

        var active = watched.AtBell ? GameInventory.Active() : null;
        this.stale |= this.RememberRetainer(active);

        // An unopened saddlebag reads as loaded and empty, so an empty read must not replace what is remembered.
        if (watched.Saddlebag && GameInventory.Read(GameInventory.SaddleBags) is { Count: > 0 } bag)
            this.stale |= this.store.Remember(PlaceStore.Saddlebag, Place.Saddlebag, bag);

        if (watched.Window)
            this.Refresh();

        if (Diagnostics.Enabled && watched.Any)
            this.Trace(active, watched);
    }

    private void Refresh()
    {
        this.stale |= config.IncludeSaddlebag != this.saddlebagCounted;
        this.saddlebagCounted = config.IncludeSaddlebag;

        var nowCarried = config.IncludeInventory ? GameInventory.Read(GameInventory.Bags) : null;
        if (this.stale || !Same(nowCarried, this.carried))
        {
            this.carried = nowCarried;
            this.Duplicates = this.FindDuplicates();
            this.stale = false;
        }

        var unscanned = GameInventory.RetainerNames(id => !this.store.Contains(id));
        if (!unscanned.SequenceEqual(this.Unscanned))
            this.Unscanned = unscanned;
    }

    private static bool Same(List<Pile>? a, List<Pile>? b) =>
        a is null || b is null ? ReferenceEquals(a, b) : a.SequenceEqual(b);

    // After a switch the pages hold the previous retainer's items for about a second,
    // so a retainer is only trusted once the pages have matched its own item count.
    private bool RememberRetainer(ActiveRetainer? active)
    {
        if (active is not { } retainer || GameInventory.Read(GameInventory.RetainerPages) is not { } piles)
        {
            this.settledRetainer = 0;
            return false;
        }

        if (this.settledRetainer != retainer.Id)
            this.settledRetainer = piles.Count == retainer.ItemCount ? retainer.Id : 0;
        return this.settledRetainer == retainer.Id && this.store.Remember(retainer.Id, retainer.Name, piles);
    }

    private List<Duplicate> FindDuplicates()
    {
        var places = this.store.Places.Where(place => this.saddlebagCounted || place.Name != Place.Saddlebag);
        if (this.carried is not null)
            places = places.Prepend(new Place(Place.Inventory, this.carried));

        var sheet = Services.DataManager.GetExcelSheet<Item>();
        return DuplicateFinder.Find(places, item => (int)(sheet.GetRowOrDefault(item)?.StackSize ?? 1));
    }

    private void Trace(ActiveRetainer? active, Watched watched)
    {
        var activeText = active is { } r ? $"{r.Id:X} \"{r.Name}\" itemCount={r.ItemCount}" : "none";
        Diagnostics.Changed("state", $"{watched} active={activeText} settled={this.settledRetainer:X} owned=[{string.Join(", ", GameInventory.RetainerNames(_ => true))}] unscanned=[{string.Join(", ", this.Unscanned)}] retainerPages={GameInventory.LoadedAndUsed(GameInventory.RetainerPages)} saddle={GameInventory.LoadedAndUsed(GameInventory.SaddleBags)} bags={GameInventory.LoadedAndUsed(GameInventory.Bags)}");
        Diagnostics.Changed("dupes", string.Join(' ', this.Duplicates.Select(d => $"[item {d.ItemId} hq={d.Hq} total={d.Total} saves={d.SlotsSaved}: {string.Join(", ", d.Where.Select(h => $"{h.Place}={h.Quantity}({h.Slots})"))}]")));
    }
}