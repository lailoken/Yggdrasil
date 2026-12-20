using HarmonyLib;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// The Hræsvelgr cape. In the air you hover (no falling, no stamina used, stamina regenerates); hold crouch to
    /// sink slowly like the feather cape; hold jump to climb, which costs stamina. No fall damage while worn.
    /// </summary>
    internal static class Glide
    {
        internal const string CapeName = "CapeHraesvelgr", CapeEffect = "SE_HraesvelgrCape";
        private const float SinkSpeed = 5f, ClimbSpeed = 7f, ClimbStaminaPerSecond = 10f;
        // Hræsvelgr's power (when active): the same flight with no stamina cost and a faster climb, plus a gust
        // that lifts you when you jump; with the cape on as well, faster still.
        private const float PowerClimb = 10f, PowerAndCapeClimb = 14f, JumpGust = 14f, PowerAndCapeGust = 20f;
        private static int _effectHash, _powerHash;
        private static bool _wasGrounded;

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
                if (!(Wearing(__instance) || PowerActive(__instance))) return true;      // vanilla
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
                bool grounded = p.IsOnGround();
                bool wasGrounded = _wasGrounded;
                _wasGrounded = grounded;
                if (grounded || p.InWater() || p.IsAttached() || p.IsDead() || p.InDebugFlyMode()) return;
                bool cape = Wearing(p), power = PowerActive(p);
                if (!cape && !power) return;

                bool typing = Console.IsVisible() || (Chat.instance != null && Chat.instance.HasFocus());
                bool climb = !typing && (ZInput.GetButton("Jump") || ZInput.GetButton("JoyJump"));
                bool sink = !typing && (ZInput.GetButton("Crouch") || ZInput.GetButton("JoyCrouch"));
                var v = ___m_body.velocity;

                if (power && wasGrounded && climb) v.y = Mathf.Max(v.y, cape ? PowerAndCapeGust : JumpGust);   // the gust
                else if (climb && power) v.y = Mathf.MoveTowards(v.y, cape ? PowerAndCapeClimb : PowerClimb, 40f * dt);
                else if (climb && p.HaveStamina(ClimbStaminaPerSecond * dt))
                {
                    p.UseStamina(ClimbStaminaPerSecond * dt);
                    v.y = Mathf.MoveTowards(v.y, ClimbSpeed, 30f * dt);
                }
                else if (sink) v.y = Mathf.Max(v.y, -SinkSpeed);
                else v.y = Mathf.MoveTowards(v.y, 0f, 40f * dt);   // hover
                ___m_body.velocity = v;
                ___m_maxAirAltitude = p.transform.position.y;        // nothing to fall from
            }
        }
    }
}
