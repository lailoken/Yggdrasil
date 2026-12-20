using HarmonyLib;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// Melee attacks can only tilt up or down by the attack's maxYAngle, which is 0 for most monsters: their swing
    /// stays level, so a player floating above (with any cape) is swung under. When a monster's target is a player
    /// in the air, let its swing tilt towards them.
    /// </summary>
    [HarmonyPatch(typeof(Attack), "GetMeleeAttackDir")]
    internal static class AirborneTargets
    {
        private const float MaxTilt = 60f;

        private static void Prefix(Attack __instance, Humanoid ___m_character)
        {
            if (___m_character == null || ___m_character.IsPlayer()) return;
            var target = ___m_character.GetBaseAI()?.GetTargetCreature();
            if (target is Player p && !p.IsOnGround())
                __instance.m_maxYAngle = Mathf.Max(__instance.m_maxYAngle, MaxTilt);
        }
    }
}
