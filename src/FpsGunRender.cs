using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        // ER2 can position the held gun separately from the FPS arms. Keep
        // its initial rigid relationship to the joint without reparenting it.
        private sealed class FpsGunBinding
        {
            internal readonly Transform Gun, Parent, Muzzle, Support;
            private readonly Vector3 offset;
            private readonly Quaternion angle;
            internal Vector3 Point;
            internal Quaternion Rotation;
            internal int Frame = -1;
            internal bool EndReported;

            internal FpsGunBinding(Transform anchor, Transform gun, Transform muzzle, Transform support)
            {
                Gun = gun;
                Parent = gun.parent;
                Muzzle = muzzle;
                Support = support;
                var inverse = Quaternion.Inverse(anchor.rotation);
                offset = inverse * (gun.position - anchor.position);
                angle = inverse * gun.rotation;
            }

            // Capture the pose while both arms and the anchor agree. The
            // native animation can still move the gun or camera before draw.
            internal void Stage(Transform anchor, Transform eye)
            {
                var inverse = Quaternion.Inverse(eye.rotation);
                Point = inverse * (anchor.position + anchor.rotation * offset - eye.position);
                Rotation = inverse * (anchor.rotation * angle);
                if (Frame < 0) StartImpactDip();
                Frame = Time.frameCount;
            }
        }

        private static StrokeEdit gunEdit;

        private static void DrawFpsGun(StandingRig rig, Transform eye, float elapsed)
        {
            var pose = rig.Weapon;
            var node = pose.Gun;
            if (pose.Frame != Time.frameCount || strokeCount == 0 || !node ||
                !withdrawalManager || owner.GetFPSGunManager() != withdrawalManager ||
                node != withdrawalGun.transform || node.parent != pose.Parent ||
                !pose.Muzzle || pose.Muzzle != withdrawalGun.firePos || !pose.Muzzle.IsChildOf(node) ||
                !pose.Support || pose.Support != withdrawalGun.leftHandHoldPosition || !pose.Support.IsChildOf(node) ||
                !rig.Valid(rig.Chest, true) || node.IsChildOf(rig.Anchor) || rig.Chest.IsChildOf(node) ||
                eye.IsChildOf(node) || owner.transform.IsChildOf(node)) return;

            // Reach full alignment before the fast drive. Follow the hands
            // through the stop and fade back to the native withdrawal.
            float weight = SmoothRamp((elapsed + StabOffset) / (StabOffset - .13f)) *
                (1f - SmoothRamp((elapsed - BladeStop) / (SettleEnd - BladeStop)));
            var goal = eye.position + eye.rotation * pose.Point;
            var angle = eye.rotation * pose.Rotation;
            var delta = goal - node.position;
            float turn = Quaternion.Angle(node.rotation, angle);
            if (!(weight > 0f && delta.sqrMagnitude < 1f && turn < 85f) ||
                !float.IsFinite((angle * Vector3.forward).sqrMagnitude)) return;

            gunEdit = new StrokeEdit { Node = node, Parent = pose.Parent,
                Start = node.localPosition, Before = node.localRotation };
            node.rotation = Quaternion.Lerp(node.rotation, angle, weight);
            gunEdit.After = node.localRotation;
            gunEdit.Rotated = true;
            node.position = node.position + delta * weight;
            gunEdit.End = node.localPosition;
            gunEdit.Moved = true;
        }

        // A second animation pass could replace the gun after our begin
        // callback. Check it before undoing anything, once at full extension.
        private static void CheckGunAtRenderEnd(Camera lens)
        {
            var pose = standingRig?.Weapon;
            if (!gunEdit.Moved || pose == null || pose.EndReported || !standingRig.Peak ||
                !lens || !pose.Muzzle || execution == null || execution.FromStrike > BladeStop) return;
            pose.EndReported = true;
            var eye = lens.transform;
            var right = eye.rotation * Vector3.right;
            float lateral = Vector3.Dot(EstimatedTip(pose.Muzzle) - eye.position, right);
            var top = pose.Muzzle.rotation * Vector3.up;
            float tilt = MathF.Atan2(Vector3.Dot(top, right), Vector3.Dot(top, eye.rotation * Vector3.up)) *
                (180f / MathF.PI);
            Plugin.Info($"FPS render end impact, camera={eye.name}, estimated tip lateral={lateral:F3}m, " +
                $"muzzle up tilt={tilt:F2} deg.");
        }

        // A detached gun can be a scene root. Restore only our own writes,
        // including if a camera pass ended early or the controller went away.
        private static void RestoreFpsGun()
        {
            if (ReferenceEquals(gunEdit.Node, null)) return;
            var edit = gunEdit;
            gunEdit = default;
            try
            {
                var node = edit.Node;
                if (!node || node.parent != edit.Parent) return;
                if (edit.Moved && (node.localPosition - edit.End).sqrMagnitude < 1e-9f)
                    node.localPosition = edit.Start;
                var now = node.localRotation;
                if (edit.Rotated &&
                    (now * Vector3.forward - edit.After * Vector3.forward).sqrMagnitude < 1e-8f &&
                    (now * Vector3.up - edit.After * Vector3.up).sqrMagnitude < 1e-8f)
                    node.localRotation = edit.Before;
            }
            catch (Exception e) { Plugin.Info("FPS weapon restore skipped. " + e.Message); }
        }
    }
}
