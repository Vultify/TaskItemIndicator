# Task Item Indicator

> **In development - not released.**

Live Tarkov got a thing in 1.0.5.0 where a small segmented ring shows up in the middle of your screen when you're near a task item you still need, and the part of the ring facing the item lights up. SPT's client is older than that patch so it never shows up. This puts it back.

[YOUR WORDS HERE? - a line about why you wanted it, e.g. hunting a flash drive across half of Woods]

## What it actually does

Get within range of a task item you still need and a faint ring fades in at the centre of your screen. The arcs facing the item light up brighter, so an item behind you lights the bottom of the ring and you know to turn around. Walk toward it while looking at it and the whole ring goes bright as you arrive.

It only fires on **task items** - the ones that go in your task items tab. A quest that wants three Salewas won't light up every Salewa on the map.

Turn away while you're standing near it and the direction comes straight back, because that's exactly when you still need it.

## Where the ring came from

Nothing here is ripped. Live is IL2CPP with encrypted metadata, so its code can't be read, and its art wasn't needed anyway - the ring is generated procedurally at startup from measurements taken off BSG's own reveal footage:

- four arcs, roughly 70 degrees each, centred on the diagonals
- gaps of about 20 degrees on the cardinals, which is why "behind you" lights two arcs rather than one
- outer radius 7px, inner 4px at 720p, scaled to your screen height
- each arc brightest in its middle, tapering to about 72% at the ends

Three frames across two different scenes agreed on all of it to within a few percent.

The client does carry a dormant version of this UI - `UIPointer` has a `SenseSprite` next to the usual hand and prohibited cursors, and `ActionPanel.ShowPointer` fades it in. It's a dead end: the sprite was never authored into this client build so it draws nothing, and `ShowPointer` takes a bool, so it could never have carried a direction anyway.

Which task items count is the game's own test, lifted from `GameWorld.ManageQuestLoot` - started quests, unfinished `FindItem` conditions, re-checked every couple of seconds so a quest you finish mid raid stops pinging.

## Settings

F12 in game. Everything takes effect immediately, no restart.

**Detection**

| Setting | Default | What it does |
|---|---|---|
| Trigger Distance | 10 m | how close before the ring starts fading in |
| Scan Interval | 0.25 s | how often it looks for items. direction still updates every frame |

**Appearance**

| Setting | Default | What it does |
|---|---|---|
| Ring Scale | 1.0 | size multiplier. 1.0 matches live, which is small |
| Max Opacity | 0.85 | opacity of a fully lit arc |
| Unlit Level | 0.08 | how visible an arc facing away stays. drop toward 0 if direction is hard to read |
| Direction Sharpness | 1.5 | how tightly light concentrates on the facing arc. 1.0 is live's plain cosine |
| Converge Distance | 2 m | how close before the whole ring goes bright. needs you facing it too |
| Fade In Fraction | 0.35 | how far into the trigger radius before full opacity |
| Fade Speed | 8 | how quickly arcs brighten and dim |

Trigger and converge distances are measured from your eyes, not your feet, so an item on a shelf and one on the floor read the same.

Defaults are a starting point off BSG's footage, not gospel. [YOUR WORDS HERE? - update once you've played with it]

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
