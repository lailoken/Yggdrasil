using System.Linq;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// Moves the world tree west from its vanilla spot (where its real trunk stands outside the world) just until
    /// the trunk first touches dry land: so the westmost part of its base rests on this world's first shore and
    /// can be climbed from there, without covering whole continents. Same seed, same place, on every client.
    /// </summary>
    internal static class Placement
    {
        private const float Step = 50f, MaxShift = 15000f, Overlap = 40f;

        internal sealed class Result
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public Matrix4x4 FromVanilla; // vanilla world position -> moved world position
            public Vector3 Shore;         // where the trunk touches the land
            public string Summary;
        }

        /// <param name="worldVerts">bark vertices in vanilla world space</param>
        internal static Result Find(Vector3[] worldVerts, int[] bark, Vector3 vanillaPos, Quaternion vanillaRot)
        {
            var wg = WorldGenerator.instance;
            if (wg == null) return null;
            float water = ZoneSystem.instance != null ? ZoneSystem.instance.m_waterLevel : 30f;
            // The lower trunk: the only part that can reach the ground.
            var low = bark.Distinct().Select(i => worldVerts[i]).Where(p => p.y < 1500f).ToArray();

            for (float shift = 0f; shift <= MaxShift; shift += Step)
            {
                foreach (var p in low)
                {
                    var q = new Vector3(p.x - shift, p.y, p.z);
                    if (new Vector2(q.x, q.z).magnitude > 10300f) continue;
                    float h = wg.GetHeight(q.x, q.z);
                    if (h > water + 1f && q.y < h + 2f)
                    {
                        float total = shift + Overlap; // a little further, so it really rests on the land
                        var m = Matrix4x4.Translate(new Vector3(-total, 0f, 0f));
                        var r = new Result
                        {
                            FromVanilla = m,
                            Position = m.MultiplyPoint3x4(vanillaPos),
                            Rotation = vanillaRot,
                            Shore = new Vector3(q.x - Overlap, wg.GetHeight(q.x - Overlap, q.z), q.z),
                            Summary = $"Placement: tree moved {total:F0} m west; its trunk first touches land at x {q.x - Overlap:F0} z {q.z:F0}. Foot of the trunk: ygg_tp base",
                        };
                        YggdrasilPlugin.Log.LogInfo(r.Summary);
                        return r;
                    }
                }
            }
            var none = new Result
            {
                FromVanilla = Matrix4x4.identity, Position = vanillaPos, Rotation = vanillaRot, Shore = Vector3.zero,
                Summary = $"Placement: no land within {MaxShift:F0} m west of the trunk; tree left where it is",
            };
            YggdrasilPlugin.Log.LogInfo(none.Summary);
            return none;
        }
    }
}
