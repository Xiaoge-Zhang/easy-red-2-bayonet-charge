using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        // A visual correction for one frame on the active player's rig. The
        // joint is put back before the next input update or on any early exit.
        private static Transform aimJoint, aimParent;
        private static Transform bendJoint, bendParent;
        private static Quaternion beforeAngle, appliedAngle;
        private static Quaternion beforeBend, appliedBend;
        private static Vector3 beforePoint, appliedPoint;
        private static bool aimedAngle, aimedPoint, aimReported, approachReported;
        private static float thrustReach;

        // Accelerate into a firm stop, without easing to rest short of the target.
        private static float Drive(float elapsed)
        {
            float x = Math.Clamp(1f + elapsed / FpsApproach, 0f, 1f);
            // Most of the travel comes in the last 150 ms before the blade stops.
            return .5f * (x * x * (2f - x) + SmoothRamp((x - .45f) / .48f));
        }

        internal static void AimFirstPerson(FPSGunManager __instance)
        {
            if (execution == null || !withdrawalFirst || waitingForView || !__instance ||
                withdrawalManager != __instance || withdrawalLayer == null) return;
            try
            {
                if (__instance.unit != owner || __instance.activeOverrides == null ||
                    !__instance.activeOverrides.Contains(withdrawalLayer)) return;
                var joint = __instance.WeaponJNT_generic;
                if (!joint) joint = __instance.WeaponJNT;
                for (int n = 0; joint && n < 7; ++n, joint = joint.parent)
                    if (joint.name == "CenterSpine2_BJ")
                    {
                        AimAtChest(joint, __instance.FPSCamBone, true);
                        return;
                    }
                AimUnavailable("no FPS hands pivot");
            }
            catch (Exception e) { RestoreFinisherAim(); AimUnavailable(e.Message); }
        }

        internal static void AimThirdPerson(Soldier __instance)
        {
            if (execution == null || withdrawalFirst || waitingForView || owner != __instance ||
                !withdrawalAnimator) return;
            try
            {
                if (!HasWithdrawalRig() || (!OwnsWithdrawalState(true) && !StandingReturn())) return;
                var joint = __instance.spineRotPos;
                if (!joint || joint.name != "CenterSpine1_BJ" ||
                    !__instance.leftArm || !__instance.leftArm.IsChildOf(joint) ||
                    !__instance.rightArm || !__instance.rightArm.IsChildOf(joint) ||
                    !__instance.handHeldItemPos || !__instance.handHeldItemPos.IsChildOf(joint))
                { AimUnavailable("no common TPS spine"); return; }
                // Use the common shoulder joint to steer the barrel and the
                // lower spine to advance the shoulders. Feet and hips stay put.
                var lower = joint.parent;
                if (lower && lower.name == "CenterSpine_BJ")
                {
                    var upper = __instance.leftArm.parent;
                    for (int i = 0; upper && upper != joint && i < 5; ++i, upper = upper.parent)
                    {
                        if (upper.name != "CenterSpine2_BJ" || !upper.IsChildOf(joint) ||
                            !__instance.rightArm.IsChildOf(upper) || !__instance.handHeldItemPos.IsChildOf(upper))
                            continue;
                        AimAtChest(upper, __instance.cameraPosition, false, lower);
                        return;
                    }
                }
                // On another rig preserve the previously tested aim-only path.
                AimAtChest(joint, __instance.cameraPosition, false);
            }
            catch (Exception e) { RestoreFinisherAim(); AimUnavailable(e.Message); }
        }

        private static void AimUnavailable(string reason)
        {
            if (aimReported) return;
            aimReported = true;
            Plugin.Info("Finisher uses stock alignment. " + reason);
        }

        private static Vector3 EstimatedTip(Transform muzzle) =>
            muzzle.position + muzzle.forward * .28f - (muzzle.rotation * Vector3.up) * .04f;

        // Keep the low-target and missing-arm fallback separate from the
        // two-handed standing stroke.
        private static Vector3 FpsAimOffset(Transform eye, Vector3 start, Vector3 target)
        {
            if (!eye) return Vector3.zero;
            var right = eye.rotation * Vector3.right;
            float lateral = Vector3.Dot(target - eye.position, right);
            float depth = Vector3.Dot(target - start, eye.forward);
            if (!float.IsFinite(lateral + depth) || depth < .08f) return Vector3.zero;
            float shift = Math.Clamp(-.40f * lateral, 0f, Math.Min(.11f, .11f * depth));
            return right * shift;
        }

        private static void AimAtChest(Transform joint, Transform cameraBone, bool first, Transform lower = null)
        {
            if (!Plugin.Ready || !execution.HasAimPoint || !CanWithdraw() ||
                first != owner.IsFPSPlayer() || Pause.IsPaused() || Time.timeScale <= 0) return;
            float elapsed = execution.FromStrike;
            if (elapsed < -FpsApproach || elapsed >= SettleEnd) return;
            var camera = ResourcesManager.mainCamera;
            var root = lower ? lower : joint;
            if (!root.parent || root == owner.transform || !cameraBone || cameraBone.IsChildOf(root) ||
                (camera && camera.transform.IsChildOf(root)))
            { AimUnavailable("camera or unverified hierarchy"); return; }
            RestoreFinisherAim();

            var target = execution.Chest;
            var pivot = joint.position;
            var goal = target - pivot;
            var weapon = withdrawalGun.firePos;
            // The native muzzle is the closest common marker on bayonet rifles,
            // shotguns and LMGs. No rendered bone is used for damage detection.
            bool muzzle = weapon && weapon.IsChildOf(joint);
            var direction = first && camera ? camera.transform.forward : owner.transform.forward;
            var from = direction * 1.25f;
            if (muzzle)
            {
                from = EstimatedTip(weapon) - pivot;
                if (from.sqrMagnitude < .09f || from.sqrMagnitude > 5f || Vector3.Dot(from, direction) < .08f)
                { muzzle = false; from = direction * 1.25f; }
            }
            if (!float.IsFinite(goal.sqrMagnitude + from.sqrMagnitude) ||
                goal.sqrMagnitude < .04f || goal.sqrMagnitude > 10f || Vector3.Dot(goal, direction) < .04f)
            { AimUnavailable("chest out of reach"); return; }

            if (execution.Stance == SoldierPose.Idle && execution.TurnComplete &&
                TryStandingMotion(joint, lower, first, elapsed, target, direction, muzzle ? weapon : null, camera))
                return;

            float chestDistance = goal.magnitude;
            var offset = first && !muzzle && camera ? FpsAimOffset(camera.transform, pivot, target) : Vector3.zero;
            goal += offset;
            float draw = SmoothRamp((elapsed - BladeStop) / .21f);
            float settle = SmoothRamp((elapsed - .40f) / .09f);
            float alignment = SmoothRamp((elapsed + FpsApproach) / .29f) * (1f - draw);
            float reach = Drive(elapsed) * (1f - draw);
            float extension = 0f;
            var baseRotation = joint.rotation;
            aimJoint = joint;
            aimParent = joint.parent;
            beforeAngle = joint.localRotation;
            beforePoint = joint.localPosition;
            if (lower)
            {
                var span = pivot - lower.position;
                var forward = new Vector3(goal.x, 0f, goal.z).normalized;
                if (forward.sqrMagnitude > .5f && span.y > .10f && span.sqrMagnitude < .36f)
                {
                    // Limit total forward bend when the native clip already leans.
                    float slope = MathF.Atan2(Vector3.Dot(span, forward), span.y) * (180f / MathF.PI);
                    float bend = Math.Clamp(52f - slope, 0f, 27f) * reach;
                    bendParent = lower.parent;
                    beforeBend = lower.localRotation;
                    lower.rotation = Quaternion.AngleAxis(bend, Vector3.Cross(Vector3.up, forward)) * lower.rotation;
                    appliedBend = lower.localRotation;
                    bendJoint = lower;
                    extension = Vector3.Dot(joint.position - pivot, goal.normalized);
                    goal = target - joint.position;
                }
            }
            var axis = Vector3.Cross(from.normalized, goal.normalized);
            float angle = MathF.Atan2(axis.magnitude, Vector3.Dot(from.normalized, goal.normalized)) * (180f / MathF.PI);
            float correction = Math.Min(angle, first ? 54f : 50f) * alignment;
            var swing = axis.sqrMagnitude > 1e-8f ? Quaternion.AngleAxis(correction, axis.normalized) : Quaternion.identity;
            // Counter the lower bend in world space so the tip stays on the
            // chest instead of tilting toward the ground with the shoulders.
            joint.rotation = swing * baseRotation;
            appliedAngle = joint.localRotation;
            aimedAngle = true;

            // The FPS hands and gun share this joint with no camera underneath.
            // Hold the peak for 160 ms, pull past neutral and then settle. The
            // third-person skeleton stays connected through bone rotations.
            if (first)
            {
                // Sample once. Recomputing from the advancing native animation
                // every frame would subtract the rifle's own forward travel.
                if (thrustReach == 0f)
                    thrustReach = Math.Clamp(chestDistance - from.magnitude + .25f, .28f, .48f);
                extension = thrustReach * reach - .13f * draw * (1f - settle);
                joint.position = pivot + goal.normalized * extension;
                appliedPoint = joint.localPosition;
                aimedPoint = true;
            }
            bool peak = elapsed >= -1e-5f;
            if ((!aimReported && peak) || (!approachReported && !peak && elapsed >= -.10f))
            {
                if (peak) aimReported = true;
                approachReported = true;
                string depth = muzzle ? $", estimated tip past chest={Vector3.Dot(EstimatedTip(weapon) - target, goal.normalized):F3}m" :
                    first ? $", FPS aim right={offset.magnitude:F3}m" : "";
                Plugin.Info($"Finisher alignment {execution.Stance} {(first ? "FPS" : "TPS")} " +
                    $"{(peak ? "impact" : "approach")} at {execution.Age:F3}s, " +
                    $"reference={(muzzle ? "muzzle" : "view")}, swing={correction:F1}/{angle:F1} deg, " +
                    $"reach adjustment={extension:F3}m, chest height={target.y - owner.transform.position.y:F2}m{depth}.");
            }
        }

        internal static void RestoreFinisherAim()
        {
            RestoreStrokePose();
            if (ReferenceEquals(aimJoint, null)) return;
            var joint = aimJoint;
            aimJoint = null;
            try
            {
                if (!joint || !aimParent || joint.parent != aimParent) return;
                if (aimedPoint && (joint.localPosition - appliedPoint).sqrMagnitude < 1e-9f)
                    joint.localPosition = beforePoint;
                if (aimedAngle && Quaternion.Angle(joint.localRotation, appliedAngle) < .08f)
                    joint.localRotation = beforeAngle;
            }
            catch (Exception e) { AimUnavailable("pose reset " + e.Message); }
            finally
            {
                aimParent = null;
                aimedAngle = aimedPoint = false;
                try
                {
                    if (bendJoint && bendParent && bendJoint.parent == bendParent &&
                        Quaternion.Angle(bendJoint.localRotation, appliedBend) < .08f)
                        bendJoint.localRotation = beforeBend;
                }
                catch (Exception e) { AimUnavailable("waist reset " + e.Message); }
                bendJoint = bendParent = null;
            }
        }
    }
}
