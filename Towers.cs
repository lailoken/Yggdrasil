using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// Dvergr guard towers on the tree, each standing on a flat, unbreakable disc of bark set into the branch
    /// (a level base on a curved branch). Sites come from the tree and the seed; the towers themselves are the game's own
    /// Mistlands locations, spawned when their zone is first generated (so they persist like any location).
    /// Creatures on the tree (towers included) get more stars the further west they are.
    /// </summary>
    internal static class Towers
    {
        private static readonly string[] Candidates = { "Mistlands_GuardTower1_new", "Mistlands_GuardTower2_new", "Mistlands_GuardTower3_new",
            "Mistlands_GuardTower1_ruined_new", "Mistlands_GuardTower1_ruined_new2", "Mistlands_GuardTower3_ruined_new" };
        // Every tower has about 7 m of foundation below its base (hidden in the plinth); more than that is a basement.
        private const float MaxBelow = 8.5f;
        private static List<ZoneSystem.ZoneLocation> _usable;
        internal static string UsableSummary = "";

        /// <summary>The candidate towers without anything (a basement, a cellar) going down below their base.</summary>
        private static List<ZoneSystem.ZoneLocation> Usable()
        {
            if (_usable != null) return _usable;
            var zs = ZoneSystem.instance;
            if (zs == null) return new List<ZoneSystem.ZoneLocation>();
            _usable = new List<ZoneSystem.ZoneLocation>();
            var notes = new List<string>();
            foreach (var name in Candidates)
            {
                var loc = Traverse.Create(zs).Method("GetLocation", new[] { typeof(string) }).GetValue<ZoneSystem.ZoneLocation>(name);
                if (loc == null) { notes.Add(name + ": missing"); continue; }
                loc.m_prefab.Load();
                var asset = loc.m_prefab.Asset;
                if (asset == null) { notes.Add(name + ": not loaded"); continue; }
                float low = 0f;
                var rootInv = asset.transform.worldToLocalMatrix;
                foreach (var mf in asset.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    var b = mf.sharedMesh.bounds;
                    var m = rootInv * mf.transform.localToWorldMatrix;
                    for (int c = 0; c < 8; c++)
                    {
                        var corner = b.center + Vector3.Scale(b.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                        low = Mathf.Min(low, m.MultiplyPoint3x4(corner).y);
                    }
                }
                bool ok = low >= -MaxBelow;
                notes.Add($"{name}: reaches {-low:F1} m down{(ok ? "" : " (basement, skipped)")}");
                if (ok) _usable.Add(loc);
            }
            UsableSummary = string.Join("\n", notes);
            YggdrasilPlugin.Log.LogInfo("Tower types:\n" + UsableSummary);
            return _usable;
        }
        // About 100 towers, sparse in the east and getting denser towards the western end.
        private const int MaxTowers = 100;
        private const float SpacingEast = 1100f, SpacingWest = 350f;
        // The base: a flat, unbreakable disc of world-tree bark, its top just above the highest bark under the
        // tower, its sides running down into the branch.
        private const float PlinthRadius = 14f, Footprint = 12f, PlinthAbove = 0.3f, PlinthDepth = 40f;
        private static GameObject _root;
        internal const float KeepClear = 45f; // no branch-top plants this close to a tower

        internal static readonly List<Vector3> Sites = new List<Vector3>(); // plinth top centres
        private static float _xEast, _xWest;

        internal static void Build(WorldTree tree, Vector3[] wv, int[] bark, Vector3 shore)
        {
            Clear();
            if (tree.TreeCollider == null || WorldGenerator.instance == null) return;
            _xEast = shore != Vector3.zero ? shore.x : bark.Max(i => wv[i].x);
            _xWest = bark.Min(i => wv[i].x);

            // Candidate spots: flat-enough tops, well up, inside the world; picked in a seeded order, spaced out.
            var b = new Bounds(wv[bark[0]], Vector3.zero);
            foreach (var i in bark) b.Encapsulate(wv[i]);
            var cands = new List<Vector3>();
            for (float x = b.min.x; x <= b.max.x; x += 120f)
                for (float z = b.min.z; z <= b.max.z; z += 120f)
                {
                    if (new Vector2(x, z).magnitude > 9800f) continue;
                    if (!tree.TreeCollider.Raycast(new Ray(new Vector3(x, 6000f, z), Vector3.down), out var hit, 7000f)) continue;
                    if (hit.normal.y < 0.85f || hit.point.y < 1500f) continue;
                    cands.Add(hit.point);
                }
            var rng = new System.Random(WorldGenerator.instance.GetSeed() ^ 0x70e5);
            foreach (var c in cands.OrderBy(_ => rng.Next()))
            {
                if (Sites.Count >= MaxTowers) break;
                if (Eagle.HasNest && new Vector2(Eagle.Nest.x - c.x, Eagle.Nest.z - c.z).magnitude < Eagle.TowerFree) continue;
                float p = Progress(c);
                if (rng.NextDouble() > 0.25 + 0.75 * p) continue;           // fewer tries in the east
                float spacing = Mathf.Lerp(SpacingEast, SpacingWest, p);
                if (Sites.Any(s => new Vector2(s.x - c.x, s.z - c.z).magnitude < spacing)) continue;
                Sites.Add(PlinthTop(tree, c));
            }

            _root = new GameObject("Yggdrasil_Plinths");
            var mesh = Plinth(ShootGrower.TreeMetersPerUv > 0f ? ShootGrower.TreeMetersPerUv : 1000f);
            // Hræsvelgr's nest stands on a plinth of its own, three times as wide and a metre lower.
            var nestMesh = Plinth(ShootGrower.TreeMetersPerUv > 0f ? ShootGrower.TreeMetersPerUv : 1000f, PlinthRadius * 3f);
            if (Eagle.HasNest) Eagle.Nest = PlinthTop(tree, Eagle.Nest, PlinthRadius * 3f) + Vector3.down * 1f;
            foreach (var site in Eagle.HasNest ? Sites.Concat(new[] { Eagle.Nest }) : Sites)
            {
                var m = Eagle.HasNest && site == Eagle.Nest ? nestMesh : mesh;
                var go = new GameObject("Plinth");
                go.transform.SetParent(_root.transform, false);
                go.transform.position = site;
                go.layer = LayerMask.NameToLayer("static_solid");
                go.AddComponent<MeshFilter>().sharedMesh = m;
                go.AddComponent<MeshRenderer>().sharedMaterial = tree.BarkMaterial;
                go.AddComponent<MeshCollider>().sharedMesh = m;
            }

            YggdrasilPlugin.Log.LogInfo($"Towers: {Sites.Count} sites (" + string.Join("; ", Sites.Select(s => $"ygg_tp {s.x:F0} {s.z:F0}")) + ")");
        }

        /// <summary>Plinth top over a spot: the highest bark under its flat top (so no bark pokes through), plus a hair.</summary>
        private static Vector3 PlinthTop(WorldTree tree, Vector3 c, float radius = PlinthRadius)
        {
            float top = c.y;
            for (int k = 0; k < 16; k++)
                for (float r = Footprint * 0.5f; r <= radius; r += Footprint * 0.5f)
                {
                    float a = k * Mathf.PI * 2f / 16f;
                    var from = new Vector3(c.x + Mathf.Cos(a) * r, c.y + 200f, c.z + Mathf.Sin(a) * r);
                    if (tree.TreeCollider.Raycast(new Ray(from, Vector3.down), out var h, 400f) && h.point.y > top) top = h.point.y;
                }
            return new Vector3(c.x, top + PlinthAbove, c.z);
        }

        internal static void Clear()
        {
            Sites.Clear();
            if (_root != null) Object.Destroy(_root);
            _root = null;
        }

        internal static bool IsPlinth(Collider c) => _root != null && c != null && c.transform.IsChildOf(_root.transform);

        /// <summary>A flat-topped mound: flat out to PlinthRadius, then rounding off and falling away ever more
        /// steeply (exponential) down into the branch. UV'd at the tree's own metres-per-UV.</summary>
        private static Mesh Plinth(float mpu, float radius = PlinthRadius)
        {
            const int sides = 40, rings = 14;
            const float fall = 14f, k = 3.2f;            // horizontal reach of the slope; steepness growth
            var verts = new List<Vector3> { Vector3.zero };
            var uvs = new List<Vector2> { Vector2.zero };
            for (int ring = 1; ring <= rings; ring++)
            {
                float r, y;
                if (ring <= 3) { r = radius * ring / 3f; y = 0f; }
                else
                {
                    float t = (ring - 3) / (float)(rings - 3);
                    r = radius + fall * t;
                    y = -PlinthDepth * (Mathf.Exp(k * t) - 1f) / (Mathf.Exp(k) - 1f);
                }
                for (int s2 = 0; s2 <= sides; s2++)
                {
                    float a = 2f * Mathf.PI * s2 / sides;
                    var v = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
                    verts.Add(v);
                    uvs.Add(new Vector2(v.x / mpu, (v.z - v.y) / mpu));
                }
            }
            var tris = new List<int>();
            for (int s2 = 0; s2 < sides; s2++) { tris.Add(0); tris.Add(1 + s2 + 1); tris.Add(1 + s2); }
            for (int ring = 0; ring < rings - 1; ring++)
                for (int s2 = 0; s2 < sides; s2++)
                {
                    int a0 = 1 + ring * (sides + 1) + s2, a1 = a0 + 1, b0 = a0 + sides + 1, b1 = b0 + 1;
                    tris.Add(a0); tris.Add(a1); tris.Add(b0);
                    tris.Add(a1); tris.Add(b1); tris.Add(b0);
                }
            var m = new Mesh { name = "Yggdrasil_Plinth" };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateTangents();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Spawns the tower of any site in this zone (called when the zone is generated).</summary>
        internal static int SpawnInZone(int zx, int zy, ZoneSystem.SpawnMode mode, List<GameObject> spawned)
        {
            var zs = ZoneSystem.instance;
            if (zs == null || Sites.Count == 0) return 0;
            int n = 0;
            for (int i = 0; i < Sites.Count; i++)
            {
                var s = Sites[i];
                var z = ZoneSystem.GetZone(s);
                if (z.x != zx || z.y != zy) continue;
                var usable = Usable();
                if (usable.Count == 0) { YggdrasilPlugin.Log.LogWarning("No usable tower types"); return n; }
                var loc = usable[i % usable.Count];
                var at = s;
                int seed = WorldGenerator.instance.GetSeed() + zx * 4271 + zy * 9187;
                var rot = Quaternion.Euler(0f, (i * 67) % 360, 0f);
                AccessTools.Method(typeof(ZoneSystem), "SpawnLocation").Invoke(zs, new object[] { loc, seed, at, rot, mode, spawned ?? new List<GameObject>(), false });
                n++;
            }
            return n;
        }

        /// <summary>Removes everything (tower, rock, loot, spawners) around the tower sites, in loaded areas.</summary>
        internal static int ClearSpawned()
        {
            int n = 0;
            foreach (var nv in Object.FindObjectsOfType<ZNetView>())
            {
                if (nv == null || !nv.IsValid() || nv.GetComponent<Player>()) continue;
                var p = nv.transform.position;
                if (!Sites.Any(s => new Vector2(s.x - p.x, s.z - p.z).magnitude < 60f && p.y > s.y - 60f && p.y < s.y + 120f)) continue;
                nv.ClaimOwnership();
                ZNetScene.instance.Destroy(nv.gameObject);
                n++;
            }
            return n;
        }

        /// <summary>Star level (1 = none, 2 = one, 3 = two) for a creature at this spot on the tree:
        /// mostly none in the east, rising to nearly all two-star at the western end.</summary>
        /// <summary>0 at the eastern base of the tree, 1 at its western end.</summary>
        internal static float Progress(Vector3 pos)
        {
            float span = _xEast - _xWest;
            return span > 1f ? Mathf.Clamp01((_xEast - pos.x) / span) : 0f;
        }

        internal static int TreeLevel(Vector3 pos)
        {
            float p = Progress(pos);
            float two = Mathf.SmoothStep(0f, 0.95f, Mathf.Clamp01((p - 0.25f) / 0.7f));
            float one = (1f - two) * Mathf.Clamp01(p * 1.6f) * 0.8f;
            float r = Random.value;
            return r < two ? 3 : r < two + one ? 2 : 1;
        }

        internal static bool OnTree(Vector3 pos)
        {
            var tree = WorldTree.Current;
            var wg = WorldGenerator.instance;
            if (tree == null || wg == null || pos.y < wg.GetHeight(pos.x, pos.z) + 100f) return false;
            return tree.FindTop(pos.x, pos.z, out _) || Sites.Any(s => (s - pos).sqrMagnitude < 80f * 80f);
        }

        // Tower spawners (and any other creature spawner up on the tree) follow the east-west level scale.
        [HarmonyPatch(typeof(CreatureSpawner), "Spawn")]
        private static class SpawnerLevels
        {
            private static void Postfix(ZNetView __result)
            {
                if (__result == null) return;
                var c = __result.GetComponent<Character>();
                if (c != null && OnTree(c.transform.position)) c.SetLevel(TreeLevel(c.transform.position));
            }
        }

        // Locations can carry terrain-levelling parts. Up on the tree they would drag the real ground up to
        // the tower's height, so they're switched off there.
        [HarmonyPatch(typeof(TerrainModifier), "Awake")]
        private static class NoTerrainLevellingUpThere
        {
            private static bool Prefix(TerrainModifier __instance)
            {
                var wg = WorldGenerator.instance;
                var p = __instance.transform.position;
                if (WorldTree.Current == null || wg == null || p.y < wg.GetHeight(p.x, p.z) + 100f) return true;
                __instance.enabled = false;
                Object.Destroy(__instance);
                return false;
            }
        }

        [HarmonyPatch(typeof(TerrainOp), "Awake")]
        private static class NoTerrainOpsUpThere
        {
            private static bool Prefix(TerrainOp __instance)
            {
                var wg = WorldGenerator.instance;
                var p = __instance.transform.position;
                if (WorldTree.Current == null || wg == null || p.y < wg.GetHeight(p.x, p.z) + 100f) return true;
                Object.Destroy(__instance.gameObject);
                return false;
            }
        }
    }
}
