# Yggdrasil

![Yggdrasil](https://raw.githubusercontent.com/lailoken/Yggdrasil/main/banner.png)

A Valheim mod that turns the world tree in the sky into a real tree. Yggdrasil has hung over every Valheim world since day one, out of reach. With this mod it is solid: you can land on it, climb it, build on it and explore it, from its roots on the first shore to the tips of its highest branches.

## Official downloads

Yggdrasil is published only by **lailoken**:

- **Hexium:** team `lailoken`, [valheim.hexium.gg/mods/lailoken/Yggdrasil](https://valheim.hexium.gg/mods/lailoken/Yggdrasil)

## Features

- **A solid world tree:** The whole tree has collision. Walk along its branches, slide down its steeper slopes, and build on it like on any ground.
- **Within reach:** The tree is moved west until its trunk just touches the first land, so it stands on a real shore. Two great roots run from the trunk down into the land on either side, so you can walk up onto it without flying.
- **Living branches:** The thin tips and flat leaf cards of the original model are replaced up close by giant living shoots, grown to fit the tree's own shape. The tops of the branches are overgrown with trees.
- **Above the clouds:** Higher than the clouds, the weather is always clear and the haze is gone. There are no forest or swamp sounds up there, only the wind, and some days are calm. It gets cold above the clouds and freezing higher up, so dress for it.
- **No accidental mapping:** High on the tree the map doesn't reveal the land far below you, and traders and other marked places down there stay off the map until you pass them on the ground. Walking past them on the ground works as always.
- **A place of its own:** The first time you set foot on the tree above the clouds, you discover it like a new biome.
- **A reason to climb:** The tree isn't only scenery. There is a reason to make the long climb to its far western end, and to be ready for the journey. We won't spoil it.
- **Respects your settings:** The full detail only shows close to the tree and within your game's draw distance. From farther away, and from the ground well away from the tree, you see the familiar tree in the sky.
- **Config sync:** All settings are synced server → clients via Jötunn (admin-only config); the server is master.
- **Version enforcement:** Uses [Jötunn](https://valheim.hexium.gg/mods/ValheimModding/Jotunn) for mod compatibility. Every player needs the mod, and servers kick clients without it or with an incompatible version (major.minor must match).

## Installation

Install with a mod manager that supports Hexium, such as [Gale](https://github.com/Kesomannen/gale), or manually:

1. Install [BepInExPack Valheim](https://valheim.hexium.gg/mods/denikson/BepInExPack_Valheim) and [Jötunn](https://valheim.hexium.gg/mods/ValheimModding/Jotunn).
2. Put `Yggdrasil.dll` in `BepInEx/plugins`.

Every player in a game needs the mod.

### New or existing worlds

The tree works in any world. The things that grow and live on the tree are placed when an area of the world is first generated, so a **new world** gives the full experience. In an existing world, areas you have already visited under the tree keep what they had.

## Compatibility

- Tested on Valheim 1.0 in single player and in games hosted from the game itself. Dedicated servers have not been tested yet.
- Mods that also change the world tree's model, position or the weather high up may conflict.

## Configuration

Settings live in `BepInEx/config/com.lailoken.yggdrasil.cfg`. The defaults are meant to be left alone; most players won't need to change anything.

- **Server is master:** All settings are admin-only and synced from the server to every client via Jötunn, on connect and whenever an admin changes them in game (for example with Configuration Manager). If the synced settings change the tree's shape, each client rebuilds its tree, so everyone climbs the same tree.

| Section | Setting | Default | What it does |
|---|---|---|---|
| General | SolidTree | true | Gives the tree collision. |
| General | NoMapExploreAbove | 2000 | Above this height (meters) the map isn't revealed below you, and marked places first seen from up there stay hidden until you pass them on the ground. 0 turns it off. |
| General | ThinShootThickness | 0 | Advanced: hides parts of the original model thinner than this (meters). |
| Shoots | Enabled | true | Grows the living shoots on the branches. |
| Shoots | MaxShoots | 3000 | Upper limit on the number of shoots. |
| Shoots | MinShootScale | 2 | Smallest shoot size (times the normal Mistlands shoot). |
| Shoots | TipThickness | 30 | Where shoots take over from the original branch tips (meters). |
| Shoots | GroundClearance | 300 | Keeps shoots at least this far above the ground (meters). |
| Shoots | WorldTreeBark | true | Gives the shoots the world tree's own bark. |
| Sound | WindyDayChance | 0.6 | Chance that a day high on the tree is windy rather than calm. |

## Console commands

With `devcommands` on, `ygg_info` prints where you are and how the tree was placed, and `ygg_tp base` takes you to the foot of the trunk.

## Changelog

### 1.1.0

- Traders and other marked places first seen from high on the tree no longer appear on the map until you pass them on the ground (part of the existing NoMapExploreAbove setting).
- A discovery message the first time you set foot on the tree above the clouds.
- Both roots now reach land, and their bark flows upward.
- Monsters can now hit players floating above them (with a feather cape, for example) instead of swinging underneath.
- Balance changes and fixes.

### 1.0.1

- README: banner image.

### 1.0.0

- First release.

## License

MIT. See [LICENSE](LICENSE).
