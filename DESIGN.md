# Yggdrasil: a climbable world tree for Valheim

Status: design draft, 2026-12-19. Nothing built yet.

## Goal

Turn the world tree in the sky into a real, solid tree: you can walk on it, climb it and build on it. It should keep the vanilla tree's shape and silhouette, so it still reads as "the" world tree from anywhere on the map. A root reaches down from the trunk near the east edge, so you can get onto it from the ground or by boat.

## What the game does today (researched, game build 2026-12)

Facts from the game files:

- **The tree has no code.** It is one scene object, `_Environment/YggdrasilBranch/branch`, in the main scene. Nothing in `assembly_valheim.dll` refers to it, so adding to it or changing it doesn't fight any game logic.
- **It's a single mesh scaled 280×.** About 10k vertices in two submeshes: bark (15,288 triangles) and leaves (870 triangles). Materials `yggdrasil_branch` and `yggdrasil_branch_leafs`, shader `Custom/Yggdrasil`.
- **The mesh is CPU-readable** (`isReadable = true`), so a mod can build a collider from it at runtime. We never ship the game's mesh; we read it from the running game.
- **It's on layer 19 `skybox`.** It is drawn by the separate sky camera (`GameCamera.m_skyCamera`), behind everything else and without depth against the world. That's why it is visible at any distance (your point 2). It also has no collider and can't hide anything in front of it.
- **Where it is, in world metres** (centre of map 0,0; +x east, +z north):

  | x range | lowest point | highest point | notes |
  |---|---|---|---|
  | −5000 to −3000 | 453 m | 3674 m | west tips droop lowest |
  | −1000 to 0 | 582 m | 2969 m | |
  | 1000 to 4000 | 2133 m | 4645 m | the crown above the centre |
  | 5000 to 8000 | 546 m | 3831 m | the trunk; one hanging part reaches 546 m at x≈8670, z≈780 |
  | 9000 to 10500 | 850 m | 2305 m | the trunk at the world edge (z ≈ 0 to 1450) |

  The trunk only reaches the ground (y < 0) far outside the world, at x ≈ 15.7 to 19.9 km. Inside the playable world the whole tree is in the air, between **450 m and 4.6 km** up.
- **Building on it works without help.** `WearNTear` gives full support to any solid collider that isn't a build piece (layers `Default` / `static_solid`), just like rock. Pieces placed on the tree are normal networked pieces, saved and synced by their x/z zone as usual.
- **World edge.** The player starts taking edge damage at radius 10420 m. Everything we build must stay inside that.
- **Mistlands parts we can reuse:** `YggdrasilRoot` (material `yggdrasil_root`, with bark, normal and emissive textures and a low-poly mesh), `YggaShoot1–3` (shoot trees with crowns) and the `ygg_leaf`, `yggbark` and `ygg_moss` textures.

## Design

The approach is to keep the vanilla tree as the distant view and add a solid, detailed tree around it near the player.

### Layer 1: distant view, vanilla (no change)

Leave `YggdrasilBranch` alone. It keeps drawing the whole tree at any distance through the sky camera. Because it is always drawn *behind* world geometry, any of our geometry that covers it simply hides it. Nothing has to switch between the two.

### Layer 2: the solid tree ("shell")

At load, the mod reads the vanilla mesh, the same on every client and on the server, and builds:

1. **Collider:** a `MeshCollider` on layer `static_solid` from the bark submesh, with the same transform. Leaves get no collider. This alone makes the tree walkable and buildable, and only needs about 15k triangles of static collision.
2. **Near shell renderer:** a main-camera copy of the bark mesh, drawn with a close-up bark material. That's either the Mistlands `yggdrasil_root` material with tiled UVs, or our own material using `yggbark_d/n`. This gives the tree depth, so it hides what's behind it, it can be hidden behind things, and it has proper texture detail near you.
   - Optionally scale the shell up slightly (about +1–2 %) so it fully *encloses* the vanilla mesh, as you suggested.
   - We draw the shell only up to the main camera's far distance. Past that, the vanilla tree takes over, and they look identical.

### Layer 3: detail decoration (your roots-and-shoots idea)

The vanilla mesh has triangles around 100 m across, which looks flat up close. Near the player, scatter real Mistlands parts on the shell:

- **`ygga_root` meshes** laid along the bark, scaled and rotated, to form ridges, ledges and natural paths. They also add walkable steps on steep parts.
- **`YggaShoot` crowns** (scaled, like MightyOaks does) on branch tops and tips, as foliage, plus big leaf clusters at the branch ends to match the vanilla leaves.
- Placement is **deterministic**: a fixed seed plus position, the same hash idea as MightyOaks. Every client sees the same decoration in the same places, so builds line up for everyone. Nothing is networked or saved, and the decoration is created and removed per area as you move, like terrain detail.
- The decoration only carries colliders where it's meant to be walked on (root ridges and steps). Foliage gets none.

### Layer 4: the way up (access roots)

A **descending root** from the trunk down to the ground. It's a generated tube (a spline with bark material and a collider), dressed with `ygga_root` pieces. Two candidates:

- **East root (main):** from the trunk's low hanging part near x≈8670, y≈550, z≈780, down to just below sea level around x≈9000 to 9500 (inside the 10420 m edge). Where the seed puts land, the root runs into the terrain. Where it's ocean, you reach it by boat. Either way it works on every world seed. It drops about 550 m, so at a walkable 25–30° the root is about 1–1.2 km long.
- **West root (optional, later):** the west tips hang down to about 450 m near x≈−3200, z≈900. A second root there would put an entrance near the middle-west of the map.

Within the tree, the trunk and the big branches are mostly gentle enough to walk. Steep sections get root steps (layer 3), and players can always build stairs.

### Multiplayer and server

- Everything above is created locally on each machine from the same input (the vanilla mesh plus a fixed seed), so nothing needs syncing. The dedicated server builds the colliders too, so pieces placed on the tree keep their support there.
- Like MightyOaks: Jotunn `NetworkCompatibility(EveryoneMustHaveMod, Minor)`, admin-only synced settings, and no save-game data of its own. Removing the mod leaves pieces built on the tree floating with no support, so they collapse. That needs a clear warning in the README.

### Settings (first version)

- `Enabled` (synced): solid tree on or off.
- `ShellDetail`: Low / Medium / High, controlling decoration density and range (local, client only).
- `EastRoot`, `WestRoot` (synced): access roots on or off.
- `DecorationRange` (local): how far from the player detail is spawned.

## Plan, in phases

Each phase ends with something to try in game.

0. **Spike (1 to 2 sessions):** a new BepInEx/Jotunn project. At load, find `branch`, add a `static_solid` MeshCollider and log its bounds. Test with dev commands (`fly`/`god` or teleport to a known point on the trunk): can you stand on it, walk it and place a workbench and floor? Also check what the main camera's far plane is, and how fog, clouds and lighting look 2–4 km up. **This phase decides whether the rest is viable**, so it's kept small.
1. **Shell renderer:** the near copy with close-up bark, the main/sky handover, and the slight enclose scale.
2. **East access root:** a spline tube with collider and bark, plus a test-run from the ground or a boat to the trunk.
3. **Decoration:** deterministic root ridges and steps, and shoot crowns and leaf clusters, streamed by area with a performance budget.
4. **Polish:** west root, ambient sound (`BranchTension` one-shots exist in the game), leaf movement, the map (the minimap already shows the tree's shadow), README, release.

## Risks and unknowns

- **Life at 1–4 km up.** Fog, clouds, wind, shadows and lighting were never tuned for players up there. It may look odd (for example white fog) and might need small EnvMan tweaks near the tree. Phase 0 checks this.
- **Main camera far plane.** If it's short, the shell gets cut off visibly at that distance (the vanilla tree behind it hides most of that). It may need raising slightly while on the tree.
- **Collider fidelity.** The vanilla mesh is coarse and might have holes or overhangs that are unwalkable. Layer 3 steps and building cover this.
- **Falling.** A 2 km fall kills. That's fine and on-theme, but worth a feather-cape hint in the README.
- **Monsters.** Spawns happen on terrain, not on the tree. Fliers (Drakes, Deathsquitos, Fallen Valkyries) can still reach you. This is probably a feature.
- **Performance.** One 15k-triangle collider is trivial. The cost is the decoration, which gets a budget and a quality setting.
- **Other mods** that remove or replace the sky tree (some "no Yggdrasil" mods) would break this. We detect that and log a clear message.
- **Game updates** could rename or move the object. We find it by path with a fallback search by mesh or material name, and fail safely.

## Decisions (2026-12-19)

1. **Name:** Yggdrasil (still to check it's free on Hexium and Thunderstore).
2. **Access:** east first; west maybe later. Idea to try in phase 2: instead of a separate root, widen and extend the trunk's own base down to the eastern land/sea, so the tree itself reaches the ground.
3. **Look:** start by making the vanilla tree itself solid. Judge it up close in game, then add only what it needs to look good: a close-up bark material first, then roots and foliage. Shoots come in two kinds:
   - **Big shoots:** invulnerable decoration, deterministic and local to each machine.
   - **Small "leaf" shoots:** real, choppable `YggaShoot` objects. They are networked and saved, placed once per area, and their logs fall to the ground (2+ km) if nobody catches them.
4. **Extras:** none for now. Keep it simple.

## Phase 0 results and changes (2026-12-19)

- Walking, slipping on steep parts and building on the solid tree all work.
- **Above 3000 m the whole tree disappeared.** Cause: vanilla treats `y > 3000` as "inside a dungeon" (`Character.InInterior`). That hides the overworld render group (sky, tree) and applies dungeon rules such as build limits and no wind. Dungeons actually sit at their entrance height + 5000 m, so the mod moves the line to 4800 m (the tree top is 4645 m).
- **Leaves and thin shoots look poor up close.** The leaves are 434 flat cards, 0.5 to 2 km each. The mod now hides the leaf cards and thin bark shoots near the camera (default 1200 m). They still show from far away, and they get no collider, so there are no invisible walls. "Thin" is measured per triangle by a ray through the bark (default < 60 m, tunable live with `ygg_fine`).
- **Close-up texture:** the vanilla bark texture is fine. A denser version of it near the camera is still wanted (Phase 1).
- **Shoots, new plan (Phase 3):** replace the hidden thin shoots and leaves with Mistlands trees grown procedurally out of the world tree, seeded by the world seed. Smaller trees branch off larger ones; the large ones are invulnerable, the small ones are choppable and their logs fall. They don't need to match the vanilla leaf layout.

## Before release

- Remove `AutoDev` in Yggdrasil.cs (temporary: always turns on devcommands and debugmode at world start).

## Phase 2: the tree rests on the first shore west of it (2026-12-19)

Tried and dropped: an extra procedural root; moving the tree well inside the world (its base then covered
whole continents). Now (Placement.cs) the tree slides west from its vanilla spot, 50 m at a time, only until
some of its lower trunk first sits at or below dry land, then 40 m more. `ygg_tp base` goes there;
`ygg_tp v x z` takes vanilla-tree coordinates.

## Phase 3 (started): plants and creatures

- The game's vegetation checks (IsBlocked, GetStaticSolidHeight) ignore the tree: nothing grows inside it or is
  blocked under it. `ygg_clean` removes what was wrongly placed before.
- Real Mistlands trees (YggaShoot1-3) grow on branch tops (normal.y > 0.8), 14 tries per zone, placed in
  ZoneSystem.PlaceVegetation (so once per zone, persisted, felled ones stay gone). `ygg_forest [r]` for zones
  generated before the mod.
- Seekers, seeker brutes and gjall spawn near a player up in the tree (local spawner, every 25 s, caps 3/1).
- Giant shoots show within the distance the game would draw a normal shoot (LOD bias), flat leaves beyond.
