using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        private static Transform FpsWeaponSlot(Transform chest)
        {
            var standard = withdrawalManager.WeaponJNT;
            var generic = withdrawalManager.WeaponJNT_generic;
            var gun = withdrawalGun.transform;
            bool standardInRig = standard && (standard.parent == chest ||
                (generic && generic.IsChildOf(chest) && standard.IsChildOf(generic)));
            if (standardInRig && gun && gun.IsChildOf(standard)) return standard;
            if (generic && generic.IsChildOf(chest) && gun && gun.IsChildOf(generic)) return generic;
            bool useGeneric = true;
            try { useGeneric = withdrawalGun.UseGenericFPSJoint(); }
            catch (Exception) { /* Retain the verified generic rig on older guns. */ }
            if (standardInRig && (!useGeneric || !generic || !generic.IsChildOf(chest))) return standard;
            return generic;
        }

        // Sample the gun-to-slot relationship once, before any arm correction.
        // A separate world gun is useful only when its supporting grip agrees
        // with the local hands. Cache the rigid offset here so a late native
        // weapon update cannot steer the next frame's solve.
        private static void ReadFpsBore(StandingRig rig, Transform eye, Vector3 native,
            ref Vector3 marker, ref Vector3 axis)
        {
            if (rig.BoreSource == null)
            {
                var slot = rig.Slot;
                var gun = withdrawalGun.transform;
                var muzzle = withdrawalGun.firePos;
                var support = withdrawalGun.leftHandHoldPosition;
                bool matched = gun && muzzle && support && muzzle.IsChildOf(gun) && support.IsChildOf(gun) &&
                    (support.position - rig.Left.Hand.position).sqrMagnitude < .0225f &&
                    (muzzle.position - native).sqrMagnitude < 2.25f &&
                    Vector3.Dot(muzzle.position - native, eye.forward) > .18f &&
                    Vector3.Dot(muzzle.forward, eye.forward) > .8f;
                var sample = matched ? muzzle : slot;
                var longitudinal = sample.forward;
                // Some imported weapon joints point along a different local
                // axis. Pick an axis once, only if it clearly faces the view.
                if (!matched && Vector3.Dot(longitudinal, eye.forward) < .8f)
                {
                    var yawAxis = slot.rotation * Vector3.right;
                    var pitchAxis = slot.rotation * Vector3.up;
                    if (MathF.Abs(Vector3.Dot(yawAxis, eye.forward)) > .91f) longitudinal = yawAxis;
                    else if (MathF.Abs(Vector3.Dot(pitchAxis, eye.forward)) > .91f) longitudinal = pitchAxis;
                    if (Vector3.Dot(longitudinal, eye.forward) < 0f) longitudinal = -longitudinal;
                }
                bool usable = Vector3.Dot(longitudinal, eye.forward) > .8f &&
                    float.IsFinite((sample.position - native).sqrMagnitude) &&
                    MathF.Abs(Vector3.Dot(sample.position - native, eye.rotation * Vector3.right)) < .45f;
                rig.BoreSource = usable ? (matched ? "grip-matched muzzle" : "FPS joint") : "anchor estimate";
                if (usable)
                {
                    rig.BoreFrame = matched ? rig.Anchor : slot;
                    var inverse = Quaternion.Inverse(rig.BoreFrame.rotation);
                    rig.BorePointLocal = inverse * (sample.position - rig.BoreFrame.position);
                    rig.BoreAxisLocal = inverse * longitudinal;
                    if (matched && !gun.IsChildOf(rig.Anchor) && !rig.Chest.IsChildOf(gun) &&
                        !eye.IsChildOf(gun) && !owner.transform.IsChildOf(gun))
                        rig.Weapon = new FpsGunBinding(rig.Anchor, gun, muzzle, support);
                }
                Plugin.Info($"FPS thrust source={rig.BoreSource}, slot={slot.name}, anchor={rig.Anchor.name}, " +
                    $"muzzle parent={(muzzle && muzzle.parent ? muzzle.parent.name : "none")}, " +
                    $"separate weapon={rig.Weapon != null}.");
            }
            if (!rig.BoreFrame) return;
            marker = rig.BoreFrame.position + rig.BoreFrame.rotation * rig.BorePointLocal;
            axis = rig.BoreFrame.rotation * rig.BoreAxisLocal;
        }

        // Settle into the lower grip before the fast extension, hold it
        // through contact and ease back into the recorded downward pull.
        private const float FpsThrustDrop = .12f;
        private static float FpsDriveWeight(float elapsed, float releaseSeconds = .18f) =>
            SmoothRamp((elapsed + StabOffset) / (StabOffset - .13f)) *
            (1f - SmoothRamp((elapsed - BladeStop) / releaseSeconds));

        // Face straight down the camera's vertical plane before the final
        // drive. Pitch still follows the chest. Correct both ends of the
        // hand path so interpolating between them cannot sweep sideways.
        internal static Quaternion CenterFpsStroke(Transform eye, float elapsed, float reach,
            Vector3 markerFromHands, Vector3 bore, ref Vector3 start, ref Vector3 center, ref Vector3 aim)
        {
            var right = eye.rotation * Vector3.right;
            var up = eye.rotation * Vector3.up;
            var forward = eye.forward;
            var flat = aim - right * Vector3.Dot(aim, right);
            if (flat.sqrMagnitude < .01f || Vector3.Dot(flat, forward) <= .02f)
                return StrokeSwing(forward, aim, reach, 60f);
            aim = flat.normalized;
            float weight = FpsDriveWeight(elapsed);
            float yaw = MathF.Atan2(Vector3.Dot(bore, right), Vector3.Dot(bore, forward)) * (180f / MathF.PI);
            var straighten = Quaternion.AngleAxis(-Math.Clamp(yaw, -30f, 30f) * weight, up);
            var swing = StrokeSwing(forward, aim, reach, 60f) * straighten;
            var line = eye.position - swing * markerFromHands;
            center += right * (Math.Clamp(Vector3.Dot(line - center, right), -.18f, .18f) * weight);
            start += right * (Math.Clamp(Vector3.Dot(line - start, right), -.18f, .18f) * weight);
            return swing;
        }

        private static void LogFpsPath(Transform eye, string phase, string source, Vector3 marker,
            Vector3 axis, Vector3 target)
        {
            var right = eye.rotation * Vector3.right;
            float yaw = MathF.Atan2(Vector3.Dot(axis, right), Vector3.Dot(axis, eye.forward)) * (180f / MathF.PI);
            Plugin.Info($"FPS path {phase}, source={source}, marker lateral={Vector3.Dot(marker - eye.position, right):F3}m, " +
                $"yaw={yaw:F2} deg, chest lateral={Vector3.Dot(target - eye.position, right):F3}m.");
        }

        // Compare apparent heights at the same distance. A positive value
        // means the estimated point of the blade appears above the chest.
        internal static float TipHeightAtChest(Transform eye, Vector3 tip, Vector3 chest)
        {
            var up = eye.rotation * Vector3.up;
            var delta = tip - eye.position;
            var target = chest - eye.position;
            float depth = Vector3.Dot(delta, eye.forward);
            float distance = Vector3.Dot(target, eye.forward);
            if (!(depth > .01f && distance > .01f)) return float.NaN;
            return Vector3.Dot(delta, up) * (distance / depth) - Vector3.Dot(target, up);
        }

        private static void RenderFpsWeapon(Transform eye, float elapsed)
        {
            var rig = standingRig;
            if (rig == null || !rig.First || strokeFallback || elapsed >= SettleEnd) return;
            bool drive = elapsed >= -.13f && elapsed < -1e-5f && !rig.DriveReported;
            bool impact = rig.Peak && elapsed >= -1e-5f && !rig.RenderReported;
            var muzzle = withdrawalGun.firePos;
            if (!muzzle || !rig.Anchor) return;
            var right = eye.rotation * Vector3.right;
            float before = drive || impact ? Vector3.Dot(EstimatedTip(muzzle) - eye.position, right) : 0f;
            if (rig.Weapon != null) DrawFpsGun(rig, eye, elapsed);
            if (!drive && !impact) return;
            if (drive) rig.DriveReported = true;
            else rig.RenderReported = true;
            try
            {
                var tip = EstimatedTip(muzzle);
                var point = tip - eye.position;
                float depth = Vector3.Dot(point, eye.forward);
                float lateral = Vector3.Dot(point, right);
                float height = Vector3.Dot(point, eye.rotation * Vector3.up);
                float yaw = MathF.Atan2(Vector3.Dot(muzzle.forward, right),
                    Vector3.Dot(muzzle.forward, eye.forward)) * (180f / MathF.PI);
                var grip = withdrawalGun.leftHandHoldPosition;
                string gap = grip && rig.Left.Hand ? $"{(grip.position - rig.Left.Hand.position).magnitude:F3}m" : "unknown";
                Plugin.Info($"FPS render muzzle under anchor={muzzle.IsChildOf(rig.Anchor)}, " +
                    $"{(drive ? "drive" : "impact")}, rigid={gunEdit.Moved}, native lateral={before:F3}m, " +
                    $"estimated tip lateral={lateral:F3}m, height relative to eye={height:F3}m, " +
                    $"projected tip above chest={TipHeightAtChest(eye, tip, execution.Chest):F3}m, " +
                    $"depth={depth:F3}m, yaw={yaw:F2} deg, grip gap={gap}.");
            }
            catch (Exception e) { Plugin.Info("FPS render measurement skipped. " + e.Message); }
        }
    }
}
