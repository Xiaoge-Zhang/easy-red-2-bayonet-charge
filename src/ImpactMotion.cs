using System;
using UnityEngine;
using UnityEngine.Rendering;
using CameraEvent = Il2CppSystem.Action<UnityEngine.Rendering.ScriptableRenderContext, UnityEngine.Camera>;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        private static CharacterController stepController;
        private static Vector3 stepDirection, stepOrigin;
        private static float stepLength, stepRequested;

        // Keep the last running direction even if the player looks around
        // during the turn. Leave room for the rifle on a very close hit.
        private static void PlanFinalStep(Vector3 contact)
        {
            stepController = null;
            try
            {
                var motor = owner.m_controller;
                if (!motor || !motor.enabled || !motor.transform.IsChildOf(owner.transform))
                {
                    Plugin.Info("Final step skipped, no active player collision controller.");
                    return;
                }
                var forward = owner.transform.forward;
                stepDirection = new Vector3(forward.x, 0f, forward.z).normalized;
                float gap = Vector3.Dot(contact, stepDirection);
                if (!float.IsFinite(gap) || gap <= .92f)
                {
                    Plugin.Info($"Final step skipped, close contact at {gap:F3}m.");
                    return;
                }
                float budget = execution.Stance == SoldierPose.Idle ? .22f :
                    execution.Stance == SoldierPose.Crouch ? .15f : .10f;
                stepLength = Math.Min(budget, gap - .92f);
                stepOrigin = owner.transform.position;
                stepRequested = 0f;
                stepController = motor;
            }
            catch (Exception e) { Plugin.Info("Final step unavailable. " + e.Message); }
        }

        // Run once per controller update before ordinary gravity and movement.
        // Request differences in cumulative distance so a low frame rate or a
        // collision cannot bank travel to be discharged later. ER2 still owns
        // vertical motion. The tip sweep has already stopped at the first hit.
        private static void AdvanceFinalStep()
        {
            if (!stepController) return;
            try
            {
                var motor = stepController;
                float t = execution.Age;
                float strike = execution.StrikeAt;
                var along = Vector3.Dot(owner.transform.position - stepOrigin, stepDirection);
                string end = null;
                if (!Planted || motor != owner.m_controller || !motor.enabled || !Grounded(owner) || owner.IsJumping() ||
                    !float.IsFinite(along) || along < -.05f || along > stepLength + .05f ||
                    !float.IsFinite(t) || Time.deltaTime > .10f)
                    end = "interrupted";
                else
                {
                    // Catch the runner's weight, then drive the last part of
                    // the step with the hands. Brake exactly at the strike.
                    float brake = 1f - Math.Clamp(t / .15f, 0f, 1f);
                    // Reserve half the standing step for the final 150 ms.
                    // Keep the more gradual approach to low targets.
                    bool standing = execution.Stance == SoldierPose.Idle;
                    float drive = Math.Clamp(1f + (t - strike) / (standing ? .15f : .18f), 0f, 1f);
                    float desired = stepLength * ((standing ? .40f : .52f) * (1f - brake * brake * brake) +
                        (standing ? .10f : .14f) * Math.Clamp(t / strike, 0f, 1f) +
                        (standing ? .50f : .34f) * drive * drive);
                    float request = Math.Clamp(desired - Math.Max(stepRequested, along), 0f, .075f);
                    stepRequested = desired;
                    if (request > .00001f)
                    {
                        var flags = motor.Move(stepDirection * request);
                        if (stepController != motor || execution == null) return;
                        if ((flags & CollisionFlags.Sides) != 0) end = "obstructed";
                    }
                    if (end == null && t >= strike - .00001f) end = "impact";
                }
                if (end == null) return;
                stepController = null;
                float moved = Vector3.Dot(owner.transform.position - stepOrigin, stepDirection);
                Plugin.Info($"Final step {end}, forward={moved:F3}m, planned={stepLength:F3}m.");
            }
            catch (Exception e)
            {
                stepController = null;
                Plugin.Info("Final step stopped. " + e.Message);
            }
        }

        // Share one main-camera pass for the detached FPS gun and the short
        // impact nod. Only the gun follows the approach and withdrawal.
        private const float DipPeak = .060f, DipDuration = .215f, DipDegrees = 1.25f;
        private static CameraEvent dipBegin, dipEnd;
        private static Camera dipCamera;
        private static Transform dipped, dipParent;
        private static Quaternion dipBefore, dipApplied;
        private static float dipSeen;
        private static bool dipListening;

        private static void StartImpactDip()
        {
            try
            {
                var lens = ResourcesManager.mainCamera;
                if (dipListening) return;
                if (!lens || lens.transform == owner.transform)
                {
                    Plugin.Info("FPS dip skipped, no independent main camera.");
                    return;
                }
                dipBegin ??= (Action<ScriptableRenderContext, Camera>)RenderImpactDip;
                dipEnd ??= (Action<ScriptableRenderContext, Camera>)FinishImpactRender;
                RenderPipelineManager.endCameraRendering += dipEnd;
                try { RenderPipelineManager.beginCameraRendering += dipBegin; }
                catch { RenderPipelineManager.endCameraRendering -= dipEnd; throw; }
                dipListening = true;
                dipSeen = 0f;
                dipCamera = lens;
            }
            catch (Exception e) { Plugin.Info("FPS dip unavailable. " + e.Message); }
        }

        private static void RenderImpactDip(ScriptableRenderContext _, Camera lens)
        {
            try
            {
                if (!dipListening || !lens || lens != dipCamera || dipped || gunEdit.Moved || !Plugin.Ready ||
                    lens != ResourcesManager.mainCamera || !withdrawalFirst || execution == null ||
                    !execution.HasAimPoint || !owner || !owner.IsFPSPlayer() || !CanWithdraw() ||
                    Pause.IsPaused() || Time.timeScale <= 0f || BlockedUI()) return;
                float t = execution.FromStrike;
                var node = lens.transform;
                if (!node || node == owner.transform || owner.transform.IsChildOf(node)) return;
                RenderFpsWeapon(node, t);
                if (!execution.ReleasedAtStrike || !(t > 0 && t < DipDuration)) return;
                float angle = DipDegrees * (t < DipPeak ? SmoothRamp(t / DipPeak) :
                    1f - SmoothRamp((t - DipPeak) / (DipDuration - DipPeak)));
                dipBefore = node.localRotation;
                dipApplied = dipBefore * Quaternion.AngleAxis(angle, Vector3.right);
                dipParent = node.parent;
                dipped = node;
                node.localRotation = dipApplied;
                dipSeen = Math.Max(dipSeen, angle);
            }
            catch (Exception e) { StopImpactDip(); Plugin.Info("FPS finisher render skipped. " + e.Message); }
        }

        private static void FinishImpactRender(ScriptableRenderContext _, Camera lens)
        {
            if (lens != dipCamera) return;
            try { CheckGunAtRenderEnd(lens); }
            catch (Exception e) { Plugin.Info("FPS render end measurement skipped. " + e.Message); }
            finally { RestoreImpactDip(); }
        }

        // Also called before the next input pass in case a render was skipped.
        // Never undo a newer camera pose written by the game or another mod.
        private static void RestoreImpactDip()
        {
            RestoreFpsGun();
            if (ReferenceEquals(dipped, null)) return;
            var node = dipped;
            dipped = null;
            try
            {
                if (!node || node.parent != dipParent) return;
                var current = node.localRotation;
                if ((current * Vector3.forward - dipApplied * Vector3.forward).sqrMagnitude < 1e-9f &&
                    (current * Vector3.up - dipApplied * Vector3.up).sqrMagnitude < 1e-9f)
                    node.localRotation = dipBefore;
            }
            catch (Exception e) { Plugin.Info("FPS dip restore skipped. " + e.Message); }
            finally { dipParent = null; }
        }

        private static void StopImpactDip()
        {
            RestoreImpactDip();
            if (!dipListening) return;
            dipListening = false;
            dipCamera = null;
            try { RenderPipelineManager.beginCameraRendering -= dipBegin; }
            catch (Exception e) { Plugin.Info("FPS dip start detach failed. " + e.Message); }
            try { RenderPipelineManager.endCameraRendering -= dipEnd; }
            catch (Exception e) { Plugin.Info("FPS dip end detach failed. " + e.Message); }
            Plugin.Info($"FPS impact dip rendered peak={dipSeen:F2} deg.");
        }
    }
}
