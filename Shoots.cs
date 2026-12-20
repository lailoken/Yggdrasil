using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// Grows giant, invulnerable copies of the Mistlands shoots (YggaShoot1-3) on the world tree:
    ///  1. fixed: one where each flat leaf card was, and one over each ill-formed thin branch tip;
    ///  2. random: smaller shoots branching off those, recursively, from the world seed.
    /// They are plain local objects (no ZDO): every client grows the same ones from the same mesh and seed.
    /// </summary>
    internal static class ShootGrower
    {
        private static readonly string[] Names = { "YggaShoot1", "YggaShoot2", "YggaShoot3" };
        private const float ShootHeight = 30f; // a scale-1 shoot is about this tall, leaves included
        private const float RootCut = 1.0f;    // the roots splay out below this height (scale 1); they shrink from here down
        private const float RootBottom = -4.6f; // lowest point of the roots
        private const float WidenTo = 5f;      // below this height the trunk is widened, so it tapers less to the cut
        private const float WidenBy = 1.5f;    // ... by this much at the cut

        private sealed class Template
        {
            public GameObject Go;
            public readonly List<Vector3> TipPos = new List<Vector3>();
            public readonly List<Vector3> TipDir = new List<Vector3>();
            public readonly List<Vector3> Probes = new List<Vector3>(); // spread-out points of the whole shoot
            public Vector3 Axis;
            public float TrunkMetersPerUv; // at scale 1
            public readonly Dictionary<int, GameObject> Variants = new Dictionary<int, GameObject>();
        }

        private sealed class Sprout
        {
            public Template T; public Vector3 Pos; public Vector3 Dir; public float Scale; public int Depth;
        }

        internal static GameObject Grow(Vector3[] wv, int[] bark, float[] thick, int[] leaves, List<int> inverted, float outwardSign,
            MeshCollider tree, out string summary)
        {
            var log = YggdrasilPlugin.Log;
            summary = null;
            var root = new GameObject("Yggdrasil_Shoots");
            var templates = MakeTemplates(root.transform);
            if (templates.Count == 0)
            {
                log.LogWarning("Mistlands shoot prefabs not found; no shoots grown.");
                return root;
            }
            int seed = WorldGenerator.instance != null ? WorldGenerator.instance.GetSeed() : 0;
            var rng = new System.Random(seed ^ 0x59676764);

            var queue = new Queue<Sprout>();
            int leafCount = 0, tipCount = 0, foldCount = 0;
            foreach (var s in LeafAnchors(wv, bark, leaves))
            {
                s.T = templates[rng.Next(templates.Count)];
                queue.Enqueue(s); leafCount++;
            }
            foreach (var s in TipAnchors(wv, bark, thick, YggdrasilPlugin.TipThickness.Value))
            {
                s.T = templates[rng.Next(templates.Count)];
                queue.Enqueue(s); tipCount++;
            }

            foreach (var s in FoldAnchors(wv, bark, inverted, outwardSign))
            {
                s.T = templates[rng.Next(templates.Count)];
                queue.Enqueue(s); foldCount++;
            }

            // Breadth-first, so the budget is spread over the whole tree rather than spent on the first branch.
            int max = YggdrasilPlugin.MaxShoots.Value, placed = 0, random = 0, rejected = 0, lowDropped = 0, shrunk = 0;
            float minScale = YggdrasilPlugin.MinShootScale.Value;
            var tipIdx = new List<int>();
            var cells = new List<ShootCuller.Cell>();
            bool oldBackfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = false; // only count rays that enter the tree from outside
            try
            {
                while (queue.Count > 0 && placed < max)
                {
                    var s = queue.Dequeue();
                    // Turn the shoot about its own axis until none of its branches grow into the world tree.
                    // Fixed shoots must stay, so they take the best turn found; random ones are dropped if all fail.
                    Quaternion rot = Quaternion.identity;
                    int best = int.MaxValue;
                    float yaw0 = (float)rng.NextDouble() * 360f;
                    for (int k = 0; k < 8 && best > 0; k++)
                    {
                        var r = Quaternion.FromToRotation(Vector3.up, s.Dir) * Quaternion.AngleAxis(yaw0 + k * 45f, Vector3.up);
                        int hits = TreeHits(s.T, s.Pos, r, s.Scale, tree);
                        if (hits < best) { best = hits; rot = r; }
                    }
                    if (best > 0 && s.Depth > 0) { rejected++; continue; }
                    // Keep clear of the ground: fixed shoots shrink until they fit, random ones are dropped.
                    if (!ClearOfGround(s.T, s.Pos, rot, s.Scale))
                    {
                        if (s.Depth > 0) { lowDropped++; continue; }
                        while (s.Scale > 1f && !ClearOfGround(s.T, s.Pos, rot, s.Scale))
                        {
                            s.Scale *= 0.8f;
                            s.Pos += s.Dir * (0.5f * s.Scale); // keep the base near the bark as it shrinks
                        }
                        shrunk++;
                    }

                    var go = Object.Instantiate(Variant(s.T, s.Scale, s.T.Go.transform.parent), s.Pos, rot, root.transform);
                    go.transform.localScale = Vector3.one * s.Scale;
                    go.SetActive(true);
                    // Each shoot's own extent (all its renderers and colliders), so the distance is to its nearest part.
                    var cell = new ShootCuller.Cell();
                    bool any = false;
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    {
                        if (any) cell.Bounds.Encapsulate(r.bounds); else { cell.Bounds = r.bounds; any = true; }
                        cell.Renderers.Add(r);
                    }
                    foreach (var col in go.GetComponentsInChildren<Collider>(true))
                        if (any) cell.Bounds.Encapsulate(col.bounds);
                    if (any) cells.Add(cell);
                    placed++;
                    if (s.Depth > 0) random++;

                    float childScale = s.Scale * (0.3f + 0.2f * (float)rng.NextDouble());
                    if (childScale < minScale || s.T.TipPos.Count == 0)
                        continue;
                    int n = 1 + rng.Next(3);
                    tipIdx.Clear();
                    tipIdx.AddRange(Enumerable.Range(0, s.T.TipPos.Count));
                    for (int k = 0; k < n && tipIdx.Count > 0; k++)
                    {
                        int pick = rng.Next(tipIdx.Count);
                        int i = tipIdx[pick];
                        tipIdx.RemoveAt(pick);
                        var at = go.transform.TransformPoint(s.T.TipPos[i]);
                        var dir = (rot * s.T.TipDir[i] + Vector3.up * 0.3f).normalized;
                        float cs = childScale * (0.8f + 0.4f * (float)rng.NextDouble());
                        queue.Enqueue(new Sprout
                        {
                            T = templates[rng.Next(templates.Count)],
                            Pos = at - dir * (1.8f * cs), // sink the base well into the parent branch
                            Dir = dir, Scale = cs, Depth = s.Depth + 1,
                        });
                    }
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = oldBackfaces;
            }
            root.AddComponent<ShootCuller>().Cells = cells.ToArray();
            log.LogInfo($"Shoot draw distance now: {YggdrasilPlugin.ShootDrawDistance:F0} m");
            summary = $"Shoot trunks: {(YggdrasilPlugin.TreeBarkOnShoots.Value ? "world-tree bark" : "Mistlands bark")} (tree {TreeMetersPerUv:F1} m/uv, shoot {string.Join("/", templates.Select(x => x.TrunkMetersPerUv.ToString("F2")))} m/uv at scale 1)\n" +
                $"Shoots: {placed} grown ({leafCount} at leaf cards, {tipCount} on branch tips, {foldCount} on folded tips, {random} random, {rejected} dropped for growing into the tree, {lowDropped} dropped and {shrunk} shrunk for reaching too low; budget {max}, min scale {minScale:F1}, seed {seed})";
            log.LogInfo(summary);
            return root;
        }

        /// <summary>Inactive copies of the shoot prefabs with all scripts stripped: just meshes, LODs and colliders.</summary>
        private static List<Template> MakeTemplates(Transform parent)
        {
            var result = new List<Template>();
            var paleMats = new Dictionary<Material, Material>();
            var holder = new GameObject("Templates");
            holder.transform.SetParent(parent, false);
            holder.SetActive(false); // nothing under it ever wakes, so the prefab scripts never run
            foreach (var name in Names)
            {
                var prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(name) : null;
                if (prefab == null) continue;
                var lg = prefab.GetComponent<LODGroup>();
                if (lg != null && NormalSize <= 0f)
                {
                    var lods = lg.GetLODs();
                    if (lods.Length > 0) { NormalSize = lg.size; NormalCullHeight = lods[lods.Length - 1].screenRelativeTransitionHeight; }
                }
                var go = Object.Instantiate(prefab, holder.transform, false);
                go.name = name + "_giant";
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                // Scripts may depend on each other, so strip in a few passes.
                for (int pass = 0; pass < 4; pass++)
                    foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
                        Object.DestroyImmediate(mb);
                foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
                    if (ps != null) Object.DestroyImmediate(ps.gameObject);
                foreach (Transform ch in go.transform.Cast<Transform>().ToList())
                    if (ch.name == "viewblock" || ch.name == "log_spawnp") Object.DestroyImmediate(ch.gameObject);
                foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);

                var axis = FindAxis(go);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    r.sharedMaterials = r.sharedMaterials.Select(x => NoSnow(x, paleMats)).ToArray();
                var t = new Template { Go = go, Axis = axis, TrunkMetersPerUv = TrunkDensity(go) };
                FindTips(go, t);
                result.Add(t);
            }
            return result;
        }

        /// <summary>Reshapes every LOD mesh (and the collider): the lower trunk is widened so it tapers less, and the
        /// roots below it get progressively smaller and shorter, so the shoot looks grafted into the branch.</summary>
        /// <summary>The world tree's bark material and texture density, set before Grow, for the shoot trunks.</summary>
        internal static Material TreeBark;
        /// <summary>LOD data of a normal-size shoot: its size and the screen height at which the game stops drawing it.</summary>
        internal static float NormalSize, NormalCullHeight;
        internal static float TreeMetersPerUv;

        private const float Step = 1.25f; // size steps for the root shapes: one mesh set per step

        /// <summary>Metres per texture-coordinate unit on the shoot's trunk at scale 1.</summary>
        private static float TrunkDensity(GameObject go)
        {
            var lod0 = go.transform.Find("Lod0");
            var mf = lod0 != null ? lod0.GetComponent<MeshFilter>() : null;
            var mr = lod0 != null ? lod0.GetComponent<MeshRenderer>() : null;
            if (mf == null || mr == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) return 0f;
            int trunk = System.Array.FindIndex(mr.sharedMaterials, m => m != null && m.name.ToLowerInvariant().Contains("trunk"));
            if (trunk < 0) return 0f;
            var w = mf.sharedMesh.vertices.Select(p => go.transform.InverseTransformPoint(lod0.TransformPoint(p))).ToArray();
            return WorldTree.MetersPerUv(w, mf.sharedMesh.GetTriangles(trunk), mf.sharedMesh.uv);
        }

        /// <summary>Trunk centre (x, z) just above where the roots start, from the detailed LOD.</summary>
        private static Vector3 FindAxis(GameObject go)
        {
            var lod0 = go.transform.Find("Lod0");
            var mf0 = lod0 != null ? lod0.GetComponent<MeshFilter>() : null;
            if (mf0 == null || mf0.sharedMesh == null || !mf0.sharedMesh.isReadable) return Vector3.zero;
            var ring = mf0.sharedMesh.vertices.Select(p => go.transform.InverseTransformPoint(lod0.TransformPoint(p)))
                .Where(p => p.y >= RootCut && p.y < RootCut + 0.5f).ToList();
            if (ring.Count < 3) return Vector3.zero;
            var c = ring.Aggregate(Vector3.zero, (a, b) => a + b) / ring.Count;
            return new Vector3(c.x, 0f, c.z);
        }

        /// <summary>The template reshaped for shoots of about this size: the lower trunk widened so it tapers less,
        /// and the roots shrinking steadily (in width and length) from the full size down to about a normal
        /// shoot's size at their tips. Made once per size step and reused.</summary>
        private static GameObject Variant(Template t, float scale, Transform holder)
        {
            int step = Mathf.Max(0, Mathf.RoundToInt(Mathf.Log(Mathf.Max(scale, 1f)) / Mathf.Log(Step)));
            if (t.Variants.TryGetValue(step, out var v)) return v;
            float s = Mathf.Pow(Step, step);
            v = Object.Instantiate(t.Go, holder, false);
            v.name = $"{t.Go.name}_{s:F1}";
            foreach (var mf in v.GetComponentsInChildren<MeshFilter>(true))
            {
                var src = mf.sharedMesh;
                if (src == null || !src.isReadable) continue;
                var toTemplate = v.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                var m = Reshape(src, toTemplate, t.Axis, s);
                mf.sharedMesh = m;
                var mc = mf.GetComponent<MeshCollider>();
                if (mc != null) mc.sharedMesh = TrunkOnly(m, mf.GetComponent<MeshRenderer>());
            }
            // Trunk in the world tree's own bark, its texture scaled to the same size in metres as on the tree.
            if (YggdrasilPlugin.TreeBarkOnShoots.Value && TreeBark != null && TreeMetersPerUv > 0f && t.TrunkMetersPerUv > 0f)
            {
                var bark = new Material(TreeBark) { name = $"{TreeBark.name}_shoot{s:F1}" };
                float f = t.TrunkMetersPerUv * s / TreeMetersPerUv; // tree-UV units per shoot-UV unit
                foreach (var prop in bark.GetTexturePropertyNames())
                    if (bark.HasProperty(prop) && bark.GetTexture(prop) != null)
                        bark.SetTextureScale(prop, bark.GetTextureScale(prop) * f);
                foreach (var r in v.GetComponentsInChildren<Renderer>(true))
                    r.sharedMaterials = r.sharedMaterials.Select(x => x != null && x.name.ToLowerInvariant().Contains("trunk") ? bark : x).ToArray();
            }
            t.Variants[step] = v;
            return v;
        }

        private static Mesh Reshape(Mesh src, Matrix4x4 toTemplate, Vector3 axisXZ, float scale)
        {
            var m = Object.Instantiate(src);
            m.name = $"{src.name}_graft{scale:F1}";
            var toMesh = toTemplate.inverse;
            var v = src.vertices;
            var nv = new Vector3[v.Length];
            // Roots: the size factor falls from WidenBy at the top of the roots to 1/scale at their tips
            // (so the tips end up normal size once the shoot is scaled up), steadily (exponentially).
            float rate = Mathf.Log(WidenBy * scale); // factor = WidenBy * exp(-rate * t)
            float depth = RootCut - RootBottom;
            for (int i = 0; i < v.Length; i++)
            {
                var p = toTemplate.MultiplyPoint3x4(v[i]);
                if (p.y < WidenTo)
                {
                    float f;
                    if (p.y >= RootCut)
                    {
                        float k = Mathf.Clamp01((WidenTo - p.y) / (WidenTo - RootCut));
                        f = 1f + (WidenBy - 1f) * k * k * (3f - 2f * k);
                    }
                    else
                    {
                        float t = Mathf.Clamp01((RootCut - p.y) / depth);
                        f = WidenBy * Mathf.Exp(-rate * t);
                        // Length shrinks the same way: each bit of root is as much shorter as it is narrower.
                        float along = rate > 1e-3f ? WidenBy * (1f - Mathf.Exp(-rate * t)) / rate : WidenBy * t;
                        p.y = RootCut - depth * along;
                    }
                    var axis = new Vector3(axisXZ.x, p.y, axisXZ.z);
                    p = axis + Vector3.Scale(p - axis, new Vector3(f, 1f, f));
                }
                nv[i] = toMesh.MultiplyPoint3x4(p);
            }
            m.vertices = nv;
            m.RecalculateBounds();
            return m;
        }

        /// <summary>The collider: trunk and branches only. The leaves are cut-out cards whose clear parts
        /// would be invisible floors at this size.</summary>
        private static Mesh TrunkOnly(Mesh m, MeshRenderer mr)
        {
            if (mr == null) return m;
            var mats = mr.sharedMaterials;
            var tris = new List<int>();
            for (int sub = 0; sub < m.subMeshCount && sub < mats.Length; sub++)
                if (mats[sub] != null && !mats[sub].name.ToLowerInvariant().Contains("leaf"))
                    tris.AddRange(m.GetTriangles(sub));
            var c = new Mesh { name = m.name + "_trunk", indexFormat = m.indexFormat };
            c.vertices = m.vertices;
            c.SetTriangles(tris, 0);
            c.RecalculateBounds();
            return c;
        }

        /// <summary>True if no part of the shoot comes within the configured distance of the ground (or sea).</summary>
        private static bool ClearOfGround(Template t, Vector3 pos, Quaternion rot, float scale)
        {
            var wg = WorldGenerator.instance;
            if (wg == null) return true;
            float clearance = YggdrasilPlugin.GroundClearance.Value;
            foreach (var p in t.Probes)
            {
                var w = pos + rot * (p * scale);
                float ground = Mathf.Max(wg.GetHeight(w.x, w.z), ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f);
                if (w.y < ground + clearance) return false;
            }
            return true;
        }

        /// <summary>Copies of the shoot materials without height snow: vegetation frosts itself by world height
        /// (for mountain trees), which up in the tree turns everything white-blue.</summary>
        private static Material NoSnow(Material src, Dictionary<Material, Material> done)
        {
            if (src == null) return src;
            if (done.TryGetValue(src, out var m)) return m;
            m = new Material(src) { name = src.name + "_ygg" };
            if (m.HasProperty("_AddSnow")) m.SetFloat("_AddSnow", 0f);
            // The Mistlands leaves are teal; less blue makes them a green closer to the tree's own foliage.
            if (src.name.ToLowerInvariant().Contains("leaf") && m.HasProperty("_Color"))
                m.SetColor("_Color", new Color(0.85f, 1f, 0.5f, 1f));
            if (src.name.ToLowerInvariant().Contains("leaf") && m.HasProperty("_MainTex") && m.GetTexture("_MainTex") is Texture2D leafTex)
            {
                float cutoff = m.HasProperty("_Cutoff") ? m.GetFloat("_Cutoff") : 0.5f;
                var full = SolidMips(leafTex, cutoff);
                if (full != null) m.SetTexture("_MainTex", full);
            }
            done[src] = m;
            return m;
        }

        /// <summary>A copy of a cut-out leaf texture whose smaller (distance) versions keep as much leaf as the full one.
        /// Normally averaging thins the leaves out with distance, so far-off foliage turns see-through and misty.</summary>
        private static Texture2D SolidMips(Texture2D tex, float cutoff)
        {
            try
            {
                var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prev = RenderTexture.active;
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, true, false)
                    { name = tex.name + "_solid", wrapMode = tex.wrapMode, filterMode = tex.filterMode, anisoLevel = tex.anisoLevel };
                copy.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0, false);
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);

                var level = copy.GetPixels(0);
                int w = tex.width, h = tex.height;
                float target = Coverage(level, 1f, cutoff);
                for (int mip = 1; mip < copy.mipmapCount; mip++)
                {
                    int nw = Mathf.Max(1, w / 2), nh = Mathf.Max(1, h / 2);
                    var next = new Color[nw * nh];
                    for (int y = 0; y < nh; y++)
                        for (int x = 0; x < nw; x++)
                        {
                            var c = new Color(0, 0, 0, 0);
                            int n = 0;
                            for (int dy = 0; dy < 2; dy++)
                                for (int dx = 0; dx < 2; dx++)
                                {
                                    int sx = Mathf.Min(w - 1, 2 * x + dx), sy = Mathf.Min(h - 1, 2 * y + dy);
                                    c += level[sy * w + sx]; n++;
                                }
                            next[y * nw + x] = c / n;
                        }
                    // Scale alpha so the same share of texels passes the cut-off as in the full-size texture.
                    float lo = 0.5f, hi = 8f;
                    for (int it = 0; it < 16; it++)
                    {
                        float mid = (lo + hi) / 2f;
                        if (Coverage(next, mid, cutoff) < target) lo = mid; else hi = mid;
                    }
                    var scaled = new Color[next.Length];
                    for (int i = 0; i < next.Length; i++) { var c = next[i]; c.a = Mathf.Clamp01(c.a * hi); scaled[i] = c; }
                    copy.SetPixels(scaled, mip);
                    level = next; w = nw; h = nh;
                }
                copy.Apply(false, true);
                return copy;
            }
            catch (System.Exception e)
            {
                YggdrasilPlugin.Log.LogWarning("Leaf texture copy failed, keeping the original: " + e.Message);
                return null;
            }
        }

        private static float Coverage(Color[] px, float scale, float cutoff)
        {
            int n = 0;
            foreach (var c in px) if (c.a * scale >= cutoff) n++;
            return (float)n / px.Length;
        }

        /// <summary>How many of the shoot's branches would grow into the world tree, placed like this.</summary>
        private static int TreeHits(Template t, Vector3 pos, Quaternion rot, float scale, MeshCollider tree)
        {
            if (tree == null) return 0;
            var from = pos + rot * (Vector3.up * 4f * scale); // above the part that's meant to be sunk in
            int hits = 0;
            foreach (var p in t.Probes)
            {
                var to = pos + rot * (p * scale);
                var seg = to - from;
                float len = seg.magnitude;
                if (len > 0.01f && tree.Raycast(new Ray(from, seg / len), out _, len)) hits++;
            }
            return hits;
        }

        /// <summary>Branch ends of the shoot's trunk: where smaller shoots sprout from.</summary>
        private static void FindTips(GameObject go, Template t)
        {
            var lod0 = go.transform.Find("Lod0");
            var mf = lod0 != null ? lod0.GetComponent<MeshFilter>() : null;
            var mr = lod0 != null ? lod0.GetComponent<MeshRenderer>() : null;
            if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable || mr == null) return;
            int trunk = System.Array.FindIndex(mr.sharedMaterials, m => m != null && m.name.ToLowerInvariant().Contains("trunk"));
            if (trunk < 0 || trunk >= mf.sharedMesh.subMeshCount) return;
            var v = mf.sharedMesh.vertices;
            var all = v.Select(p => go.transform.InverseTransformPoint(lod0.TransformPoint(p))).Where(p => p.y > 3f)
                .OrderByDescending(p => p.sqrMagnitude).ToList();
            foreach (var p in all)
            {
                if (t.Probes.Count >= 24) break;
                if (t.Probes.Any(q => (q - p).sqrMagnitude < 16f)) continue;
                t.Probes.Add(p);
            }
            var pts = mf.sharedMesh.GetTriangles(trunk).Distinct().Select(i => go.transform.InverseTransformPoint(lod0.TransformPoint(v[i])))
                .Where(p => p.y > 6f)
                .OrderByDescending(p => new Vector2(p.x, p.z).magnitude + 0.5f * p.y).ToList();
            foreach (var p in pts)
            {
                if (t.TipPos.Count >= 6) break;
                if (t.TipPos.Any(q => (q - p).sqrMagnitude < 25f)) continue;
                var outward = new Vector3(p.x, 0f, p.z);
                t.TipPos.Add(p);
                t.TipDir.Add((outward.normalized + Vector3.up * 0.8f).normalized);
            }
        }

        /// <summary>One shoot per leaf card, growing from the nearest bark through the card.</summary>
        private static IEnumerable<Sprout> LeafAnchors(Vector3[] wv, int[] bark, int[] leaves)
        {
            var barkVerts = bark.Distinct().Select(i => wv[i]).ToArray();
            // Leaf cards: triangles joined by shared vertices.
            var parent = new Dictionary<int, int>();
            int Find(int a) { while (parent.TryGetValue(a, out var p) && p != a) a = p; return a; }
            for (int i = 0; i < leaves.Length; i += 3)
            {
                foreach (var v in new[] { leaves[i], leaves[i + 1], leaves[i + 2] })
                    if (!parent.ContainsKey(v)) parent[v] = v;
                int r = Find(leaves[i]);
                parent[Find(leaves[i + 1])] = r;
                parent[Find(leaves[i + 2])] = r;
            }
            foreach (var card in parent.Keys.ToList().Select(k => new KeyValuePair<int, int>(k, Find(k))).ToList().GroupBy(x => x.Value, x => x.Key))
            {
                var pts = card.Select(i => wv[i]).ToArray();
                var c = pts.Aggregate(Vector3.zero, (a, b) => a + b) / pts.Length;
                var b0 = new Bounds(pts[0], Vector3.zero);
                foreach (var p in pts) b0.Encapsulate(p);
                float size = b0.size.magnitude;
                var nearest = barkVerts[0];
                float best = float.MaxValue;
                foreach (var p in barkVerts)
                {
                    float d = (p - c).sqrMagnitude;
                    if (d < best) { best = d; nearest = p; }
                }
                var dir = c - nearest;
                dir = (dir.sqrMagnitude > 1f ? dir.normalized : Vector3.up) + Vector3.up * 0.6f;
                dir.Normalize();
                float scale = Mathf.Clamp(size * 0.8f / ShootHeight, 3f, 60f);
                yield return new Sprout { Pos = nearest - dir * (2.5f * scale), Dir = dir, Scale = scale };
            }
        }

        /// <summary>One shoot over each patch of inside-out bark (folded branch tips), growing outward from it.</summary>
        private static IEnumerable<Sprout> FoldAnchors(Vector3[] wv, int[] bark, List<int> inverted, float outwardSign)
        {
            if (inverted == null || inverted.Count == 0) yield break;
            var weld = new Dictionary<Vector3Int, int>();
            int W(int i)
            {
                var k = new Vector3Int(Mathf.RoundToInt(wv[i].x * 10f), Mathf.RoundToInt(wv[i].y * 10f), Mathf.RoundToInt(wv[i].z * 10f));
                if (!weld.TryGetValue(k, out var w)) weld[k] = w = i;
                return w;
            }
            var parent = new Dictionary<int, int>();
            int Find(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
            foreach (int t in inverted)
            {
                int a = W(bark[3 * t]), b = W(bark[3 * t + 1]), c = W(bark[3 * t + 2]);
                foreach (var v in new[] { a, b, c }) if (!parent.ContainsKey(v)) parent[v] = v;
                int r = Find(a); parent[Find(b)] = r; parent[Find(c)] = r;
            }
            var groups = inverted.Select(t => new KeyValuePair<int, int>(Find(W(bark[3 * t])), t)).ToList().GroupBy(x => x.Key, x => x.Value);
            foreach (var g in groups)
            {
                var center = Vector3.zero;
                var normal = Vector3.zero;
                var bounds = new Bounds(wv[bark[3 * g.First()]], Vector3.zero);
                int count = 0;
                foreach (int t in g)
                {
                    var a = wv[bark[3 * t]]; var b = wv[bark[3 * t + 1]]; var c = wv[bark[3 * t + 2]];
                    center += (a + b + c) / 3f; count++;
                    normal += Vector3.Cross(b - a, c - a) * outwardSign; // area-weighted, already turned round
                    bounds.Encapsulate(a); bounds.Encapsulate(b); bounds.Encapsulate(c);
                }
                center /= count;
                var dir = (normal.sqrMagnitude > 1e-6f ? normal.normalized : Vector3.up) + Vector3.up * 0.3f;
                dir.Normalize();
                float scale = Mathf.Clamp(bounds.size.magnitude / ShootHeight, 3f, 40f);
                yield return new Sprout { Pos = center - dir * (2.5f * scale), Dir = dir, Scale = scale };
            }
        }

        /// <summary>One shoot over each thin branch end, pointing along the branch and as wide as it.</summary>
        private static IEnumerable<Sprout> TipAnchors(Vector3[] wv, int[] bark, float[] thick, float tipThickness)
        {
            if (tipThickness <= 0f) yield break;
            // Weld by position: the mesh splits vertices along UV seams.
            var weld = new int[wv.Length];
            var keys = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < wv.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(wv[i].x * 20f), Mathf.RoundToInt(wv[i].y * 20f), Mathf.RoundToInt(wv[i].z * 20f));
                if (!keys.TryGetValue(k, out var w)) keys[k] = w = i;
                weld[i] = w;
            }
            var thickVerts = new HashSet<int>();
            var parent = new Dictionary<int, int>();
            int Find(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
            for (int t = 0; t < thick.Length; t++)
            {
                int a = weld[bark[3 * t]], b = weld[bark[3 * t + 1]], c = weld[bark[3 * t + 2]];
                if (thick[t] >= tipThickness) { thickVerts.Add(a); thickVerts.Add(b); thickVerts.Add(c); continue; }
                foreach (var v in new[] { a, b, c }) if (!parent.ContainsKey(v)) parent[v] = v;
                int r = Find(a); parent[Find(b)] = r; parent[Find(c)] = r;
            }
            foreach (var cluster in parent.Keys.ToList().Select(k => new KeyValuePair<int, int>(k, Find(k))).ToList().GroupBy(x => x.Value, x => x.Key))
            {
                var all = cluster.ToList();
                if (all.Count < 4) continue;
                var edge = all.Where(thickVerts.Contains).Select(i => wv[i]).ToList();
                var pts = all.Select(i => wv[i]).ToList();
                var basePt = (edge.Count > 0 ? edge : pts).Aggregate(Vector3.zero, (x, y) => x + y) / (edge.Count > 0 ? edge.Count : pts.Count);
                var tip = pts.OrderByDescending(p => (p - basePt).sqrMagnitude).First();
                float len = (tip - basePt).magnitude;
                float radius = edge.Count > 0 ? edge.Average(p => (p - basePt).magnitude) : len * 0.2f;
                // A real tip sticks out from where it joins the branch; a crease or flat strip doesn't.
                if (len < 5f || len < 1.5f * radius) continue;
                var dir = (tip - basePt) / len;
                float scale = Mathf.Clamp(Mathf.Max(len * 1.2f / ShootHeight, radius / 1.2f), 2f, 80f);
                yield return new Sprout { Pos = basePt - dir * (1.0f * scale), Dir = dir, Scale = scale };
            }
        }
    }

    /// <summary>Shows the shoots only near the camera; further away the tree's original leaves show instead
    /// (FineChunkCuller does the opposite with the same distance).</summary>
    internal class ShootCuller : MonoBehaviour
    {
        internal sealed class Cell
        {
            public Bounds Bounds;
            public readonly List<Renderer> Renderers = new List<Renderer>();
            public bool Shown = true;
        }

        internal Cell[] Cells = new Cell[0];
        private float _next;

        private void LateUpdate()
        {
            if (Time.time < _next) return;
            _next = Time.time + 0.25f;
            var cam = GameCamera.instance != null ? GameCamera.instance.transform.position : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);
            bool overworld = RenderGroupSystem.IsGroupActive(RenderGroup.Overworld);
            float r = YggdrasilPlugin.ShootDrawDistance;
            float r2 = r * r;
            foreach (var c in Cells)
            {
                bool show = overworld && YggdrasilPlugin.Fancy && c.Bounds.SqrDistance(cam) <= r2;
                if (show == c.Shown) continue;
                c.Shown = show;
                foreach (var mr in c.Renderers)
                    if (mr != null) mr.enabled = show;
            }
        }
    }
}
