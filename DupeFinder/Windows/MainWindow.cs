using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using DupeFinder.Core;
using Item = Lumina.Excel.Sheets.Item;

namespace DupeFinder.Windows;

internal sealed class MainWindow : Window
{
    private const float IconSize = 32;
    private const float MinHeight = 160;
    private const string Title = "DUPE FINDER";
    private const string Tidy = "all tidy";

    private static readonly Vector2 StartSize = new(460, 480);

    private static readonly string[] SortLabels = ["Name", "Slots freed", "Total amount"];

    private static readonly Vector4[] RetainerColors =
    [
        Theme.Amber,
        new(0.74f, 0.58f, 0.98f, 1f),
        new(0.96f, 0.55f, 0.76f, 1f),
        new(0.98f, 0.50f, 0.40f, 1f),
        new(0.95f, 0.88f, 0.45f, 1f),
        new(0.86f, 0.45f, 0.95f, 1f),
        new(0.80f, 0.66f, 0.50f, 1f),
        new(0.72f, 0.86f, 0.36f, 1f),
        new(0.88f, 0.28f, 0.44f, 1f),
        new(0.62f, 0.63f, 0.31f, 1f),
    ];

    private readonly Configuration config;
    private readonly Scanner scanner;
    private readonly InventoryMover mover;
    private readonly RetainerMerger retainerMerger;
    private bool showSettings;

    private IReadOnlyList<Duplicate>? shownDuplicates;
    private Row[] rows = [];
    private PillText[] legend = [];
    private string summary = string.Empty;
    private IReadOnlyList<string>? shownUnscanned;
    private bool shownAnyScanned = true;
    private string notice = string.Empty;

    public MainWindow(Configuration config, Scanner scanner, InventoryMover mover, RetainerMerger retainerMerger)
        : base("DupeFinder###DupeFinderMain", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar)
    {
        this.config = config;
        this.scanner = scanner;
        this.mover = mover;
        this.retainerMerger = retainerMerger;
        this.Size = StartSize;
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public Action? VisibilityChanged { get; init; }

    public void ShowSettings()
    {
        this.showSettings = true;
        this.IsOpen = true;
    }

    public override void OnOpen() => this.VisibilityChanged?.Invoke();

    public override void OnClose() => this.VisibilityChanged?.Invoke();

    public override void PreDraw() => Theme.PushWindow();

    public override void PostDraw() => Theme.PopWindow();

    public override void Draw()
    {
        this.Refresh();
        var scale = ImGuiHelpers.GlobalScale;
        this.DrawHeader();
        if (this.showSettings)
            this.DrawSettings();

        if (!this.config.DiscordNoticeDismissed)
        {
            DiscordNotice.Draw(
                this.config,
                "We now have a Discord!",
                "Help, ideas and release news for all of Vali's plugins.",
                "Join",
                ImGui.GetContentRegionAvail().X,
                markNew: false);
        }

        if (this.notice.Length > 0)
        {
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Theme.Amber, this.notice);
            ImGui.PopTextWrapPos();
        }

        if (this.rows.Length > 0 || this.mover.Running || this.retainerMerger.Running)
            this.DrawMergeControls();

        if (this.rows.Length == 0)
        {
            ImGui.TextColored(Theme.Muted, "No duplicates found.");
            return;
        }

        DrawPills(this.legend);
        ImGui.Dummy(new Vector2(0, 4 * scale));
        if (ImGui.BeginChild("items"))
        {
            foreach (var row in this.rows)
            {
                this.DrawRow(row);
                ImGui.Dummy(new Vector2(0, 4 * scale));
            }
        }

        ImGui.EndChild();
    }

    private static string Slots(int count) => count == 1 ? "1 slot" : $"{count} slots";

    private static Row ToRow(Duplicate duplicate, Item? item, Dictionary<string, Vector4> colors)
    {
        var name = item?.Name.ToString() ?? $"Item {duplicate.ItemId}";
        return new Row(
            duplicate.ItemId,
            (uint)(item?.Icon ?? 0),
            duplicate.Hq,
            duplicate.Hq ? $"{name} {SeIconChar.HighQuality.ToIconString()}" : name,
            $"{duplicate.Total:N0} in total, merging frees {Slots(duplicate.SlotsSaved)}",
            [.. duplicate.Where.Select(holding => new PillText(
                $"{holding.Place}  {holding.Quantity:N0}",
                $"{holding.Quantity:N0} in {Slots(holding.Slots)}",
                colors.GetValueOrDefault(holding.Place, Theme.Blue)))]);
    }

    private void DrawRow(Row row)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (row.Icon != 0)
        {
            var icon = Services.TextureProvider.GetFromGameIcon(new GameIconLookup(row.Icon, itemHq: row.Hq)).GetWrapOrEmpty();
            ImGui.Image(icon.Handle, new Vector2(IconSize * scale));
            ImGui.SameLine();
        }

        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Bright, row.Name);
        ImGui.TextColored(Theme.Muted, row.Detail);
        DrawPills(row.Pills);
        using (Theme.ControlColors())
        using (Theme.ControlStyle())
        {
            if (this.mover.Running)
            {
                if (ImGui.SmallButton("Stop"))
                    this.mover.Stop("Stopped.");
            }
            else if (ImGui.SmallButton("Merge"))
            {
                this.mover.StartItem(row.ItemId, row.Hq);
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Move the smaller stacks into the bigger stack. Only stacks in the open containers are moved.");
        }

        ImGui.EndGroup();
    }

    private void DrawMergeControls()
    {
        using (Theme.ControlColors())
        using (Theme.ControlStyle())
        {
            if (this.mover.Running)
            {
                if (ImGui.Button("Stop merging"))
                    this.mover.Stop("Stopped.");
            }
            else if (ImGui.Button("Merge all stacks"))
            {
                this.mover.StartAll();
            }

            if (this.mover.Status.Length > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, this.mover.Status);
            }

            if (this.retainerMerger.Running)
            {
                if (ImGui.Button("Stop retainer merge"))
                    this.retainerMerger.Stop("Stopped.");
            }
            else if (ImGui.Button("Merge across retainers"))
            {
                this.retainerMerger.Start();
            }

            if (this.retainerMerger.Status.Length > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, this.retainerMerger.Status);
            }
        }

        ImGui.Dummy(new Vector2(0, 4 * ImGuiHelpers.GlobalScale));
    }

    private static void DrawPills(PillText[] pills)
    {
        for (var i = 0; i < pills.Length; i++)
        {
            var pill = pills[i];
            if (i > 0)
            {
                ImGui.SameLine();
                if (ImGui.GetContentRegionAvail().X < Theme.PillWidth(pill.Text))
                    ImGui.NewLine();
            }

            Theme.Pill(pill.Text, pill.Color);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(pill.Hint);
        }
    }

    private static PillText[] ToLegend(IReadOnlyList<Duplicate> duplicates, Dictionary<string, Vector4> colors) =>
        [.. colors
            .Select(color => (Place: color.Key, Color: color.Value, Items: duplicates.Count(d => d.Where.Any(h => h.Place == color.Key))))
            .Where(entry => entry.Items > 0)
            .Select(entry => new PillText(entry.Place, entry.Items == 1 ? "1 duplicate item here" : $"{entry.Items} duplicate items here", entry.Color))];

    // The scanner replaces its lists only when their content changes, so display text is built per change, not per frame.
    private void Refresh()
    {
        var duplicates = this.scanner.Duplicates;
        if (!ReferenceEquals(duplicates, this.shownDuplicates))
        {
            this.shownDuplicates = duplicates;
            var sheet = Services.DataManager.GetExcelSheet<Item>();
            var colors = this.PlaceColors();
            this.legend = ToLegend(duplicates, colors);
            var byName = duplicates
                .Select(duplicate => (Duplicate: duplicate, Row: ToRow(duplicate, sheet.GetRowOrDefault(duplicate.ItemId), colors)))
                .OrderBy(x => x.Row.Name, StringComparer.OrdinalIgnoreCase);
            var sorted = this.config.Sort switch
            {
                SortBy.SlotsFreed => byName.OrderByDescending(x => x.Duplicate.SlotsSaved),
                SortBy.Total => byName.OrderByDescending(x => x.Duplicate.Total),
                _ => byName,
            };
            this.rows = [.. sorted.Select(x => x.Row)];
            var slots = duplicates.Sum(duplicate => duplicate.SlotsSaved);
            this.summary = slots > 0 ? $"{Slots(slots)} to free" : string.Empty;
        }

        var unscanned = this.scanner.Unscanned;
        var anyScanned = this.scanner.AnyRetainerScanned;
        if (!ReferenceEquals(unscanned, this.shownUnscanned) || anyScanned != this.shownAnyScanned)
        {
            this.shownUnscanned = unscanned;
            this.shownAnyScanned = anyScanned;
            this.notice = unscanned.Count > 0
                ? $"Not read yet: {string.Join(", ", unscanned)}. Open each one at a summoning bell."
                : anyScanned ? string.Empty : "Open each retainer at a summoning bell once so their items can be read.";
        }
    }

    // Remembered order never changes, so a retainer keeps its colour while others come and go from the list.
    private Dictionary<string, Vector4> PlaceColors()
    {
        var colors = new Dictionary<string, Vector4> { [Place.Inventory] = Theme.Blue, [Place.Saddlebag] = Theme.Green };
        var next = 0;
        foreach (var place in this.scanner.Remembered)
        {
            if (colors.TryAdd(place.Name, RetainerColors[next % RetainerColors.Length]))
                next++;
        }

        return colors;
    }

    private void DrawHeader()
    {
        var status = this.summary.Length > 0 ? this.summary : Tidy;
        ImGui.TextColored(Theme.Muted, Title);
        ImGui.SameLine();
        ImGui.TextColored(this.summary.Length > 0 ? Theme.Amber : Theme.Green, status);

        var style = ImGui.GetStyle();
        var cog = FontAwesomeIcon.Cog.ToIconString();
        var times = FontAwesomeIcon.Times.ToIconString();
        ImGui.PushFont(UiBuilder.IconFont);
        var width = ImGui.CalcTextSize(cog).X + ImGui.CalcTextSize(times).X + (style.FramePadding.X * 4) + style.ItemSpacing.X;
        ImGui.PopFont();
        if (this.config.ShowHeaderLinks)
            width += Theme.LinksWidth;

        var headerWidth = ImGui.CalcTextSize(Title).X + ImGui.CalcTextSize(status).X + width + (style.ItemSpacing.X * 2) + (style.WindowPadding.X * 2);
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(headerWidth / ImGuiHelpers.GlobalScale, MinHeight),
            MaximumSize = new Vector2(float.MaxValue),
        };
        ImGui.SameLine(ImGui.GetWindowWidth() - style.WindowPadding.X - width);
        if (this.config.ShowHeaderLinks)
            Theme.DrawLinks();
        if (Theme.HeaderButton(cog, "Settings"))
            this.showSettings = !this.showSettings;
        ImGui.SameLine();
        if (Theme.HeaderButton(times, "Hide. /dupes brings it back."))
            this.IsOpen = false;
    }

    private void DrawSettings()
    {
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Theme.Track);
        ImGui.PushStyleColor(ImGuiCol.CheckMark, Theme.Amber);
        this.Toggle("Count my inventory", this.config.IncludeInventory, v => this.config.IncludeInventory = v, "Off: stacks in your inventory are ignored.");
        this.Toggle("Count my saddlebag", this.config.IncludeSaddlebag, v => this.config.IncludeSaddlebag = v, "Off: stacks in your chocobo saddlebag are ignored.");
        this.DrawSortPicker();
        this.Toggle("Debug trace", this.config.DebugTrace, v => this.config.DebugTrace = Diagnostics.Enabled = v, $"Records what is read from retainers and what counts as a duplicate, for troubleshooting.{Environment.NewLine}{Diagnostics.TracePath}");
        this.Toggle("Show Support and Discord buttons", this.config.ShowHeaderLinks, v => this.config.ShowHeaderLinks = v, "Off: the header shows only the settings and close buttons.");
        ImGui.PopStyleColor(2);
        ImGui.Dummy(new Vector2(0, 4 * ImGuiHelpers.GlobalScale));
    }

    private void DrawSortPicker()
    {
        ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("Sort by", SortLabels[(int)this.config.Sort]))
        {
            for (var i = 0; i < SortLabels.Length; i++)
            {
                if (ImGui.Selectable(SortLabels[i], i == (int)this.config.Sort))
                {
                    this.config.Sort = (SortBy)i;
                    this.config.Save();
                    this.shownDuplicates = null;
                }
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Name keeps items in place while you tidy up. The other two move an item as soon as you take some out.");
    }

    private void Toggle(string label, bool value, Action<bool> set, string tooltip)
    {
        if (ImGui.Checkbox(label, ref value))
        {
            set(value);
            this.config.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);
    }

    private readonly record struct PillText(string Text, string Hint, Vector4 Color);

    private sealed record Row(uint ItemId, uint Icon, bool Hq, string Name, string Detail, PillText[] Pills);
}