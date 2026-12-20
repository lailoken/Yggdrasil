using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// Plants and creatures and the tree:
    ///  - the game's vegetation checks ignore the tree, so nothing grows inside it or is blocked under it;
    ///  - Mistlands trees grow on the tops of its branches, placed when a zone is first generated (like vanilla
    ///    vegetation, so felled ones stay gone);
    ///  - seekers and gjall turn up near players up in the tree.
    /// </summary>
    internal static class Vegetation
    {
        private static readonly string[] TreeNames = { "YggaShoot1", "YggaShoot2", "YggaShoot3" };
        private static readonly string[] SmallNames = { "YggaShoot_small1" };
        private const int TreeTriesPerZone = 6, SmallTriesPerZone = 5;
        private const float MinSpacing = 12f;

        /// <summary>Prefab names this mod grows on the branch tops.</summary>
        internal static bool IsTreeTopPlant(string prefabName) => TreeNames.Contains(prefabName) || SmallNames.Contains(prefabName);

        /// <summary>Downward raycast like the game's, but passing through the tree's own colliders.</summary>
        private static bool RaycastSkippingTree(Vector3 origin, float distance, int mask, out RaycastHit hit)
        {
            var hits = Physics.RaycastAll(origin, Vector3.down, distance, mask);
            hit = default;
            float best = float.MaxValue;
            bool found = false;
            foreach (var h in hits)
                if (!WorldTree.IsTree(h.collider) && h.distance < best) { best = h.distance; hit = h; found = true; }
            return found;
        }

        [HarmonyPatch(typeof(ZoneSystem), nameof(ZoneSystem.IsBlocked))]
        private static class NotBlockedByTree
        {
            private static bool Prefix(Vector3 p, int ___m_blockRayMask, ref bool __result)
            {
                if (WorldTree.Current == null) return true;
                p.y += 2000f;
                __result = RaycastSkippingTree(p, 10000f, ___m_blockRayMask, out _);
                return false;
            }
        }

        [HarmonyPatch(typeof(ZoneSystem), nameof(ZoneSystem.GetStaticSolidHeight))]
        private static class NoSnappingToTree
        {
            private static bool Prefix(Vector3 p, int ___m_staticSolidRayMask, ref float height, ref Vector3 normal, ref bool __result)
            {
                if (WorldTree.Current == null) return true;
                p.y += 1000f;
                if (RaycastSkippingTree(p, 2000f, ___m_staticSolidRayMask, out var hit) && !hit.collider.attachedRigidbody)
                {
                    height = hit.point.y; normal = hit.normal; __result = true;
                }
                else
                {
                    height = 0f; normal = Vector3.zero; __result = false;
                }
                return false;
            }
        }

        /// <summary>Mistlands trees on the branch tops of a zone being generated for the first time.</summary>
        [HarmonyPatch(typeof(ZoneSystem), "PlaceVegetation")]
        private static class TreeTopForest
        {
            private static void Postfix(Vector2s zoneID, Vector3 zoneCenterPos, ZoneSystem.SpawnMode mode, List<GameObject> spawnedObjects)
            {
                if (mode != ZoneSystem.SpawnMode.Full && mode != ZoneSystem.SpawnMode.Ghost) return;
                Populate(zoneID.x, zoneID.y, zoneCenterPos, mode, spawnedObjects);
                Towers.SpawnInZone(zoneID.x, zoneID.y, mode, spawnedObjects);
            }
        }

        internal static int Populate(int zx, int zy, Vector3 centre, ZoneSystem.SpawnMode mode, List<GameObject> spawned)
        {
            var tree = WorldTree.Current;
            if (tree == null || tree.TreeCollider == null || ZNetScene.instance == null) return 0;
            var trees = TreeNames.Select(n => ZNetScene.instance.GetPrefab(n)).Where(p => p != null).ToArray();
            var smalls = SmallNames.Select(n => ZNetScene.instance.GetPrefab(n)).Where(p => p != null).ToArray();
            if (trees.Length == 0 && smalls.Length == 0) return 0;
            int seed = WorldGenerator.instance != null ? WorldGenerator.instance.GetSeed() : 0;
            var rng = new System.Random(unchecked(seed ^ (zx * 73856093) ^ (zy * 19349663) ^ 0x7ee5));
            float half = ZoneSystem.c_ZoneSize / 2f;
            var placed = new List<Vector3>();
            for (int i = 0; i < TreeTriesPerZone + SmallTriesPerZone; i++)
            {
                bool small = i >= TreeTriesPerZone;
                var pool = small ? smalls : trees;
                var o = new Vector3(centre.x + ((float)rng.NextDouble() * 2f - 1f) * half, 6000f, centre.z + ((float)rng.NextDouble() * 2f - 1f) * half);
                float yaw = (float)rng.NextDouble() * 360f;
                float scale = 0.8f + 0.5f * (float)rng.NextDouble();
                if (pool.Length == 0) continue;
                var prefab = pool[rng.Next(pool.Length)];
                if (!tree.TreeCollider.Raycast(new Ray(o, Vector3.down), out var hit, 7000f)) continue;
                if (hit.normal.y < 0.8f) continue;                  // only the flat-enough tops
                if (Towers.Sites.Any(t => (t - hit.point).sqrMagnitude < Towers.KeepClear * Towers.KeepClear)) continue;
                if (Eagle.HasNest && (Eagle.Nest - hit.point).sqrMagnitude < Eagle.PlantFree * Eagle.PlantFree) continue;
                float spacing = small ? MinSpacing * 0.4f : MinSpacing;
                if (placed.Any(q => (q - hit.point).sqrMagnitude < spacing * spacing)) continue;
                placed.Add(hit.point);
                var rot = Quaternion.Euler(0f, yaw, 0f);
                var pos = hit.point - Vector3.up * (small ? 0.1f : 0.5f); // roots a little into the bark
                if (mode == ZoneSystem.SpawnMode.Ghost) ZNetView.StartGhostInit();
                var go = Object.Instantiate(prefab, pos, rot);
                var nv = go.GetComponent<ZNetView>();
                if (nv != null && !Mathf.Approximately(scale, 1f)) nv.SetLocalScale(Vector3.one * scale);
                if (mode == ZoneSystem.SpawnMode.Ghost)
                {
                    spawned?.Add(go);
                    ZNetView.FinishGhostInit();
                }
            }
            return placed.Count;
        }

        /// <summary>Removes plants and rocks the game put inside the tree before this was fixed (in loaded areas).</summary>
        internal static int CleanInside()
        {
            var tree = WorldTree.Current;
            var wg = WorldGenerator.instance;
            if (tree == null || wg == null || ZNetScene.instance == null) return 0;
            int n = 0;
            foreach (var nv in Object.FindObjectsOfType<ZNetView>())
            {
                if (nv == null || !nv.IsValid()) continue;
                var go = nv.gameObject;
                if (go.GetComponent<Character>() || go.GetComponent<Piece>() || go.GetComponent<ItemDrop>()) continue;
                if (!(go.GetComponent<TreeBase>() || go.GetComponent<Pickable>() || go.GetComponent<Destructible>() || go.GetComponent<MineRock>() || go.GetComponent<MineRock5>())) continue;
                var p = go.transform.position;
                if (p.y < wg.GetHeight(p.x, p.z) + 30f) continue;     // on the ground: fine
                if (!tree.FindTop(p.x, p.z, out var top) || top.y < p.y + 5f) continue; // on top of the tree: fine
                nv.ClaimOwnership();
                ZNetScene.instance.Destroy(go);
                n++;
            }
            return n;
        }
    }

    /// <summary>Seekers and gjall find players who climb into the tree.</summary>
    internal class TreeSpawner : MonoBehaviour
    {
        private const float Interval = 25f, MinHeight = YggdrasilPlugin.AboveClouds, Range = 150f;
        private float _next;

        private void Update()
        {
            if (Time.time < _next) return;
            var p = Player.m_localPlayer;
            // Density grows from 1x at the eastern base to 3x at the western end: more tries and higher caps.
            float density = p != null ? 1f + 2f * Towers.Progress(p.transform.position) : 1f;
            _next = Time.time + Interval / density;
            var tree = WorldTree.Current;
            if (p == null || tree == null || !YggdrasilPlugin.Fancy || p.IsDead() || p.InInterior() || p.transform.position.y < MinHeight || ZNetScene.instance == null) return;
            if (!tree.FindTop(p.transform.position.x, p.transform.position.z, out _)) return; // only over the tree

            int seekers = 0, gjall = 0;
            foreach (var c in Character.GetAllCharacters())
            {
                if (c == null || c.IsDead() || (c.transform.position - p.transform.position).sqrMagnitude > Range * Range) continue;
                var n = Utils.GetPrefabName(c.gameObject);
                if (n.StartsWith("Seeker")) seekers++;
                else if (n == "Gjall") gjall++;
            }
            string what = null;
            if (seekers < Mathf.RoundToInt(3f * density) && Random.value < 0.6f) what = Random.value < 0.15f ? "SeekerBrute" : "Seeker";
            else if (gjall < Mathf.RoundToInt(density) && Random.value < 0.2f) what = "Gjall";
            if (what == null) return;
            var prefab = ZNetScene.instance.GetPrefab(what);
            if (prefab == null) return;

            // Somewhere 40-80 m away, on the tree.
            for (int i = 0; i < 6; i++)
            {
                var off = Quaternion.Euler(0f, Random.value * 360f, 0f) * Vector3.forward * Random.Range(40f, 80f);
                var at = p.transform.position + off;
                if (!tree.FindTop(at.x, at.z, out var top) || Mathf.Abs(top.y - p.transform.position.y) > 60f) continue;
                var pos = top + Vector3.up * (what == "Gjall" ? 40f : 1f);
                var spawned = Object.Instantiate(prefab, pos, Quaternion.Euler(0f, Random.value * 360f, 0f));
                int level = Towers.TreeLevel(pos);
                if (level > 1) spawned.GetComponent<Character>()?.SetLevel(level);
                return;
            }
        }
    }

    /// <summary>
    /// Decides whether the full tree is shown: above FancyAbove, or when on or near the tree. Otherwise it looks
    /// plain vanilla from below: no giant shoots (the original leaves show), no branch-top plants, no spawns.
    /// The tree stays solid either way.
    /// </summary>
    internal class TreeLook : MonoBehaviour
    {
        private float _next, _nextScan;
        private readonly List<Renderer> _hidden = new List<Renderer>();
        private static readonly Collider[] Near = new Collider[256];

        private void Update()
        {
            if (Time.time < _next) return;
            _next = Time.time + 0.5f;
            var p = Player.m_localPlayer;
            bool fancy = true;
            if (p != null && WorldTree.Current != null && p.transform.position.y < YggdrasilPlugin.FancyAbove)
            {
                // Near the tree: over or under it within 200 m, or beside it (only the tree's own layer is
                // searched, so ground clutter can't crowd it out of the results).
                var pos = p.transform.position;
                fancy = WorldTree.Current.FindTop(pos.x, pos.z, out var top) && Mathf.Abs(top.y - pos.y) < 200f;
                if (!fancy)
                    // Standing on (or just above) any part of the tree, giant shoots included.
                    foreach (var h in Physics.RaycastAll(pos + Vector3.up, Vector3.down, 300f, LayerMask.GetMask("static_solid", "Default")))
                        if (WorldTree.IsTree(h.collider)) { fancy = true; break; }
                if (!fancy)
                {
                    int n = Physics.OverlapSphereNonAlloc(pos, 200f, Near, LayerMask.GetMask("static_solid"));
                    for (int i = 0; i < n && !fancy; i++)
                        if (WorldTree.IsTree(Near[i])) fancy = true;
                }
            }
            bool changed = fancy != YggdrasilPlugin.Fancy;
            YggdrasilPlugin.Fancy = fancy;

            if (fancy)
            {
                if (_hidden.Count > 0)
                {
                    foreach (var r in _hidden) if (r != null) r.enabled = true;
                    _hidden.Clear();
                }
                return;
            }
            // Hide the branch-top plants (rescanning now and then, as zones load).
            if (!changed && Time.time < _nextScan) return;
            _nextScan = Time.time + 5f;
            var wg = WorldGenerator.instance;
            foreach (var nv in Object.FindObjectsOfType<ZNetView>())
            {
                if (nv == null || !Vegetation.IsTreeTopPlant(Utils.GetPrefabName(nv.gameObject))) continue;
                var pos = nv.transform.position;
                if (wg != null && pos.y < wg.GetHeight(pos.x, pos.z) + 30f) continue; // a normal one on the ground
                foreach (var r in nv.GetComponentsInChildren<Renderer>())
                    if (r.enabled) { r.enabled = false; _hidden.Add(r); }
            }
        }
    }
}

namespace Yggdrasil
{
    /// <summary>
    /// The first time a character stands on the tree above the clouds (where its forests grow), they get a biome
    /// discovery message, like reaching a new biome. Remembered per character.
    /// </summary>
    internal class TreeDiscovery : MonoBehaviour
    {
        private const string Key = "Yggdrasil.Discovered";
        private static readonly AccessTools.FieldRef<Character, Collider> GroundCollider = AccessTools.FieldRefAccess<Character, Collider>("m_lastGroundCollider");
        private float _next;

        private void Update()
        {
            if (Time.time < _next) return;
            _next = Time.time + 1f;
            var p = Player.m_localPlayer;
            if (p == null || MessageHud.instance == null || p.m_customData.ContainsKey(Key)) return;
            if (!p.IsOnGround() || p.transform.position.y < YggdrasilPlugin.AboveClouds) return;
            if (!WorldTree.IsTree(GroundCollider(p))) return;
            p.m_customData[Key] = "1";
            MessageHud.instance.ShowBiomeFoundMsg("Yggdrasil", true);
        }
    }
}
