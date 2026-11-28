using System.Text.Json;
using DupeFinder.Core;
using Xunit;

namespace DupeFinder.Tests;

public class DuplicateFinderTests
{
    private static List<Duplicate> Find(params Place[] places) => DuplicateFinder.Find(places, _ => 999);

    [Fact]
    public void SameItemOnTwoRetainersIsADuplicate()
    {
        var found = Assert.Single(Find(
            new Place("Alice", [new Pile(1, false, 10), new Pile(2, false, 5)]),
            new Place("Bob", [new Pile(1, false, 20)])));

        Assert.Equal((1u, 30, 1), (found.ItemId, found.Total, found.SlotsSaved));
        Assert.Equal([new Holding("Alice", 10, 1), new Holding("Bob", 20, 1)], found.Where);
    }

    [Fact]
    public void HqAndNqDoNotMerge() =>
        Assert.Empty(Find(new Place("Alice", [new Pile(1, true, 10)]), new Place("Bob", [new Pile(1, false, 10)])));

    [Fact]
    public void FullStacksAreNotDuplicates() =>
        Assert.Empty(Find(new Place("Alice", [new Pile(1, false, 999)]), new Place("Bob", [new Pile(1, false, 999)])));

    [Fact]
    public void UnstackableItemsAreNotDuplicates() =>
        Assert.Empty(DuplicateFinder.Find([new Place("Alice", [new Pile(1, false, 1), new Pile(1, false, 1)])], _ => 1));

    [Fact]
    public void SplitStacksInOnePlaceCount()
    {
        var found = Assert.Single(Find(new Place("Alice", [new Pile(1, false, 600), new Pile(1, false, 600), new Pile(1, false, 100)])));
        Assert.Equal(1, found.SlotsSaved);
        Assert.Equal([new Holding("Alice", 1300, 3)], found.Where);
    }

    [Fact]
    public void StackSurvivesTheJsonCache()
    {
        var stack = new Pile(5111, true, 42);
        Assert.Equal(stack, JsonSerializer.Deserialize<Pile>(JsonSerializer.Serialize(stack)));
    }
}
