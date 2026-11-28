namespace DupeFinder.Core;

public readonly record struct Pile(uint ItemId, bool Hq, int Quantity);

public sealed record Place(string Name, IReadOnlyList<Pile> Stacks)
{
    public const string Inventory = "Inventory";
    public const string Saddlebag = "Saddlebag";
}

public sealed record Holding(string Place, int Quantity, int Slots);

public sealed record Duplicate(uint ItemId, bool Hq, int Total, int SlotsSaved, IReadOnlyList<Holding> Where);

public static class DuplicateFinder
{
    public static List<Duplicate> Find(IEnumerable<Place> places, Func<uint, int> stackSize) =>
        [.. places
            .SelectMany(place => place.Stacks.Select(pile => (Place: place.Name, Pile: pile)))
            .GroupBy(x => (x.Pile.ItemId, x.Pile.Hq))
            .Select(group => group.ToList())
            .Where(piles => piles.Count > 1)
            .Select(piles => Merge(piles, stackSize))
            .Where(duplicate => duplicate.SlotsSaved > 0)
            .OrderBy(duplicate => duplicate.ItemId)
            .ThenBy(duplicate => duplicate.Hq)];

    private static Duplicate Merge(List<(string Place, Pile Pile)> piles, Func<uint, int> stackSize)
    {
        var (itemId, hq, _) = piles[0].Pile;
        var size = Math.Max(stackSize(itemId), 1);
        var total = piles.Sum(x => x.Pile.Quantity);
        var slotsNeeded = (total + size - 1) / size;
        var where = piles
            .GroupBy(x => x.Place)
            .Select(place => new Holding(place.Key, place.Sum(x => x.Pile.Quantity), place.Count()))
            .ToList();
        return new Duplicate(itemId, hq, total, piles.Count - slotsNeeded, where);
    }
}
