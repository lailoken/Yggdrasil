using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// Two great roots, in the tree's own bark, near where the trunk meets the first land: one from each upper
    /// side of the trunk (north and south), arching out and down and diving deep into the land. Nearly walkable
    /// (about 40° at most). Built from the moved mesh and the world generator: the same on every client.
    /// </summary>
    internal static class Roots
    {
        private const float MaxSlope = 40f;
        private const float InlandFromShore = 700f;   // where along the trunk (east of the first contact) they leave it
        private const float IntoLand = 400f;          // how far past the shore they keep going, sinking
        private const float RTop = 150f, RMid = 75f, REnd = 60f;

        internal sealed class Root
        {
            public GameObject Go;
            public MeshCollider Collider;
            public string Summary;
        }

        internal static List<Root> Build(Vector3[] wv, int[] bark, Vector3 shore, Material barkMat, float metersPerUv)
        {
            var list = new List<Root>();
            var wg = WorldGenerator.instance;
            if (wg == null || shore == Vector3.zero) return list;
            float water = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;

            // The trunk's cross-section a little east of where it first touches land.
            float x0 = shore.x + InlandFromShore;
            var ring = bark.Distinct().Select(i => wv[i]).Where(p => Mathf.Abs(p.x - x0) < 120f && p.y > water - 20f).ToList();
            if (ring.Count < 8) return list;
            var c = ring.Aggregate(Vector3.zero, (a, b) => a + b) / ring.Count;

            foreach (float side in new[] { 1f, -1f }) // +z north, -z south
            {
                // Upper side: far out to this side and well up.
                var anchor = ring.OrderByDescending(p => side * (p.z - c.z) + 0.6f * (p.y - c.y)).First();
                // Out to this side, searching a fan of directions (mostly sideways, leaning west towards the land)
                // for the nearest land the root can reach without getting too steep.
                float tan = Mathf.Tan(MaxSlope * Mathf.Deg2Rad);
                Vector3 land = Vector3.zero, dir = Vector3.zero;
                float best = float.MaxValue;
                for (float a = -70f; a <= 40f; a += 10f)                 // degrees; negative = towards the west
                {
                    var tryDir = new Vector3(Mathf.Sin(a * Mathf.Deg2Rad), 0f, side * Mathf.Cos(a * Mathf.Deg2Rad));
                    for (float d = 200f; d < Mathf.Min(best, 8000f); d += 50f)
                    {
                        var q = anchor + tryDir * d;
                        float h = wg.GetHeight(q.x, q.z);
                        if (h > water + 2f && d >= (anchor.y - h) / tan) { land = new Vector3(q.x, h, q.z); dir = tryDir; best = d; break; }
                    }
                }
                if (land == Vector3.zero)
                {
                    YggdrasilPlugin.Log.LogInfo($"Root {(side > 0 ? "north" : "south")}: no land in reach; not grown");
                    continue;
                }
                var deep = land + dir * IntoLand;
                deep.y = wg.GetHeight(deep.x, deep.z) - 250f;     // dives into the ground
                int seed = (WorldGenerator.instance != null ? WorldGenerator.instance.GetSeed() : 0) ^ (side > 0 ? 0x6e6f : 0x736f);
                var mesh = Tube(anchor, c, land, deep, metersPerUv, seed, out float steepest);
                var go = new GameObject("Yggdrasil_Root_" + (side > 0 ? "North" : "South"));
                go.layer = LayerMask.NameToLayer("static_solid");
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = barkMat;
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                var r = new Root
                {
                    Go = go, Collider = mc,
                    Summary = $"Root {(side > 0 ? "north" : "south")}: from the trunk at {YggdrasilPlugin.Where(anchor)} to land at x {land.x:F0} z {land.z:F0}, steepest {steepest:F0}°. ygg_tp {land.x:F0} {land.z:F0}",
                };
                YggdrasilPlugin.Log.LogInfo(r.Summary);
                list.Add(r);
            }
            return list;
        }

        private static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
        {
            float u = 1f - t;
            return u * u * u * a + 3f * u * u * t * b + 3f * u * t * t * c + t * t * t * d;
        }

        /// <summary>A root tube: starts buried in the trunk, arches out over the anchor, comes down to the land and
        /// carries on into the ground.</summary>
        private static Mesh Tube(Vector3 anchor, Vector3 trunkCentre, Vector3 land, Vector3 deep, float metersPerUv, int seed, out float steepest)
        {
            var outward = new Vector3(anchor.x - trunkCentre.x, 0f, anchor.z - trunkCentre.z).normalized;
            var p0 = anchor - outward * 200f;                       // start inside the trunk
            var p1 = anchor + outward * 300f + Vector3.up * 60f;    // leaves the trunk almost level, a slight arch
            var p2 = land + (anchor - land).normalized * 400f + Vector3.up * 40f;
            var p3 = land;
            // Two segments: trunk -> land (curve), land -> deep (straight, sinking).
            var pts = new List<Vector3>();
            const int n1 = 140, n2 = 20;
            for (int i = 0; i <= n1; i++) pts.Add(Bezier(p0, p1, p2, p3, (float)i / n1));
            for (int i = 1; i <= n2; i++) pts.Add(Vector3.Lerp(land, deep, (float)i / n2));
            int rings = pts.Count - 1;

            // A bit crooked: a slow, seeded wander sideways and up/down, none at the two ends.
            var rnd = new System.Random(seed);
            float ox = (float)rnd.NextDouble() * 100f, oy = (float)rnd.NextDouble() * 100f, orad = (float)rnd.NextDouble() * 100f;
            var flatDir = new Vector3(land.x - anchor.x, 0f, land.z - anchor.z).normalized;
            var sideways = Vector3.Cross(Vector3.up, flatDir);
            var wobble = new float[pts.Count];
            for (int i = 1; i < n1; i++)
            {
                float t = (float)i / n1;
                float fade = Mathf.Sin(t * Mathf.PI);                // 0 at both ends
                float sx = Mathf.PerlinNoise(ox, t * 4f) * 2f - 1f;
                float sy = Mathf.PerlinNoise(oy, t * 5f) * 2f - 1f;
                pts[i] += (sideways * (sx * 160f) + Vector3.up * (sy * 45f)) * fade;
            }
            for (int i = 0; i < pts.Count; i++)
                wobble[i] = 1f + 0.2f * (Mathf.PerlinNoise(orad, i * 0.08f) * 2f - 1f); // thicker and thinner stretches

            steepest = 0f;
            for (int i = n1 / 8; i < n1; i++)
            {
                var s = pts[i + 1] - pts[i];
                steepest = Mathf.Max(steepest, Mathf.Abs(Mathf.Atan2(s.y, new Vector2(s.x, s.z).magnitude) * Mathf.Rad2Deg));
            }

            const int sides = 32;
            float mpu = metersPerUv > 0f ? metersPerUv : 1000f;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            var t0 = (pts[1] - pts[0]).normalized;
            var normal = Vector3.Cross(t0, Vector3.up).sqrMagnitude > 1e-4f ? Vector3.Cross(t0, Vector3.up).normalized : Vector3.forward;
            float along = 0f;
            for (int i = 0; i <= rings; i++)
            {
                var tan = (pts[Mathf.Min(i + 1, rings)] - pts[Mathf.Max(i - 1, 0)]).normalized;
                normal = Vector3.ProjectOnPlane(normal, tan).normalized; // parallel transport: no twist
                var binormal = Vector3.Cross(tan, normal);
                if (i > 0) along += (pts[i] - pts[i - 1]).magnitude;
                float t = (float)i / rings;
                float r = (t < 0.15f ? Mathf.Lerp(RTop, RMid, t / 0.15f) : Mathf.Lerp(RMid, REnd, (t - 0.15f) / 0.85f)) * wobble[i];
                for (int k = 0; k <= sides; k++)
                {
                    float ang = 2f * Mathf.PI * k / sides;
                    verts.Add(pts[i] + (Mathf.Cos(ang) * normal + Mathf.Sin(ang) * binormal) * r);
                    uvs.Add(new Vector2(k / (float)sides * 2f * Mathf.PI * RMid / mpu, -along / mpu)); // texture runs so its glow flows up the root
                }
            }
            for (int i = 0; i < rings; i++)
                for (int k = 0; k < sides; k++)
                {
                    int a0 = i * (sides + 1) + k, a1 = a0 + 1, b0 = a0 + sides + 1, b1 = b0 + 1;
                    // Faces point outward: solid from outside, and anyone who slips inside can walk out.
                    tris.Add(a0); tris.Add(a1); tris.Add(b0);
                    tris.Add(a1); tris.Add(b1); tris.Add(b0);
                }
            var m = new Mesh { name = "Yggdrasil_Root", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateTangents();
            m.RecalculateBounds();
            return m;
        }
    }
}
