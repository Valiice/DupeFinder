using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DupeFinder;

// Addon helpers ported from LunaSort (MIT) and ECommons (MIT).
internal static unsafe class GameUi
{
    public const string RetainerList = "RetainerList";
    public const string SelectString = "SelectString";
    public const string SelectYesno = "SelectYesno";
    public const string Talk = "Talk";
    public static readonly string[] RetainerInventoryAddons = ["InventoryRetainer", "InventoryRetainerLarge"];

    public static AtkUnitBase* Get(string name)
    {
        var p = Services.GameGui.GetAddonByName(name, 1);
        return p.IsNull ? null : (AtkUnitBase*)p.Address;
    }

    public static bool IsReady(AtkUnitBase* a) =>
        a != null && a->IsVisible && a->UldManager.LoadedState == AtkLoadState.Loaded && a->IsFullyLoaded();

    public static bool IsReady(string name) => IsReady(Get(name));

    public static bool IsRetainerInventoryOpen()
    {
        foreach (var n in RetainerInventoryAddons)
            if (IsReady(n))
                return true;
        return false;
    }

    public static void Fire(AtkUnitBase* addon, bool updateState, params object?[] values)
    {
        var atk = (AtkValue*)Marshal.AllocHGlobal(values.Length * sizeof(AtkValue));
        try
        {
            for (var i = 0; i < values.Length; i++)
            {
                atk[i] = default;
                switch (values[i])
                {
                    case int v: atk[i].Type = AtkValueType.Int; atk[i].Int = v; break;
                    case uint v: atk[i].Type = AtkValueType.UInt; atk[i].UInt = v; break;
                    case bool v: atk[i].Type = AtkValueType.Bool; atk[i].Byte = (byte)(v ? 1 : 0); break;
                    case null: atk[i].Type = 0; break;
                    default: throw new ArgumentException($"Unsupported callback value {values[i]}");
                }
            }

            addon->FireCallback((uint)values.Length, atk, updateState);
        }
        finally
        {
            Marshal.FreeHGlobal((nint)atk);
        }
    }

    public static bool SelectRetainer(int index)
    {
        var a = Get(RetainerList);
        if (!IsReady(a))
            return false;

        Fire(a, true, 2, (uint)index, null, null);
        return true;
    }

    public static bool ClickTalk()
    {
        var a = Get(Talk);
        if (a == null || !a->IsVisible)
            return false;

        var evt = stackalloc AtkEvent[1];
        evt[0] = new AtkEvent
        {
            Listener = (AtkEventListener*)a,
            Target = &AtkStage.Instance()->AtkEventTarget,
            State = new AtkEventState { StateFlags = (AtkEventStateFlags)132 },
        };
        var data = stackalloc AtkEventData[1];
        new Span<byte>(data, sizeof(AtkEventData)).Clear();
        a->ReceiveEvent(AtkEventType.MouseDown, 0, evt, data);
        a->ReceiveEvent(AtkEventType.MouseClick, 0, evt, data);
        a->ReceiveEvent(AtkEventType.MouseUp, 0, evt, data);
        return true;
    }

    public static bool SelectStringEntry(string text)
    {
        var a = (AddonSelectString*)Get(SelectString);
        if (!IsReady((AtkUnitBase*)a))
            return false;

        var menu = &a->PopupMenu.PopupMenu;
        for (var i = 0; i < menu->EntryCount; i++)
        {
            var entry = ReadCString((byte*)menu->EntryNames[i].Value);
            if (entry.StartsWith(text, StringComparison.Ordinal))
            {
                Fire((AtkUnitBase*)a, true, i);
                return true;
            }
        }

        return false;
    }

    public static bool ClickYes()
    {
        var a = Get(SelectYesno);
        if (!IsReady(a))
            return false;

        Fire(a, true, 0);
        return true;
    }

    public static bool CloseRetainerInventory()
    {
        var agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.Retainer);
        if (agent == null || !agent->IsAgentActive())
            return false;

        agent->Hide();
        return true;
    }

    public static string ReadCString(byte* p) =>
        p == null ? string.Empty : PlainText(Dalamud.Game.Text.SeStringHandling.SeString.Parse(p));

    public static string PlainText(Dalamud.Game.Text.SeStringHandling.SeString s, bool onlyFirst = false)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var x in s.Payloads)
        {
            if (x is Dalamud.Game.Text.SeStringHandling.Payloads.TextPayload tp)
            {
                sb.Append(tp.Text);
                if (onlyFirst)
                    break;
            }

            if (x is Dalamud.Game.Text.SeStringHandling.Payloads.AutoTranslatePayload atp)
            {
                sb.Append(atp.Text);
                if (onlyFirst)
                    break;
            }

            if (x.Type == Dalamud.Game.Text.SeStringHandling.PayloadType.Unknown &&
                x.Encode().AsSpan().SequenceEqual(new byte[] { 0x02, 0x1d, 0x01, 0x03 }))
                sb.Append(' ');
        }

        return sb.ToString();
    }

    public static string AddonText(uint row, bool onlyFirst) =>
        PlainText(Dalamud.Utility.SeStringExtensions.ToDalamudString(
            Services.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRow(row).Text), onlyFirst);

    public static RetainerManager.Retainer* RetainerBySortedIndex(int index)
    {
        var rm = RetainerManager.Instance();
        if (rm == null || !rm->IsReady)
            return null;

        var r = rm->GetRetainerBySortedIndex((uint)index);
        return r != null && r->RetainerId != 0 ? r : null;
    }

    public static (ulong Id, string Name)? RetainerInfo(int index)
    {
        var r = RetainerBySortedIndex(index);
        return r == null ? null : (r->RetainerId, r->NameString);
    }

    public static ulong LastSelectedRetainerId()
    {
        var rm = RetainerManager.Instance();
        return rm == null ? 0 : rm->LastSelectedRetainerId;
    }

    public static int RetainerCount()
    {
        var rm = RetainerManager.Instance();
        return rm == null || !rm->IsReady ? 0 : rm->GetRetainerCount();
    }
}