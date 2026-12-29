using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        private static int skippedSprintCosts;
        private static float windedStartedAt;
        private static bool staminaWarning;

        // ER2 2.1.2 Soldier.FixedUpdate charges 10 for a sprint, 18 for
        // holding breath. Jump charges 50. Leave all other costs alone.
        private const int SprintCost = 10;

        internal static bool AllowStaminaCost(Soldier __instance, int __0)
        {
            if (!Plugin.Ready || __0 != SprintCost || suspended) return true;
            // Contact can be detected after the final sprinting Move. Physics
            // can still see that step before the next controller Update.
            if (!state.Active && !(state.Weak && state.Seconds == 0f)) return true;
            try
            {
                // This happens outside PlayerController.Update, so the normal
                // InFrame check is inappropriate. Verify live ownership again.
                if (!__instance || __instance != owner || !Time.inFixedTimeStep ||
                    !__instance.isSprinting || Time.time <= __instance.slowDownMovement_time ||
                    !controller || controller != PlayerController.currentController ||
                    owner != Soldier.CurrentControlledSoldierOrNull() || !OnFoot(owner) ||
                    Time.timeScale <= 0f || Pause.IsPaused() || !Solo(out int id) || id != battleId)
                    return true;
                ++skippedSprintCosts;
                return false;
            }
            catch (Exception e)
            {
                if (!staminaWarning) Plugin.Info("Native stamina cost retained. " + e.Message);
                staminaWarning = true;
                return true;
            }
        }

        private static string StaminaStatus()
        {
            try
            {
                if (owner) return $"Stamina={owner.staminaCount:0.##}, tired={owner.IsOutOfStamina()}.";
            }
            catch (Exception) { /* The soldier may already have despawned. */ }
            return "Stamina unavailable.";
        }

        private static void LogWindedEnd(string reason, bool completed)
        {
            // The timer advances with simulated play. The second clock includes
            // time spent paused, so it can differ from the configured delay.
            float real = Time.unscaledTime - windedStartedAt;
            Plugin.Info($"Winded ended ({reason}) after {state.Seconds:F3}s. Target={state.RestSeconds:F3}s, " +
                $"real time including pauses={real:F3}s, completed={completed}, sprint costs skipped={skippedSprintCosts}. " +
                StaminaStatus());
        }
    }
}
