# JunkAway

An all-in-one inventory plugin for Final Fantasy XIV and [Dalamud](https://github.com/goatcorp/Dalamud). It sells junk to vendors, lists valuables on the market board and tells you what has really sold, trades spare gear for company seals, discards trash, and keeps your bags, armoury chest and storage in order, without touching anything you care about.

![Clean up](docs/cleanup.png)

*Pictures show sample data.*

> [!WARNING]
> JunkAway has not been tested in the running game yet. Leave practice mode on until you have seen that it decides the way you want. Then open *Settings*, *Test* and try each action with one cheap item before you let it work through whole bags.

## What it does

**Clean up.** Every item gets a verdict with a reason: vendor, market, discard or keep. You see what a vendor pays and what the market board on your home world would bring after tax. Untick what you want to leave out, then start. Out of the box it only considers gear, vendor treasure, dyes, furnishings, minions and orchestrion rolls. Food, materia, materials and the rest are left alone until you allow them in the settings.

| Action | Where |
| --- | --- |
| Sell to vendor | At any open shop, or through an open retainer inventory |
| List on market | At a summoning bell. Goes through your retainers until their slots are full, or uses the one you have open |
| Update prices | At a summoning bell. Compares what your retainers already have for sale with current listings and adjusts it. Prices that would have to drop by more than half stay as they are |
| Hand in for seals | At the expert delivery list of your Grand Company. Automatic for gear that is worth more in seals than in gil, once you have the rank of Sergeant Second Class |
| Desynthesize | Anywhere. Automatic only for the types of gear you switch on, optionally only while it can still raise your skill. JunkAway remembers what came out, and once it knows enough, it only suggests this when the materials are worth more than vendor or seals |
| Extract materia | Anywhere, for fully spiritbound gear in your bags and armoury chest. The gear stays and may be sold afterwards. Gear you wear or that has materia attached is left out |
| Discard | Anywhere. Automatic only for items nobody buys, and only for the types you switch on |

**Make room.** Say how many bag slots you need, and JunkAway shows the least painful way to get them: combine stacks, stow gear, clean up junk, store duplicates, and only then things you might do without. It also remembers what is in the saddlebag and with the retainers you have opened, and *Fetch junk* brings what you would not keep to your bags.

![Make room](docs/room.png)

The *Armoury chest* view shows how full each section is, what can go, and why the rest stays.

![Armoury chest](docs/armoury.png)

**Market.** The *retainer round* visits each retainer once and does everything on the way: update prices, list new items, sell junk and store duplicates. Switch off what you do not want. The page also shows what is for sale and for how long, what has really been sold, and which listing would better make room for something else.

JunkAway notices sales by comparing the sales list of a retainer with the last time you, or a run, had it open. So the first sales show up on the second look.

![Market](docs/market.png)

**Locks & rules.** Lock items so they always stay with you, or decide once and for all what happens to an item. You can also always keep a certain amount, such as 20 of a potion, and let only the rest go. Locks and rules work from the window and from the right-click menu in your inventory. JunkAway also suggests items that are worth locking. Tick rules to remove several at once, or remove all of them. Either can be undone.

*Group rules* cover many items at once, such as "hand in all green gear up to item level 600" or "lock everything with *map* in its name". The first rule that fits decides, rules for single items come before them, and they never override a protection or give away something valuable.

All characters on the same computer use the same rules. *Export* copies them as text for a friend or as a backup. *Import* reads such a text and shows what is in it before anything changes.

![Locks and rules](docs/rules.png)

![Group rules](docs/groups.png)

**Organize.** Drag groups into the order you want: gear by role or for single jobs, food, medicine, materia, crafting materials, dyes and so on. The preview shows each page before anything moves, with one tab for the bags and one for the armoury chest. It covers the bags and every section of the armoury chest, and it can combine partial stacks and stow loose gear.

*Store duplicates* moves items from your bags onto the stacks you already have in your saddlebag or with your retainers. Open the saddlebag, one retainer's inventory, or a summoning bell to go through all retainers.

![Organize](docs/organize.png)

## What it protects

Always, whatever your rules say:

- equipped gear and everything in a gear set
- locked items, and the amounts you always want to keep
- soul crystals, crystals and currency

Unless you make a rule for the item:

- upgrades for one of your gear sets, gear close to your best item level, and better gear that a job can wear within the next five levels
- the best pieces of jobs without a gear set
- melded, fully spiritbound, glamoured or dyed gear
- minions, rolls and cards you have not learned
- rare items, unique untradable items, armoire items, collectables, and tokens for exchange vendors

**Spare gear** is different. While you level, nearly every drop is better than what some job wears, and keeping it all fills the armoury chest until you cannot change jobs. So below the level cap, only the best piece per job and slot stays, and two rings. The rest may go, and so may anything below level 50 or sold by vendors for gil. This covers crafted gear and what dungeons, quests and your Grand Company hand out, but never relics or job armor. Sales that start by themselves, or for another plugin, leave spare gear alone. You can change this under *Settings*, *Protection*.

**Outgrown gear.** Most gear from dungeons is blue, unique and untradable, so it stays in your armoury chest by default. Switch on *Let go of gear that none of your jobs need any more* under *Settings*, *What to sell* to have it go too. JunkAway then compares every piece in your bags and armoury chest with what each of your jobs has in its gear sets. It only lets go of what is in no gear set and no better for any job that can wear it, now or later. Of blue gear from earlier expansions, only the best piece per job and slot stays. A job without a gear set is compared with what it could borrow from your other gear sets, and keeps whatever beats that. Relics and gear for level 1 always need a rule of their own.

Every item is checked again right before anything happens to it. A listing is only confirmed when the game shows exactly the intended price and quantity, a discard only when the game asks the expected question, and a desynthesis only when the game is about to take apart exactly that piece. Gear is only handed in when every copy you own may go, because the game picks the copy.

**Practice mode** is on after installing. Runs then only show what they would do. Updating prices still opens the retainer windows to compare, but cancels every change. Organizing, storing and fetching work either way.

## Installing

**From the plugin installer:** JunkAway is part of the [Aethervault](https://github.com/Droxous/Aethervault). Open `/xlsettings`, go to *Experimental*, add this custom plugin repository, save, then install JunkAway from `/xlplugins`.

```
https://raw.githubusercontent.com/Droxous/Aethervault/main/repo.json
```

**From a build:**

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download) and start the game once through XIVLauncher.
2. Run `dotnet build -c Release`.
3. In `/xlsettings` under *Experimental*, add the full path of `JunkAway/bin/Release/JunkAway.dll` to the dev plugin locations and save.
4. Enable JunkAway in `/xlplugins` under *Dev Tools*.

Instead of building it yourself, you can download the `JunkAway` artifact from the *Actions* tab, unpack it, and use the path of that `JunkAway.dll`.

New versions publish themselves: raise `Version` in `JunkAway/JunkAway.csproj`, describe the changes at the top of `CHANGELOG.md`, and push to `main`. Once the tests pass, GitHub creates the release, and the Aethervault picks it up within about an hour.

## Commands

| Command | |
| --- | --- |
| `/junkaway` or `/ja` | Open or close the window |
| `/junkaway sell` | Sell to the open vendor |
| `/junkaway list` | List on the market at an open summoning bell |
| `/junkaway reprice` | Update the prices of what your retainers have for sale |
| `/junkaway deliver` | Hand in gear at the open expert delivery list |
| `/junkaway desynth` | Desynthesize gear |
| `/junkaway extract` | Extract materia from fully spiritbound gear |
| `/junkaway round` | Visit all retainers: update prices, list, sell and store |
| `/junkaway fetch` | Bring junk from the open saddlebag or your retainers to your bags |
| `/junkaway store` | Move duplicates to the open saddlebag or your retainers |
| `/junkaway organize` | Organize bags and armoury chest |
| `/junkaway stop` | Stop whatever is running |
| `/junkaway settings` | Open the settings |

Commands that sell, list, hand in or desynthesize ask first, under the same conditions as the buttons. The others start right away.

## Other plugins

Other plugins can have JunkAway sell at a shop that they have opened. It follows your rules, and it only starts while practice mode and *Ask before selling and listing* are off. Tireless uses this when your bags fill up.

| Call | Returns |
| --- | --- |
| `JunkAway.ApiVersion` | `int`, 3 |
| `JunkAway.IsBusy` | `bool`, whether anything is running |
| `JunkAway.Sell` | `(int answer, string message)` |
| `JunkAway.PreviewSale` | `(int answer, int stacks, string message)`: what `JunkAway.Sell` would do if a shop was open, and how many stacks it would sell. Sells nothing. New in version 2 |
| `JunkAway.KeepItems` | `bool`. Takes the item ids (`uint[]`) that the plugin still needs, and keeps them for the next 10 minutes or until the next call. A rule of yours for such an item still wins. New in version 3 |
| `JunkAway.GetStatus` | `(int state, int done, int skipped, int total, string message)` of the last sale that a plugin asked for |
| `JunkAway.Stop` | `bool`. Only stops a sale that a plugin asked for |

- Answers: 0 started, 1 nothing to sell, 2 busy, 3 not ready yet, 4 no shop is open or not possible now, 5 needs you.
- States: 0 none yet, 1 running, 3 done, 4 failed, 5 stopped.

## Good to know

- Square Enix does not allow third-party tools. Like every Dalamud plugin, you use this at your own risk.
- JunkAway pauses AutoRetainer while it works with retainers. Do not let other plugins operate retainers or vendors at the same time.
- Prices come from [Universalis](https://universalis.app), which relies on players uploading them. Only item numbers and your home world are sent. Before confirming a price, JunkAway looks at the current listings in the game.
- What your retainers have for sale, what was sold and what came out of desynthesis is only saved on your computer.
- Reports from the *Test* page contain item names and open windows, but no names of characters or retainers.
- Organizing changes the order in which the game displays items, so it can be undone. Combining stacks, stowing gear, storing duplicates and fetching junk really move items and cannot.
- A game patch can break the plugin until it is updated.

## Code

`JunkAway.Core` holds all decisions (protection, prices, order, storage) and does not depend on the game, which is what `JunkAway.Core.Tests` covers. `JunkAway` contains the user interface and everything that talks to the game.

The logo uses icons from [Font Awesome](https://fontawesome.com) (CC BY 4.0).
