## Hideout Shopping List

Never forget what you're looting for. Press **F9** in raid to see every item you still need for the **next level of each hideout station**, minus what you already have.

### Features

- **Shopping list overlay**: one line per item with how many you have and need, which stations want it, and a **FIR** tag when it has to be found in raid.
- **Counts as you loot**: adds what's in your backpack, rig, pockets and secure container to your stash count, so items tick off as you pick them up.
- **Loot badges**: needed items in containers, bodies and your inventory get a small **H** badge. Hover over it for details. Unsearched items are never marked.
- **Ground loot hints**: look at a loose item on the list and a note appears under your crosshair.
- **Smart filtering**: only shows stations you can build right now by default. Found-in-raid requirements only count found-in-raid items. Money is hidden.
- **Works with item-color mods**: keeps the colors and stars other mods add to item names.
- **F10** reloads the list, for example after handing items in.

Everything can be configured in the **F12** menu: keys, list or by-station view, filters, position, size, badge color and badge corner.

### Installation

Extract the zip into your SPT folder (the one with `EscapeFromTarkov.exe`). You should end up with:

- `BepInEx\plugins\HideoutShoppingList\HideoutShoppingList.Client.dll`
- `SPT_Runtime\user\mods\HideoutShoppingList\HideoutShoppingList.Server.dll`

The mod has a client part and a server part, and you need both.

### Notes

- The list is your stash as it was when the raid started, plus what you're currently carrying.
- Compatible with SPT 4.1.x.
