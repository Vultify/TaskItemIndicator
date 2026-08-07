# Task Item Indicator

> **In development - not released.**

Live Tarkov got a thing in 1.0.5.0 where a small marker fades in on your screen when you walk near a task item you still need. SPT's client is older than that patch so it never shows up. This puts it back.

[YOUR WORDS HERE? - a line about why you wanted it, e.g. hunting a flash drive across half of Woods]

## What it actually does

Walk within range of a task item you still need and a faint ring fades in at the centre of your screen. Get closer and it goes solid. Look right at the item and it turns into the normal TAKE / READ prompt with the item name, same as always.

It only fires on **task items** - the ones that go in your task items tab. A quest that wants three Salewas won't light up every Salewa on the map.

No arrow, no direction, no wallhack. It tells you you're close, not where to look. That's what live does and this matches it.

## The trick

Nothing here is hand-drawn. The client already ships the entire visual: `EFT.UI.UIPointer` carries a third sprite (`SenseSprite`) next to the usual hand and prohibited cursors, and `ActionPanel.ShowPointer(bool)` swaps to it and fades the alpha in `Update()`. BSG built the UI and shipped it, nothing just ever calls it.

So this mod is basically one line of logic - work out whether a task item you need is nearby, and tell the panel. The sprite, the fade, the centring and the hand-off to the real interaction prompt are all the game's own code, which is why it looks exactly like live rather than approximately like it.

Which task items count is the game's own test too, lifted from `GameWorld.ManageQuestLoot` - started quests, unfinished `FindItem` conditions, re-checked every couple of seconds so a quest you finish mid raid stops pinging.

## Settings

F12 in game.

| Setting | Default | What it does |
|---|---|---|
| Enable Mod | on | master toggle |
| Trigger Distance | 10 m | how close before the ring starts fading in |
| Scan Interval | 0.25 s | how often it checks. lower reacts sooner, costs more |

Trigger distance is a guess off BSG's own reveal clip, not a measured value - the ring shows up roughly three or four seconds of walking before the pickup. [YOUR WORDS HERE? - update once you've played with it]

## Structure

```
TaskItemIndicator/
  TaskItemIndicator/
    TaskItemIndicator.cs        plugin, all of it
    TaskItemIndicator.csproj
```

Client-only BepInEx plugin, no server side. Built for SPT 4.1.2.

## Install

Drop the `TaskItemIndicator` folder into `BepInEx/plugins/`.
