## Hideout Shopping List

Never forget what you're looting for. Press **F9** in raid to see every item you still need for the **next level of each hideout station**, minus what you already have.

### Features

- **Shopping list overlay**: one line per item with how many you have and need, which stations want it, and a **FIR** tag when it has to be found in raid. Counts are colored red (none yet), yellow (some) and green (enough).
- **Scroll without a cursor**: use the **↑ / ↓** arrow keys to scroll the list in raid, no need to open your inventory. Tap for one line or hold to keep scrolling.
- **Counts as you loot**: adds what's in your backpack, rig, pockets and secure container to your stash count, so items tick off as you pick them up.
- **Loot badges**: needed items in containers, bodies, your inventory and stash get a small **H** badge, attached to the item icon like a checkmark, so it scrolls smoothly with your inventory. Hover over the item for your count and which stations need it. Unsearched items are never marked, so it won't spoil what's inside a container.
- **Optional "have enough" badges**: turn this on to keep a green badge on hideout items you already have enough of, so you don't sell or drop them by mistake.
- **Ground loot hints**: look at a loose item on the list and a note appears under your crosshair.
- **Smart filtering**: only shows stations you can build right now by default (turn on locked stations to plan ahead). Found-in-raid requirements only count found-in-raid items. Money is hidden.
- **Works with item-color mods**: keeps the colors and stars other mods add to item names.
- **F10** reloads the list, for example after handing items in at a station.

Everything can be configured in the **F12** menu: keys, scroll speed, list or by-station view, filters, position, size, badge color, badge size and badge corner.

### Installation

Extract the zip into your SPT folder (the one with `EscapeFromTarkov.exe`). You should end up with:

- `BepInEx\plugins\HideoutShoppingList\HideoutShoppingList.Client.dll`
- `SPT_Runtime\user\mods\HideoutShoppingList\HideoutShoppingList.Server.dll`

The mod has a client part and a server part, and you need both. Restart the SPT server after installing.

### Notes

- The list is your stash as it was when the raid started, plus what you're currently carrying.
- Compatible with every SPT 4.1.x version (4.1.0 and newer).
