using Dalamud.Game.ClientState.Conditions;
using DupeFinder.Core;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace DupeFinder;

internal readonly record struct ActiveRetainer(ulong Id, string Name, int ItemCount);

internal static unsafe class GameInventory
{
    public static readonly InventoryType[] Bags =
        [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    public static readonly InventoryType[] SaddleBags =
        [InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];

    public static readonly InventoryType[] RetainerPages =
    [
        InventoryType.RetainerPage1, InventoryType.RetainerPage2, InventoryType.RetainerPage3, InventoryType.RetainerPage4,
        InventoryType.RetainerPage5, InventoryType.RetainerPage6, InventoryType.RetainerPage7,
    ];

    public const string SaddlebagAddon = "InventoryBuddy";

    public static bool AtSummoningBell => Services.Condition[ConditionFlag.OccupiedSummoningBell];

    public static bool SaddlebagOpen => Services.GameGui.GetAddonByName(SaddlebagAddon).IsVisible;

    public static ActiveRetainer? Active()
    {
        var retainer = RetainerManager.Instance()->GetActiveRetainer();
        return retainer == null || retainer->RetainerId == 0
            ? null
            : new ActiveRetainer(retainer->RetainerId, retainer->NameString, retainer->ItemCount);
    }

    public static List<string> RetainerNames(Func<ulong, bool> include)
    {
        var names = new List<string>();
        foreach (ref readonly var retainer in RetainerManager.Instance()->Retainers)
        {
            if (retainer.RetainerId != 0 && include(retainer.RetainerId))
                names.Add(retainer.NameString);
        }

        return names;
    }

    public static List<Pile>? Read(InventoryType[] types)
    {
        var manager = InventoryManager.Instance();
        var first = manager->GetInventoryContainer(types[0]);
        if (first == null || !first->IsLoaded)
            return null;

        var piles = new List<Pile>(first->Size * types.Length);
        foreach (var type in types)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded)
                continue;

            for (var i = 0; i < container->Size; i++)
            {
                ref readonly var item = ref container->Items[i];
                if (item.ItemId != 0)
                    piles.Add(new Pile(item.ItemId, item.Flags.HasFlag(InventoryItem.ItemFlags.HighQuality), item.Quantity));
            }
        }

        return piles;
    }

    public static string LoadedAndUsed(InventoryType[] types)
    {
        var manager = InventoryManager.Instance();
        var parts = new string[types.Length];
        for (var t = 0; t < types.Length; t++)
        {
            var container = manager->GetInventoryContainer(types[t]);
            if (container == null)
            {
                parts[t] = "null";
                continue;
            }

            var used = 0;
            for (var i = 0; i < container->Size; i++)
                used += container->Items[i].ItemId != 0 ? 1 : 0;
            parts[t] = $"{(container->IsLoaded ? 'Y' : 'n')}{used}";
        }

        return string.Join(' ', parts);
    }
}
