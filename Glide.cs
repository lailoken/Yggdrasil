using HarmonyLib;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// The Hræsvelgr cape. In the air you float down a little slower than with the feather cape (no stamina used, but no
    /// regeneration either); hold crouch to dive faster; hold jump to climb, which costs stamina. No fall damage while worn.
    /// Hræsvelgr's power only adds one thing: stamina keeps regenerating in the air, with any cape (or none).
    /// </summary>
    internal static class Glide
    {
        internal const string CapeName = "CapeHraesvelgr", CapeEffect = "SE_HraesvelgrCape";
        internal const float FloatSpeed = 3f, SinkSpeed = 8f, ClimbSpeed = 4f, ClimbStaminaPerSecond = 10f;
        private static int _effectHash, _powerHash;
        private static readonly AccessTools.FieldRef<Player, float> RegenTimer = AccessTools.FieldRefAccess<Player, float>("m_staminaRegenTimer");

        internal static bool PowerActive(Player p)
        {
            if (_powerHash == 0) _powerHash = Eagle.PowerName.GetStableHashCode();
            return p.GetSEMan().HaveStatusEffect(_powerHash);
        }

        internal static bool Wearing(Player p)
        {
            if (_effectHash == 0) _effectHash = CapeEffect.GetStableHashCode();
            return p.GetSEMan().HaveStatusEffect(_effectHash);
        }

        // With the eagle's wind you can fly over the world's edge: the current only takes you when you are actually
        // in the water (swimming, or below its surface), and then pushes you out over the falls (the world ends at
        // about 10500 m) and no further.
        [HarmonyPatch(typeof(Player), "EdgeOfWorldKill")]
        private static class EdgeCurrent
        {
            private static bool Prefix(Player __instance, float dt, Rigidbody ___m_body)
            {
                if (!Wearing(__instance)) return true;                                    // vanilla
                if (__instance.IsDead() || ___m_body == null) return false;
                var pos = __instance.transform.position;
                float d = Utils.DistanceXZ(Vector3.zero, pos);
                if (d > 10420f && d < 10530f && (__instance.IsSwimming() || pos.y < ZoneSystem.instance.m_waterLevel - 0.5f))
                    ___m_body.MovePosition(___m_body.position + Vector3.Normalize(new Vector3(pos.x, 0f, pos.z)) * Utils.LerpStep(10420f, 10500f, d) * 10f * dt);
                return false;
            }
        }

        [HarmonyPatch(typeof(Character), "UpdateMotion")]
        private static class Motion
        {
            private static void Postfix(Character __instance, float dt, Rigidbody ___m_body, ref float ___m_maxAirAltitude)
            {
                if (!(__instance is Player p) || p != Player.m_localPlayer || ___m_body == null) return;
                if (p.IsOnGround() || p.InWater() || p.IsAttached() || p.IsDead() || p.InDebugFlyMode()) return;

                // Hræsvelgr's power: stamina keeps regenerating in the air, even while using it (running while falling
                // with any cape, climbing with this one). Without it, the Hræsvelgr cape stops regeneration in the air.
                bool power = PowerActive(p);
                if (power) RegenTimer(p) = 0f;
                if (!Wearing(p)) return;
                if (!power) RegenTimer(p) = Mathf.Max(RegenTimer(p), 0.5f);
                bool typing = Console.IsVisible() || (Chat.instance != null && Chat.instance.HasFocus());
                bool climb = !typing && (ZInput.GetButton("Jump") || ZInput.GetButton("JoyJump"));
                bool sink = !typing && (ZInput.GetButton("Crouch") || ZInput.GetButton("JoyCrouch"));
                var v = ___m_body.velocity;

                if (climb && p.HaveStamina(ClimbStaminaPerSecond * dt))
                {
                    p.UseStamina(ClimbStaminaPerSecond * dt);
                    v.y = Mathf.MoveTowards(v.y, ClimbSpeed, 30f * dt);
                }
                else if (sink) v.y = Mathf.MoveTowards(v.y, -SinkSpeed, 30f * dt);   // dive
                else v.y = Mathf.MoveTowards(v.y, -FloatSpeed, 30f * dt);   // float down, a bit slower than the feather cape
                ___m_body.velocity = v;
                ___m_maxAirAltitude = p.transform.position.y;        // nothing to fall from
            }
        }
    }
}
