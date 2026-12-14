# Dupe Finder

[![GitHub Downloads (all assets, all releases)](https://img.shields.io/github/downloads/Valiice/DupeFinder/total?style=flat-square&color=blue)](https://github.com/Valiice/DupeFinder/releases)
[![GitHub Release](https://img.shields.io/github/v/release/Valiice/DupeFinder?include_prereleases&style=flat-square&color=green)](https://github.com/Valiice/DupeFinder/releases/latest)
[![GitHub License](https://img.shields.io/github/license/Valiice/DupeFinder?style=flat-square&color=orange)](LICENSE.md)
[![GitHub Issues](https://img.shields.io/github/issues/Valiice/DupeFinder?style=flat-square)](https://github.com/Valiice/DupeFinder/issues)
[![Download Latest Zip](https://img.shields.io/badge/Download-Latest%20Zip-blue?style=flat-square)](https://github.com/Valiice/DupeFinder/releases/latest/download/DupeFinder.zip)
[![Discord](https://img.shields.io/badge/Discord-Join-5865F2?style=flat-square&logo=discord&logoColor=white)](https://discord.gg/ukdpD58a7H)

Find items split across your retainers and inventory.

The same item ends up as half a stack on one retainer, a few more on another and the rest in your saddlebag, and each of those takes a slot. The game only tells you when you hover the item. Dupe Finder lists every item that could fit in fewer slots, shows where each stack is, and tells you how many slots merging them would free.

## Installation

1. Add my custom plugin repository: [https://raw.githubusercontent.com/Valiice/DalamudPluginRepo/master/repo.json](https://github.com/Valiice/DalamudPluginRepo)
2. Search for **Dupe Finder** in the Plugin Installer.
3. Install and Enable.

Not on the official repo. Alternatively, build with `dotnet build DupeFinder/DupeFinder.csproj -c Release` and load `DupeFinder/bin/Release/DupeFinder` as a dev plugin.

## Usage

1. Open each retainer once at a summoning bell, and open your chocobo saddlebag once. The game only sends their contents while they are open, so Dupe Finder remembers them from then on.
2. Type `/dupes`.
3. Each item in the list shows its total, how many slots merging would free, and a coloured label per place with the amount there. Hover a label to see how many slots it uses in that place.
4. Move the stacks together. The list updates while you do it.

The row of labels under the header is the legend. Hover one to see how many duplicate items involve that place. The header shows the total number of slots you can free.

## What counts as a duplicate

An item is listed when its stacks would fit in fewer slots if they were merged.

- Two full stacks of the same item are not listed, because merging frees nothing.
- High quality and normal quality are different items and are never listed together.
- Gear and other items that do not stack are never listed.
- Split stacks inside one place count too, for example two half stacks on the same retainer.

## Settings

The cog in the header opens the settings.

| Setting | Default | Does |
|---------|---------|------|
| Count my inventory | On | Includes the stacks you are carrying. |
| Count my saddlebag | On | Includes the stacks in your chocobo saddlebag. |
| Sort by | Name | Name keeps items in place while you tidy up. Slots freed and Total amount move an item as soon as you take some out. |
| Debug trace | Off | Writes what is read and what counts as a duplicate to `trace.log` in the plugin's config folder, for troubleshooting. |

## What is read, and when

- Retainers are read while you are using a summoning bell.
- The saddlebag is read while its window is open.
- Your inventory is read while the Dupe Finder window is open.

With all three closed the plugin does nothing. What it has read is kept per character in the plugin's config folder, so the list is there right after a restart.

## Limitations

- A retainer you have never opened since installing is not counted. The window names the retainers it has not read yet.
- Crystals, the armoury chest and items listed on the market board are not counted.
- A retainer you no longer have stays in the remembered data until you delete that character's file in the plugin's config folder.
- The plugin reads inventories straight from the game's memory, so a game patch can break it until the plugin is updated.

## Help and support

Questions, bug reports and ideas are welcome on Discord: [join Vali's Plugins](https://discord.gg/ukdpD58a7H).

The plugin is free and stays free. If you want to say thanks, you can [buy me a coffee on Ko-fi](https://ko-fi.com/valiice). A donation is only a thank-you and buys nothing extra.

## License & Copyright

Copyright © 2026 Valiice

Dupe Finder is licensed under the GNU Affero General Public License v3.0; see [LICENSE](LICENSE.md) for details. You are free to use, modify, and redistribute the source code, provided derivative works keep the same license, credit this project with a link back to [https://github.com/Valiice/DupeFinder](https://github.com/Valiice/DupeFinder), and retain this copyright notice.
