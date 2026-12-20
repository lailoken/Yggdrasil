using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// Splits the vanilla world tree mesh into:
    ///  - core: the thick bark. Stays drawn by the vanilla renderer (sky camera, any distance) and gets a collider.
    ///  - fine: leaf cards and thin bark shoots, in grid chunks that are hidden near the camera and get no collider.
    /// Everything is derived from the game's own mesh at load, identically on every machine.
    /// </summary>
    internal class WorldTree
    {
        internal static WorldTree Current;
        /// <summary>Below this height the trunk's collider is one-sided, so you can get out if you slip inside.</summary>
        private const float OneSidedBelow = 1000f;

        // No tuples: the game's runtime lacks System.ValueTuple.
        private sealed class Cell { public readonly List<int> Bark = new List<int>(); public readonly List<int> Leaf = new List<int>(); }

        private const string BranchPath = "_Environment/YggdrasilBranch/branch";
        private const float ChunkSize = 500f; // world metres per fine chunk (in each axis)

        internal MeshFilter Branch { get; private set; }
        internal float Thickness { get; private set; }
        /// <summary>+1 if Cross(b - a, c - a) of a bark triangle points out of the bark, -1 if into it.</summary>
        internal float OutwardSign { get; private set; } = 1f;
        internal string Summary { get; private set; }
        internal Material BarkMaterial { get; private set; }

        /// <summary>Sets the bark's face culling: 0 = draw both sides, 1 = front faces hidden, 2 = back faces hidden (vanilla).</summary>
        internal string ApplyCull(int cull)
        {
            if (BarkMaterial == null) return "no bark material";
            BarkMaterial.SetFloat("_Cull", cull);
            if (BarkMaterial.HasProperty("_TwoSidedNormals"))
                BarkMaterial.SetFloat("_TwoSidedNormals", cull == 0 ? 1f : 0f);
            return $"bark _Cull {BarkMaterial.GetFloat("_Cull")} (has _Cull: {BarkMaterial.HasProperty("_Cull")}), two-sided normals {(BarkMaterial.HasProperty("_TwoSidedNormals") ? BarkMaterial.GetFloat("_TwoSidedNormals").ToString() : "n/a")}";
        }

        // The vanilla mesh and materials, remembered across rebuilds (and after a failed build) per branch object.
        private static MeshFilter _vanillaOwner;
        private static Mesh _vanillaMesh;
        private static Material[] _vanillaMaterials;
        private Mesh _originalMesh;
        private Material[] _originalMaterials;
        private GameObject _solid;
        private GameObject _shoots;
        private static Vector3 _vanillaPos;
        private static Quaternion _vanillaRot;
        internal Placement.Result Placed { get; private set; }
        private MeshCollider _collider;
        internal MeshCollider TreeCollider => _collider;
        private List<Roots.Root> _roots = new List<Roots.Root>();

        /// <summary>True for the tree's own colliders (bark and giant shoots).</summary>
        internal static bool IsTree(Collider c)
        {
            var cur = Current;
            if (cur == null || c == null) return false;
            if (c == cur._collider) return true;
            if (cur._roots.Any(r => r.Collider == c)) return true;
            if (Towers.IsPlinth(c)) return true;
            if (Eagle.IsNest(c)) return true;
            return cur._shoots != null && c.transform.IsChildOf(cur._shoots.transform);
        }
        private readonly List<GameObject> _chunks = new List<GameObject>();

        internal static MeshFilter FindBranch()
        {
            var go = GameObject.Find(BranchPath);
            var mf = go != null ? go.GetComponent<MeshFilter>() : null;
            if (mf != null && mf.sharedMesh != null)
                return mf;
            // Fallback: any scene renderer using the world tree material.
            foreach (var r in Resources.FindObjectsOfTypeAll<MeshRenderer>())
            {
                if (r.gameObject.scene.IsValid() && r.sharedMaterials.Any(m => m != null && m.name.StartsWith("yggdrasil_branch")))
                {
                    mf = r.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                    {
                        YggdrasilPlugin.Log.LogInfo($"World tree found by material at {YggdrasilPlugin.GetPath(r.transform)}");
                        return mf;
                    }
                }
            }
            return null;
        }

        internal static void Build(MeshFilter branch, float thickness)
        {
            var tree = new WorldTree { Branch = branch, Thickness = thickness };
            YggdrasilPlugin.BuiltWith = YggdrasilPlugin.TreeSettings();
            bool ok = false;
            try { ok = tree.DoBuild(); }
            catch (System.Exception e) { YggdrasilPlugin.Log.LogError("Building the solid tree failed: " + e); }
            if (ok)
                Current = tree;
            else
                tree.Destroy(); // put the vanilla tree back, so a later ygg_fine can retry
        }

        private bool DoBuild()
        {
            var log = YggdrasilPlugin.Log;
            var renderer = Branch.GetComponent<MeshRenderer>();
            if (_vanillaOwner != Branch || _vanillaMesh == null)
            {
                if (Branch.sharedMesh.name.StartsWith("Yggdrasil_"))
                {
                    log.LogError("World tree mesh was already replaced; restart the world to rebuild.");
                    return false;
                }
                _vanillaOwner = Branch;
                _vanillaPos = Branch.transform.position;
                _vanillaRot = Branch.transform.rotation;
                _vanillaMesh = Branch.sharedMesh;
                _vanillaMaterials = renderer.sharedMaterials;
            }
            var src = _vanillaMesh;
            if (!src.isReadable)
            {
                log.LogError($"World tree mesh '{src.name}' is not readable; can't build a collider.");
                return false;
            }
            _originalMesh = src;
            _originalMaterials = _vanillaMaterials;

            int barkSub = -1, leafSub = -1;
            for (int i = 0; i < src.subMeshCount && i < _originalMaterials.Length; i++)
            {
                string n = _originalMaterials[i] != null ? _originalMaterials[i].name.ToLowerInvariant() : "";
                if (n.Contains("leaf")) leafSub = i; else if (barkSub < 0) barkSub = i;
            }
            if (barkSub < 0)
            {
                log.LogError("World tree has no bark submesh; leaving it alone.");
                return false;
            }

            var verts = src.vertices;
            var bark = src.GetTriangles(barkSub);
            var leaves = leafSub >= 0 ? src.GetTriangles(leafSub) : new int[0];
            var t = Branch.transform;

            // 0. Move the tree so its real trunk stands on this world's east coast.
            t.SetPositionAndRotation(_vanillaPos, _vanillaRot);
            {
                var vw = new Vector3[verts.Length];
                for (int i = 0; i < verts.Length; i++) vw[i] = t.TransformPoint(verts[i]);
                Placed = Placement.Find(vw, bark, _vanillaPos, _vanillaRot);
                if (Placed != null) t.SetPositionAndRotation(Placed.Position, Placed.Rotation);
            }

            // 1. Collider from all bark, used to measure thickness.
            _solid = new GameObject("Yggdrasil_Solid");
            _solid.layer = LayerMask.NameToLayer("static_solid");
            _solid.transform.SetPositionAndRotation(t.position, t.rotation);
            _solid.transform.localScale = t.lossyScale;
            _collider = _solid.AddComponent<MeshCollider>();
            _collider.sharedMesh = MakeMesh("Yggdrasil_Collision", verts, bark);

            // 1b. Some branch tips of the vanilla model are folded inside out: their faces point into the
            // branch, so they are invisible from outside and you fall through them. Turn those faces round.
            var inverted = FindInverted(verts, bark, t);
            foreach (int i in inverted)
            {
                int tmp = bark[3 * i + 1]; bark[3 * i + 1] = bark[3 * i + 2]; bark[3 * i + 2] = tmp;
            }
            if (inverted.Count > 0)
                _collider.sharedMesh = MakeMesh("Yggdrasil_Collision", verts, bark);

            // 2. Thickness per bark triangle: cast from just inside the surface straight through the bark.
            var thin = new bool[bark.Length / 3];
            int thinCount = 0;
            // Always measured: the shoot grower uses it to find the branch tips.
            var d = MeasureThickness(verts, bark, t);
            LogHistogram(d);
            if (Thickness > 0f)
                for (int i = 0; i < thin.Length; i++)
                    if (d[i] < Thickness) { thin[i] = true; thinCount++; }

            // 3. Core (thick bark): vanilla renderer + collider.
            var core = new List<int>(bark.Length);
            var fineBark = new List<int>();
            for (int i = 0; i < thin.Length; i++)
                (thin[i] ? fineBark : core).AddRange(new[] { bark[3 * i], bark[3 * i + 1], bark[3 * i + 2] });
            var coreMesh = MakeMesh("Yggdrasil_Core", verts, core.ToArray(), src);
            Branch.sharedMesh = coreMesh;
            // Our own copy of the bark material, drawn from both sides: the vanilla model has folded, inside-out
            // spots that otherwise show as holes (and as invisible floors once the collider is fixed).
            BarkMaterial = new Material(_originalMaterials[barkSub]) { name = _originalMaterials[barkSub].name + "_ygg" };
            ApplyCull(0);
            renderer.sharedMaterials = new[] { BarkMaterial };
            _collider.sharedMesh = MakeMesh("Yggdrasil_Collision", verts, core.ToArray());

            // 4. Fine parts in chunks, children of the branch so they share its transform, layer and sky camera.
            var barkMat = BarkMaterial;
            var leafMat = leafSub >= 0 ? _originalMaterials[leafSub] : null;
            var cells = new Dictionary<Vector3Int, Cell>();
            void Add(int[] tris, int i, bool isLeaf)
            {
                var c = t.TransformPoint((verts[tris[i]] + verts[tris[i + 1]] + verts[tris[i + 2]]) / 3f);
                var key = new Vector3Int(Mathf.FloorToInt(c.x / ChunkSize), Mathf.FloorToInt(c.y / ChunkSize), Mathf.FloorToInt(c.z / ChunkSize));
                if (!cells.TryGetValue(key, out var cell))
                    cells[key] = cell = new Cell();
                var list = isLeaf ? cell.Leaf : cell.Bark;
                list.Add(tris[i]); list.Add(tris[i + 1]); list.Add(tris[i + 2]);
            }
            var fb = fineBark.ToArray();
            for (int i = 0; i < fb.Length; i += 3) Add(fb, i, false);
            for (int i = 0; i < leaves.Length; i += 3) Add(leaves, i, true);

            foreach (var kv in cells)
            {
                var go = new GameObject($"Yggdrasil_Fine_{kv.Key.x}_{kv.Key.y}_{kv.Key.z}");
                go.layer = Branch.gameObject.layer;
                go.transform.SetParent(t, false);
                var mats = new List<Material>();
                var subs = new List<int[]>();
                if (kv.Value.Bark.Count > 0) { subs.Add(kv.Value.Bark.ToArray()); mats.Add(barkMat); }
                if (kv.Value.Leaf.Count > 0 && leafMat != null) { subs.Add(kv.Value.Leaf.ToArray()); mats.Add(leafMat); }
                go.AddComponent<MeshFilter>().sharedMesh = MakeMesh(go.name, verts, subs, src);
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = mats.ToArray();
                mr.shadowCastingMode = renderer.shadowCastingMode;
                mr.receiveShadows = renderer.receiveShadows;
                _chunks.Add(go);
            }
            var updater = Branch.gameObject.GetComponent<FineChunkCuller>() ?? Branch.gameObject.AddComponent<FineChunkCuller>();
            updater.Set(_chunks.Select(c => c.GetComponent<MeshRenderer>()).ToArray());

            Summary = (Placed != null ? Placed.Summary + "\n" : "") + $"Solid tree: {core.Count / 3} solid bark triangles; hidden near camera: {thinCount} thin-shoot + {leaves.Length / 3} leaf triangles in {_chunks.Count} chunks (thin < {Thickness:F0} m)";

            // 5. Real shoots where the leaf cards and branch tips are.
            if (YggdrasilPlugin.ShootsEnabled.Value)
            {
                var world = new Vector3[verts.Length];
                for (int i = 0; i < verts.Length; i++) world[i] = t.TransformPoint(verts[i]);
                ShootGrower.TreeBark = BarkMaterial;
                ShootGrower.TreeMetersPerUv = MetersPerUv(world, bark, src.uv);
                _shoots = ShootGrower.Grow(world, bark, d, leaves, inverted, OutwardSign, _collider, out var shootSummary);
                if (shootSummary != null) Summary += "\n" + shootSummary;
            }

            // 5b. Two roots down into the land, near where the trunk meets it.
            if (Placed != null)
            {
                var world = new Vector3[verts.Length];
                for (int i = 0; i < verts.Length; i++) world[i] = t.TransformPoint(verts[i]);
                _roots = Roots.Build(world, bark, Placed.Shore, BarkMaterial, MetersPerUv(world, bark, src.uv));
                foreach (var r in _roots) Summary += "\n" + r.Summary;
            }

            // 5c. Dvergr tower sites with their stone plinths.
            {
                var world = new Vector3[verts.Length];
                for (int i = 0; i < verts.Length; i++) world[i] = t.TransformPoint(verts[i]);
                Eagle.FindNest(this, Placed != null ? Placed.FromVanilla : Matrix4x4.identity);
                Towers.Build(this, world, bark, Placed != null ? Placed.Shore : Vector3.zero);
                Eagle.BuildNest();
            }

            // 6. Final collider, solid from both sides (above OneSidedBelow): some vanilla tips are crumpled slivers folded through
            // themselves, where no single facing is right, and a one-sided collider lets you drop into them.
            // Near the base it stays one-sided (outward faces only), so anyone who slips inside can walk out.
            var both = new List<int>(core.Count * 2);
            both.AddRange(core);
            for (int i = 0; i < core.Count; i += 3)
            {
                float cy = (t.TransformPoint(verts[core[i]]).y + t.TransformPoint(verts[core[i + 1]]).y + t.TransformPoint(verts[core[i + 2]]).y) / 3f;
                if (cy < OneSidedBelow) continue;
                both.Add(core[i]); both.Add(core[i + 2]); both.Add(core[i + 1]);
            }
            // No mesh cleaning: it could drop the reversed copies as duplicates.
            _collider.cookingOptions = MeshColliderCookingOptions.CookForFasterSimulation | MeshColliderCookingOptions.WeldColocatedVertices;
            _collider.sharedMesh = MakeMesh("Yggdrasil_Collision", verts, both.ToArray());
            log.LogInfo(Summary);
            return true;
        }

        internal void Destroy()
        {
            foreach (var c in _chunks)
                if (c != null) Object.Destroy(c);
            _chunks.Clear();
            if (_solid != null) Object.Destroy(_solid);
            if (_shoots != null) Object.Destroy(_shoots);
            foreach (var r in _roots) if (r.Go != null) Object.Destroy(r.Go);
            _roots.Clear();
            Towers.Clear();
            Eagle.ClearNest();
            if (Branch != null && _vanillaOwner == Branch) Branch.transform.SetPositionAndRotation(_vanillaPos, _vanillaRot);
            if (BarkMaterial != null) Object.Destroy(BarkMaterial);
            if (Branch != null && _originalMesh != null)
            {
                Branch.sharedMesh = _originalMesh;
                Branch.GetComponent<MeshRenderer>().sharedMaterials = _originalMaterials;
                var culler = Branch.GetComponent<FineChunkCuller>();
                if (culler != null) culler.Set(new MeshRenderer[0]);
            }
            if (Current == this) Current = null;
        }

        /// <summary>Diagnostics for ygg_info: renderer settings of the vanilla tree vs. our chunks.</summary>
        internal IEnumerable<string> Diagnose(Vector3 cam)
        {
            string Desc(Renderer r)
            {
                var mf = r.GetComponent<MeshFilter>();
                var m = mf != null ? mf.sharedMesh : null;
                return $"{r.name}: enabled {r.enabled} active {r.gameObject.activeInHierarchy} visible {r.isVisible} layer {LayerMask.LayerToName(r.gameObject.layer)} " +
                       $"dist {Mathf.Sqrt(r.bounds.SqrDistance(cam)):F0} bounds {r.bounds.size:F0} mesh {(m != null ? m.name + " v" + m.vertexCount + " sub" + m.subMeshCount : "none")} " +
                       $"mats [{string.Join(",", r.sharedMaterials.Select(x => x != null ? x.name + "/" + x.shader.name + "/q" + x.renderQueue : "null"))}] " +
                       $"off {r.forceRenderingOff} rlm {r.renderingLayerMask} probes {r.lightProbeUsage} sort {r.sortingLayerID}/{r.sortingOrder} propblock {r.HasPropertyBlock()}";
            }
            var vr = Branch.GetComponent<MeshRenderer>();
            yield return "Vanilla " + Desc(vr);
            var rs = _chunks.Where(c => c != null).Select(c => c.GetComponent<MeshRenderer>()).ToList();
            yield return $"Chunks: {rs.Count}, enabled {rs.Count(r => r.enabled)}, visible {rs.Count(r => r.isVisible)}";
            foreach (var r in rs.OrderBy(r => r.bounds.SqrDistance(cam)).Take(2))
                yield return "Chunk " + Desc(r);
            var sky = GameCamera.instance != null ? GameCamera.instance.m_skyCamera : null;
            var main = GameCamera.instance != null ? GameCamera.instance.GetComponent<Camera>() : null;
            int layer = Branch.gameObject.layer;
            if (sky != null) yield return $"Sky camera draws layer {LayerMask.LayerToName(layer)}: {(sky.cullingMask & (1 << layer)) != 0}, enabled {sky.enabled}";
            if (main != null) yield return $"Main camera draws layer {LayerMask.LayerToName(layer)}: {(main.cullingMask & (1 << layer)) != 0}";
        }

        /// <summary>Raycasts straight down onto the solid tree at x,z.</summary>
        internal bool FindTop(float x, float z, out Vector3 point)
        {
            point = Vector3.zero;
            bool found = false;
            var ray = new Ray(new Vector3(x, 6000f, z), Vector3.down);
            foreach (var c in new[] { _collider }.Concat(_roots.Select(r => r.Collider)))
                if (c != null && c.Raycast(ray, out var hit, 7000f) && (!found || hit.point.y > point.y))
                {
                    point = hit.point;
                    found = true;
                }
            return found;
        }

        /// <summary>Typical world metres per unit of texture coordinate on the bark (median over triangle edges).</summary>
        internal static float MetersPerUv(Vector3[] world, int[] tris, Vector2[] uv)
        {
            if (uv == null || uv.Length != world.Length) return 0f;
            var r = new List<float>();
            for (int i = 0; i < tris.Length; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = tris[i + e], b = tris[i + (e + 1) % 3];
                    float du = (uv[a] - uv[b]).magnitude;
                    if (du > 1e-6f) r.Add((world[a] - world[b]).magnitude / du);
                }
            if (r.Count == 0) return 0f;
            r.Sort();
            return r[r.Count / 2];
        }

        /// <summary>Bark triangles that face the wrong way. A ray from just in front of a face, along its normal,
        /// crosses the surface an even number of times on the way out if the face points outward (odd if inward).
        /// Whichever kind most faces are counts as right; the rest are inverted.</summary>
        private List<int> FindInverted(Vector3[] verts, int[] tris, Transform t)
        {
            int n = tris.Length / 3;
            var odd = new bool[n];
            var skip = new bool[n];
            int oddCount = 0;
            bool oldBackfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            try
            {
                for (int i = 0; i < n; i++)
                {
                    var a = t.TransformPoint(verts[tris[3 * i]]);
                    var b = t.TransformPoint(verts[tris[3 * i + 1]]);
                    var c = t.TransformPoint(verts[tris[3 * i + 2]]);
                    var nrm = Vector3.Cross(b - a, c - a);
                    if (nrm.sqrMagnitude < 1e-8f) { skip[i] = true; continue; }
                    nrm.Normalize();
                    var o = (a + b + c) / 3f + nrm * 0.05f;
                    int crossings = 0;
                    for (int k = 0; k < 64 && _collider.Raycast(new Ray(o, nrm), out var hit, 30000f); k++)
                    {
                        crossings++;
                        o = hit.point + nrm * 0.05f;
                    }
                    if ((crossings & 1) == 1) { odd[i] = true; oddCount++; }
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = oldBackfaces;
            }
            bool majorityOdd = oddCount * 2 > n;
            var result = new List<int>();
            for (int i = 0; i < n; i++)
                if (!skip[i] && odd[i] != majorityOdd) result.Add(i);
            YggdrasilPlugin.Log.LogInfo($"Inside-out bark faces turned round: {result.Count} of {n}");
            return result;
        }

        private float[] MeasureThickness(Vector3[] verts, int[] tris, Transform t)
        {
            var result = new float[tris.Length / 3];
            bool oldBackfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            try
            {
                // Try both normal directions and keep whichever finds the opposite wall more often,
                // so this works whatever the mesh's winding is.
                var inward = Cast(verts, tris, t, -1f, out int hitsIn);
                var outward = Cast(verts, tris, t, 1f, out int hitsOut);
                result = hitsIn >= hitsOut ? inward : outward;
                OutwardSign = hitsIn >= hitsOut ? -1f : 1f;
                YggdrasilPlugin.Log.LogInfo($"Thickness rays: {hitsIn} inward / {hitsOut} outward hits of {result.Length}; using {(hitsIn >= hitsOut ? "inward" : "outward")}");
            }
            finally
            {
                Physics.queriesHitBackfaces = oldBackfaces;
            }
            return result;
        }

        private float[] Cast(Vector3[] verts, int[] tris, Transform t, float sign, out int hits)
        {
            var d = new float[tris.Length / 3];
            hits = 0;
            for (int i = 0; i < d.Length; i++)
            {
                var a = t.TransformPoint(verts[tris[3 * i]]);
                var b = t.TransformPoint(verts[tris[3 * i + 1]]);
                var c = t.TransformPoint(verts[tris[3 * i + 2]]);
                var n = Vector3.Cross(b - a, c - a).normalized * sign;
                var o = (a + b + c) / 3f - n * 0.5f; // just behind this face, so it isn't hit itself
                if (_collider.Raycast(new Ray(o, -n), out var hit, 3000f))
                {
                    d[i] = hit.distance;
                    hits++;
                }
                else
                    d[i] = float.MaxValue;
            }
            return d;
        }

        private static void LogHistogram(float[] d)
        {
            var edges = new[] { 10f, 20f, 40f, 60f, 80f, 120f, 160f, 240f, 400f, 800f, float.MaxValue };
            var counts = new int[edges.Length];
            foreach (var v in d)
                for (int i = 0; i < edges.Length; i++)
                    if (v < edges[i] || i == edges.Length - 1) { counts[i]++; break; }
            var parts = edges.Select((e, i) => $"<{(e == float.MaxValue ? "inf" : e.ToString("F0"))}:{counts[i]}");
            YggdrasilPlugin.Log.LogInfo("Bark thickness (m, triangles): " + string.Join(" ", parts));
        }

        private static Mesh MakeMesh(string name, Vector3[] verts, int[] tris, Mesh uvSource = null)
            => MakeMesh(name, verts, new List<int[]> { tris }, uvSource);

        /// <summary>Builds a mesh from some triangles of the source, keeping only the vertices they use
        /// (so its bounds cover just those triangles).</summary>
        private static Mesh MakeMesh(string name, Vector3[] verts, List<int[]> subs, Mesh source)
        {
            var remap = new Dictionary<int, int>();
            var used = new List<int>();
            var newSubs = new List<int[]>();
            foreach (var tris in subs)
            {
                var n = new int[tris.Length];
                for (int i = 0; i < tris.Length; i++)
                {
                    if (!remap.TryGetValue(tris[i], out var j))
                    {
                        j = used.Count;
                        remap[tris[i]] = j;
                        used.Add(tris[i]);
                    }
                    n[i] = j;
                }
                newSubs.Add(n);
            }
            T[] Pick<T>(T[] a) => a != null && a.Length == verts.Length ? used.Select(i => a[i]).ToArray() : null;

            var m = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.vertices = Pick(verts);
            if (source != null)
            {
                var normals = Pick(source.normals); if (normals != null) m.normals = normals;
                var tangents = Pick(source.tangents); if (tangents != null) m.tangents = tangents;
                var uv = Pick(source.uv); if (uv != null) m.uv = uv;
                var uv2 = Pick(source.uv2); if (uv2 != null) m.uv2 = uv2;
                var colors = Pick(source.colors); if (colors != null) m.colors = colors;
            }
            m.subMeshCount = newSubs.Count;
            for (int i = 0; i < newSubs.Count; i++)
                m.SetTriangles(newSubs[i], i);
            m.RecalculateBounds();
            return m;
        }
    }

    /// <summary>Hides fine chunks near the camera (and everywhere while the player is in a dungeon).</summary>
    internal class FineChunkCuller : MonoBehaviour
    {
        private MeshRenderer[] _chunks = new MeshRenderer[0];
        private Bounds[] _bounds = new Bounds[0];
        private float _next;

        /// <summary>World bounds are worked out once here: the tree never moves, and a disabled
        /// renderer's bounds aren't kept up to date.</summary>
        internal void Set(MeshRenderer[] chunks)
        {
            _chunks = chunks;
            _bounds = new Bounds[chunks.Length];
            for (int i = 0; i < chunks.Length; i++)
            {
                var t = chunks[i].transform;
                var b = chunks[i].GetComponent<MeshFilter>().sharedMesh.bounds;
                var wb = new Bounds(t.TransformPoint(b.center), Vector3.zero);
                for (int c = 0; c < 8; c++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    wb.Encapsulate(t.TransformPoint(corner));
                }
                _bounds[i] = wb;
            }
            _next = 0f;
        }

        private void LateUpdate()
        {
            if (Time.time < _next) return;
            _next = Time.time + 0.25f;
            var cam = GameCamera.instance != null ? GameCamera.instance.transform.position : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);
            bool overworld = RenderGroupSystem.IsGroupActive(RenderGroup.Overworld);
            float r = YggdrasilPlugin.ShootDrawDistance;
            float r2 = r * r;
            for (int i = 0; i < _chunks.Length; i++)
            {
                var mr = _chunks[i];
                if (mr == null) continue;
                bool show = overworld && (!YggdrasilPlugin.Fancy || _bounds[i].SqrDistance(cam) > r2);
                if (mr.enabled != show) mr.enabled = show;
            }
        }
    }
}
