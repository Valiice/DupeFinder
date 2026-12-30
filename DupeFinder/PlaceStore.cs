using System.Text.Json;
using DupeFinder.Core;

namespace DupeFinder;

internal sealed class PlaceStore
{
    public const ulong Saddlebag = 0;

    private Dictionary<ulong, Place> places = [];

    public ulong Character { get; private set; }

    public IReadOnlyCollection<Place> Places => this.places.Values;

    public IReadOnlyDictionary<ulong, Place> All => this.places;

    public bool AnyRetainer => this.places.Count > (this.places.ContainsKey(Saddlebag) ? 1 : 0);

    private string FilePath => Path.Combine(Services.PluginInterface.ConfigDirectory.FullName, $"{this.Character:X}.json");

    public bool Contains(ulong id) => this.places.ContainsKey(id);

    public void Open(ulong character)
    {
        this.Character = character;
        this.places = this.Load();
        Diagnostics.Event($"character {character:X} loaded {this.places.Count} saved places");
    }

    public bool Remember(ulong id, string name, List<Pile> piles)
    {
        if (this.places.TryGetValue(id, out var old) && old.Name == name && old.Stacks.SequenceEqual(piles))
            return false;

        this.places[id] = new Place(name, piles);
        if (Diagnostics.Enabled)
            Diagnostics.Event($"remember {id:X} \"{name}\" {piles.Count} stacks: {string.Join(' ', piles.Select(p => $"{p.ItemId}{(p.Hq ? "hq" : string.Empty)}x{p.Quantity}"))}");
        try
        {
            File.WriteAllText(this.FilePath, JsonSerializer.Serialize(this.places));
        }
        catch (IOException e)
        {
            Services.Log.Warning(e, "Could not save the DupeFinder cache");
        }

        return true;
    }

    private Dictionary<ulong, Place> Load()
    {
        try
        {
            if (this.Character != 0 && File.Exists(this.FilePath))
                return JsonSerializer.Deserialize<Dictionary<ulong, Place>>(File.ReadAllText(this.FilePath)) ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            Services.Log.Warning(e, "Could not read the DupeFinder cache, starting empty");
        }

        return [];
    }
}