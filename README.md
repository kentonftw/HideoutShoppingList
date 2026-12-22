# Hideout Shopping List (SPT 4.1)

By Kentonftw. Version 1.0.3.

Press **F9** in raid to see what you still need to find for the **next level of each hideout station**, minus what's already in your stash.

```
Hideout shopping list   9 items
1/5  Bolts  FIR
      Workbench 2, Medstation 2
0/2  Corrugated hose  FIR
      Vents 2
...
```

- Red: you have none. Yellow: you have some. Green: you have enough.
- **FIR** means the station needs found-in-raid copies, so only found-in-raid items in your stash count toward it.
- **tool** means the station only needs you to own it. It isn't used up.
- By default it only covers stations you can build now. Turn on **Include locked stations** to also see stations that still need another station, a trader level or a skill. They're marked **(locked)**.

The counts are your stash as it was when the raid started, **plus whatever you're carrying right now**: backpack, rig, pockets and secure container. Picking up a needed item ticks it off straight away.

### Loot marks

- **Containers, bodies, your inventory and stash:** items you still need more of get an orange **H** badge. Hover over the item to see your count and which stations need it. Turn on **Keep badge when you have enough** to also keep a green badge on hideout items you already have enough of. Unsearched items are never marked, so it won't give away what's inside a container, and a non-found-in-raid copy of a FIR-only item isn't marked.
- **On the ground:** look at a loose item that's on the list and a note appears under your crosshair, for example `Hideout: Bolts 6/39 FIR`.

### Keys

- **F9** shows or hides the list.
- **F10** reloads it from the server. Use it out of raid after handing items in at a station.
- **↑ / ↓ (arrow keys)** scroll the list while it's open, so you don't need the inventory open for a cursor. Tap to move one line, or hold to keep scrolling.

It has two parts. A small server mod works out the list from your profile, and a client plugin draws it on screen.

## Build and install

You need the **.NET 10 SDK** (https://dotnet.microsoft.com/download). SPT 4.1's server runs on .NET 10.

From this folder:

```
dotnet build Server -c Release
dotnet build Client -c Release
```

Both projects assume SPT is in `C:\SPT`. If it's somewhere else, add `-p:SPTPath="D:\Path\To\SPT"` to each command.
If the builds succeed, they copy the files into place for you:

- `C:\SPT\SPT_Runtime\user\mods\HideoutShoppingList\HideoutShoppingList.Server.dll`
- `C:\SPT\BepInEx\plugins\HideoutShoppingList\HideoutShoppingList.Client.dll`

Restart the SPT server after installing.

## Settings

Change these with F12 in game, or in `BepInEx\config\com.kentonftw.hideoutshoppinglist.cfg`.

| Setting | Default | |
|---|---|---|
| Toggle key | F9 | Show or hide the list |
| Refresh key | F10 | Reload the list from the server |
| Scroll up key / Scroll down key | ↑ / ↓ | Scroll the open list without a cursor |
| Scroll speed | 12 | Lines per second while a scroll key is held |
| Only in raid | true | Turn off to also use it in the menus (it refreshes each time you open it) |
| View | ByItem | `ByItem` lists each item once with the total missing. `ByStation` groups items by station |
| Hide money | true | Hides roubles, dollars and euros. GP coins still show |
| Hide items you already have | true | |
| Include locked stations | false | Off: only stations you can build now. On: also stations still waiting on another station, trader level or skill (much longer list early on) |
| Show station names | true | Shows which stations need each item, in ByItem view |
| Keep item name colors | true | Keeps the colors and stars other mods add to item names. Turn off for plain names |
| Count carried items | true | In raid, adds what's in your backpack, rig, pockets and secure container to your stash count |
| Mark needed items | true | The **H** badge on needed items in containers, bodies and your inventory |
| Show needed loot you look at | true | The note under your crosshair for needed loose loot |
| Badge color | orange | For items you still need more of |
| Keep badge when you have enough | false | On: the badge stays (green) after you have enough. Off: it disappears |
| Badge color when you have enough | green | |
| Badge corner | BottomLeft | Which corner of the item the badge goes in |
| Badge size | 12 | In pixels |
| X / Y / Width / Max height / Font size / Background opacity | | Position and look |

## Troubleshooting

- **"Couldn't load the list. Is the server mod installed?"** Check that the server console shows the mod loading, then restart the server.
- **"Server error"** Look in `BepInEx\LogOutput.log` for the details and send them over.

## Making a release

```
powershell -ExecutionPolicy Bypass -File .\package.ps1
```

This builds both parts and creates `release\HideoutShoppingList-<version>.zip`. The zip has the same folder layout as an SPT 4.1 install (`BepInEx\...` and `SPT_Runtime\...`), so players can extract it straight into their SPT folder. Upload that zip to the Forge. `FORGE_DESCRIPTION.md` has text you can paste into the mod page.

To release an update, change the version in three places: `Server\Mod.cs` (`Version`), `Client\Plugin.cs` (`PluginVersion`) and `Client\HideoutShoppingList.Client.csproj` (`<Version>`).
