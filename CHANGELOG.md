# Changelog

## 1.6.0

- New: Items that a quest in your journal asks for are kept, such as gear for a class quest. A rule of your own for that item still wins.
- Changed: Gear near the level of your jobs is also kept when you have no gear set at all yet.
- Changed: What a gatherer or crafter wears no longer counts as gear for your fighting jobs, and the other way round. That matters for accessories that fit everyone.
- Changed: A better answer for Tireless: only items whose price matters have to wait for prices, so a sale can start sooner.
- Changed: When Tireless Shopper opens a shop to buy something, JunkAway does not start to sell in between.
- Fix: With only one ring in a gear set, a second ring was not recognized as an upgrade.

Not tested in the game yet.

## 1.5.0

- New: Other plugins, such as Tireless, can ask whether there is anything to sell before they walk to a shop.
- Changed: Gear for a job that you have not made a gear set for yet is kept, if it is no more than ten levels below that job.
- Changed: Adjusting prices is quicker. JunkAway no longer opens the price window for items whose price it would not change anyway.
- Fix: When prices could not be loaded, Tireless was told that there is nothing to sell. Now it hears that prices are missing.
- Fix: A sale for Tireless no longer waits for the prices of items that are not in your bags.

Not tested in the game yet.

## 1.4.0

- New: Sell gear that none of your jobs need any more, also from the armoury chest and also when it is blue or unique. It must be in no gear set and no better than what your jobs have. Off at first, switch it on under Settings, What to sell.
- Changed: When the game does not react to extracting materia, JunkAway tries again through the menu of the item.
- Changed: If you have not learned to extract materia yet, JunkAway says so and tells you which quest you need.
- Changed: When extracting materia fails, JunkAway shows what the game said about it.

Not tested in the game yet.

## 1.3.0

- New: Other plugins, such as Tireless, can have JunkAway sell at an open shop and see how it went. That only works while practice mode and "Ask before selling and listing" are off.
- Fix: A sale that Tireless asked for right after logging in did nothing, because the prices were still loading.

Not tested in the game yet.

## 1.2.1

- Fix: Item levels in group rules, amounts to always keep and minimum prices ignored what you typed.
- Fix: Fetching junk missed items whose prices were not loaded yet, such as everything in a retainer you had not opened before.
- Fix: Organizing after a run replaced the test report with one about organizing.
- Fix: Make room counted slots on pages that you told JunkAway to leave alone.
- Fix: Make room no longer fills the armoury chest with gear that is about to be sold.
- Fix: Listings of a retainer you just left can no longer be mistaken for sales of the next one.
- Fix: Dismissed retainers no longer count toward free market slots and swap suggestions.
- Fix: The round command waits until prices are loaded.

## 1.2.0

- New: Try every action with one cheap item, under Settings, Test. If it fails, copy a report for the developer.
- New: Group rules, such as "hand in all green gear up to item level 600" or "lock everything with map in its name".
- New: Retainer round. One button at the summoning bell updates prices, lists new items, sells junk and stores duplicates.
- New: Market page with what is for sale, for how long, and what has really been sold.
- New: When all market slots are taken, JunkAway suggests which listing to swap for something better.
- New: Make room. Say how many bag slots you need and see the easiest way to get them.
- New: Find junk in your saddlebag and with your retainers, and fetch it with one click.
- New: Extract materia from fully spiritbound gear, so that the gear can be sold afterwards.
- New: Better gear that a job can wear within the next five levels stays with you.
- Changed: Desynthesis learns from your own results and is only suggested when the materials are worth it.
- Changed: The history shows what the market really brought instead of what was listed.

## 1.1.2

- Fix: One fake cheap listing could make a valuable item look like vendor junk. Such items now stay with you.
- Fix: "Always list" rules no longer follow a fake cheap listing down to almost nothing.
- Fix: The sell, list, deliver and desynth commands ask first, just like the buttons do.
- Fix: Commands work with your current items, even if the window has not been open.
- Fix: Unticked items stay unticked when organizing moves them.
- Fix: Runs tell you at the end when market slots ran out or prices were fine already.
- Fix: Practice runs no longer push real sales out of the history.
- Fix: Long messages, and buttons above windows at the top of the screen, are no longer cut off.

## 1.1.1

- New: Tick several rules and remove them together, or remove all of them at once. Undo brings them back.
- New: The armoury chest has its own tab on the Organize page, with a button for every section.
- Changed: Buttons that cannot run yet say what is missing, such as "Open a vendor first".
- Fix: The Organize page could mix up bags and armoury chest while the game was sorting.

## 1.1.0

- First release.
