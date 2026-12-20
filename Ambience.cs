using HarmonyLib;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// Up in the tree there are no biome sounds: no random one-shots (swamp, Mistlands, birds) and no
    /// weather/biome ambient loop. Only the wind is left, and each in-game day is either windy or quiet.
    /// </summary>
    internal static class Ambience
    {
        private static float _wind = -1f;

        internal static bool High()
        {
            float h = YggdrasilPlugin.AboveClouds;
            var p = Player.m_localPlayer;
            if (p != null) return p.transform.position.y > h;
            var cam = Utils.GetMainCamera();
            return cam != null && cam.transform.position.y > h;
        }

        /// <summary>Today's wind, the same for everyone in the world: windy (0.55-0.85) or quiet (0.08-0.2).</summary>
        private static float TodaysWind()
        {
            int day = EnvMan.instance != null ? EnvMan.instance.GetDay() : 0;
            int seed = WorldGenerator.instance != null ? WorldGenerator.instance.GetSeed() : 0;
            var rng = new System.Random(unchecked(day * 73856093 ^ seed));
            bool windy = rng.NextDouble() < YggdrasilPlugin.WindyDayChance.Value;
            float x = (float)rng.NextDouble();
            return windy ? Mathf.Lerp(0.55f, 0.85f, x) : Mathf.Lerp(0.08f, 0.2f, x);
        }

        [HarmonyPatch(typeof(AudioMan), "UpdateRandomAmbient")]
        private static class NoRandomAmbient
        {
            private static bool Prefix() => !High();
        }

        [HarmonyPatch(typeof(AudioMan), nameof(AudioMan.QueueAmbientLoop))]
        private static class NoAmbientLoop
        {
            private static bool Prefix(AudioMan __instance)
            {
                if (!High()) return true;
                __instance.StopAmbientLoop();
                return false;
            }
        }

        [HarmonyPatch(typeof(AudioMan), "UpdateWindAmbience")]
        private static class OwnWind
        {
            private static bool Prefix(AudioMan __instance, float dt, AudioSource ___m_windLoopSource)
            {
                if (!High() || ___m_windLoopSource == null || EnvMan.instance == null)
                {
                    _wind = -1f;
                    return true;
                }
                float target = TodaysWind();
                if (_wind < 0f) _wind = EnvMan.instance.GetWindIntensity();
                _wind = Mathf.MoveTowards(_wind, target, 0.05f * dt); // ease into the new day's wind
                float w = Mathf.Pow(_wind, __instance.m_windIntensityPower);
                w += w * Mathf.Sin(Time.time) * Mathf.Sin(Time.time * 1.54323f) * Mathf.Sin(Time.time * 2.31237f) * __instance.m_windVariation;
                ___m_windLoopSource.volume = Mathf.Lerp(__instance.m_windMinVol, __instance.m_windMaxVol, w);
                ___m_windLoopSource.pitch = Mathf.Lerp(__instance.m_windMinPitch, __instance.m_windMaxPitch, w);
                return false;
            }
        }
    }
}
