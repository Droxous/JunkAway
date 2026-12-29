# JunkAway

An all-in-one inventory plugin for Final Fantasy XIV and [Dalamud](https://github.com/goatcorp/Dalamud). It sells junk to vendors, lists valuables on the market board, discards trash, and keeps your bags and armoury chest organized, without touching anything you care about.

![Clean up](docs/cleanup.png)

*Pictures show sample data.*

> [!WARNING]
> Version 1.0 has not been tested in the running game yet. Leave practice mode on until you have seen that it decides the way you want, then start with something cheap.

## What it does

**Clean up.** Every item gets a verdict with a reason: vendor, market, discard or keep. You see what a vendor pays and what the market board on your home world would bring after tax. Untick what you want to leave out, then start. Out of the box it only considers gear, vendor treasure, dyes, furnishings, minions and orchestrion rolls. Food, materia, materials and the rest are left alone until you allow them in the settings.

| Action | Where |
| --- | --- |
| Sell to vendor | At any open shop, or through an open retainer inventory |
| List on market | At a summoning bell. Goes through your retainers until their slots are full, or uses the one you have open |
| Update prices | At a summoning bell. Compares what your retainers already have for sale with current listings and adjusts it. Prices that would have to drop by more than half stay as they are |
| Discard | Anywhere. Automatic only for items nobody buys, and only for the types you switch on |

**Locks & rules.** Lock items so they are never sold, listed or discarded, or always send an item to the vendor, the market or the trash. Works from the window and from the right-click menu in your inventory. JunkAway also suggests items that are worth locking.

![Locks and rules](docs/rules.png)

**Organize.** Drag groups into the order you want: gear by role or for single jobs, food, medicine, materia, crafting materials, dyes and so on. The preview shows each page before anything moves. It covers the bags and every section of the armoury chest, and it can combine partial stacks and stow loose gear.

![Organize](docs/organize.png)

## What it protects

Always, whatever your rules say:

- equipped gear and everything in a gear set
- locked items
- soul crystals, crystals and currency

Unless you make a rule for the item:

- upgrades for one of your gear sets, and gear close to your best item level
- melded, fully spiritbound, glamoured or dyed gear
- minions, rolls and cards you have not learned
- rare items, unique untradable items, armoire items, collectables, and tokens for exchange vendors

Every item is checked again right before anything happens to it. A listing is only confirmed when the game shows exactly the intended price and quantity, and a discard only when the game asks the expected question.

**Practice mode** is on after installing. Runs then only show what they would do. Updating prices still opens the retainer windows to compare, but cancels every change. Organizing works either way.

## Installing

**From a release** (once one has been published): open `/xlsettings`, go to *Experimental*, add this custom plugin repository, save, then install JunkAway from `/xlplugins`.

```
https://github.com/Droxous/JunkAway/releases/latest/download/repo.json
```

**From a build:**

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download) and start the game once through XIVLauncher.
2. Run `dotnet build -c Release`.
3. In `/xlsettings` under *Experimental*, add the full path of `JunkAway/bin/Release/JunkAway.dll` to the dev plugin locations and save.
4. Enable JunkAway in `/xlplugins` under *Dev Tools*.

Instead of building it yourself, you can download the `JunkAway` artifact from the *Actions* tab, unpack it, and use the path of that `JunkAway.dll`.

To publish a release, push a tag such as `v1.0.0`. Raise `Version` in `JunkAway/JunkAway.csproj` first, or Dalamud will not see an update.

## Commands

| Command | |
| --- | --- |
| `/junkaway` or `/ja` | Open or close the window |
| `/junkaway sell` | Sell to the open vendor |
| `/junkaway list` | List on the market at an open summoning bell |
| `/junkaway reprice` | Update the prices of what your retainers have for sale |
| `/junkaway organize` | Organize bags and armoury chest |
| `/junkaway stop` | Stop whatever is running |
| `/junkaway settings` | Open the settings |

`sell`, `list` and `reprice` start right away, without asking first.

## Good to know

- Square Enix does not allow third-party tools. Like every Dalamud plugin, you use this at your own risk.
- JunkAway pauses AutoRetainer while it works with retainers. Do not let other plugins operate retainers or vendors at the same time.
- Prices come from [Universalis](https://universalis.app), which relies on players uploading them. Only item numbers and your home world are sent. Before confirming a price, JunkAway looks at the current listings in the game.
- Organizing changes the order in which the game displays items, so it can be undone. Combining stacks and stowing gear really move items and cannot.
- A game patch can break the plugin until it is updated.

## Code

`JunkAway.Core` holds all decisions (protection, prices, order) and does not depend on the game, which is what `JunkAway.Core.Tests` covers. `JunkAway` contains the user interface and everything that talks to the game.

The logo uses icons from [Font Awesome](https://fontawesome.com) (CC BY 4.0).
