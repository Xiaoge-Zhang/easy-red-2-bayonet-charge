using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        // Side take, 7.85-9.20s. Horizontal midpoint of the two grips,
        // shoulder advance and vertical recovery arc, each normalized separately.
        // The reverse side and front take supply the elbow directions. These
        // are hand-keyed screen measurements, not distances in world space.
        internal readonly struct StrokeKey
        {
            internal readonly float Time, Reach, Body, Dip;
            internal StrokeKey(float time, float reach, float body, float dip)
            { Time = time; Reach = reach; Body = body; Dip = dip; }
        }

        // Keep the reference draw and recovery. Let the shoulders and hands
        // accelerate together into the last part of the running step.
        private static readonly StrokeKey[] strokeKeys =
        {
            new(-StabOffset, 0,    0,    0),
            new(-.267f,     .08f, .04f, 0),
            new(-.200f,     .24f, .16f, 0),
            new(-.133f,     .40f, .33f, 0),
            new(-.067f,     .63f, .61f, 0),
            new(0,          1,    1,    0),
            new(BladeStop,  1,    1,    0),
            new(.210f,      .93f, .98f, .09f),
            new(.265f,      .74f, .86f, .40f),
            new(.308f,      .43f, .68f, .78f),
            new(.345f,      .26f, .48f, 1),
            new(.402f,      .03f, .19f, .68f),
            new(SettleEnd,  0,    0,    0)
        };

        // Slope-limited Hermite interpolation keeps velocity continuous
        // except at the deliberate stop on contact.
        private static float StrokeSlope(float a, float b) =>
            a * b <= 0f ? 0f : 2f * a * b / (a + b);

        internal static StrokeKey SampleStroke(float time)
        {
            var keys = strokeKeys;
            if (time <= keys[0].Time) return keys[0];
            int i = 1;
            while (i < keys.Length && time > keys[i].Time) ++i;
            if (i == keys.Length) return keys[i - 1];
            var a = keys[Math.Max(0, i - 2)];
            var b = keys[i - 1];
            var c = keys[i];
            var d = keys[Math.Min(keys.Length - 1, i + 1)];
            float h = c.Time - b.Time;
            float u = (time - b.Time) / h;
            float Curve(float w, float x, float y, float z)
            {
                float m = (y - x) / h;
                float left = StrokeSlope((x - w) / Math.Max(.001f, b.Time - a.Time), m);
                // Keep accelerating to contact, then stop the weapon on that
                // frame while the shoulders continue over the planted rifle.
                float right = c.Time == 0f ? 1.16f * m : StrokeSlope(m, (z - y) / Math.Max(.001f, d.Time - c.Time));
                return x + (y - x) * SmoothRamp(u) + h * u * (1f - u) * ((1f - u) * left - u * right);
            }
            return new StrokeKey(time, Curve(a.Reach, b.Reach, c.Reach, d.Reach),
                Curve(a.Body, b.Body, c.Body, d.Body), Curve(a.Dip, b.Dip, c.Dip, d.Dip));
        }

        private sealed class StrokeArm
        {
            internal readonly Transform Collar, Upper, Elbow, Hand;
            internal StrokeArm(Transform chest, string side)
            {
                Collar = StrokeChild(chest, side + "Shoulder_BJ");
                Upper = StrokeChild(Collar, side + "Arm_BJ");
                Elbow = StrokeChild(Upper, side + "ForeArm_BJ");
                Hand = StrokeChild(Elbow, side + "Hand_BJ");
            }
            internal bool Bound(Transform chest) =>
                Collar && Upper && Elbow && Hand && Collar.parent == chest &&
                Upper.parent == Collar && Elbow.parent == Upper && Hand.parent == Elbow;
        }

        private static Transform StrokeChild(Transform parent, string name)
        {
            if (!parent) return null;
            for (int i = 0, n = Math.Min(32, parent.childCount); i < n; ++i)
            {
                var node = parent.GetChild(i);
                if (node && node.name == name) return node;
            }
            return null;
        }

        private sealed class StandingRig
        {
            internal readonly bool First;
            internal readonly Transform Chest, Anchor;
            internal readonly StrokeArm Left, Right;
            internal bool Peak, Pull;
            internal bool PathReported, DriveReported, RenderReported;
            internal FpsGunBinding Weapon;
            internal readonly Transform Slot;
            internal Transform BoreFrame;
            internal Vector3 BorePointLocal, BoreAxisLocal;
            internal string BoreSource;
            internal Vector3 PlantOffset;
            internal Quaternion PlantAngle;
            internal float MaxSlip, PlantedAt, MaxFollow;
            internal Vector3 ChestAtPlant;
            internal Vector3 DriveStart, DriveAxis;
            internal float DriveAt;

            // Start from the first rendered impact, which can be a fraction
            // of a frame late. A camera switch well into the hold must never
            // start a new pulse. Settle by the original withdrawal cue.
            internal float ShoulderFollow(float elapsed)
            {
                const float peak = .060f;
                if (!Peak || PlantedAt >= peak || elapsed >= BladeStop) return 0f;
                float age = elapsed - PlantedAt;
                float u = Math.Clamp(age / peak, 0f, 1f);
                float settle = SmoothRamp((age - peak) / (BladeStop - PlantedAt - peak));
                return .038f * u * (2f - u) * (1f - settle);
            }
            internal StandingRig(Transform chest, bool first)
            {
                First = first;
                Chest = chest;
                Left = new StrokeArm(chest, "Left");
                Right = new StrokeArm(chest, "Right");
                Anchor = first ? StrokeChild(chest, "GenericWeapon") : owner.handHeldItemPos;
                if (first)
                {
                    Slot = FpsWeaponSlot(chest);
                    // Some gun families use a sibling rather than a child of
                    // GenericWeapon. Only move the selected weapon branch.
                    if (Slot && Slot.parent == chest && Slot != Left.Collar && Slot != Right.Collar)
                        Anchor = Slot;
                }
            }
            internal bool Valid(Transform chest, bool first)
            {
                if (first != First || !Chest || Chest != chest || !Anchor ||
                    !Left.Bound(chest) || !Right.Bound(chest)) return false;
                if (!first) return Anchor == owner.handHeldItemPos && Anchor.IsChildOf(Right.Hand);
                return Anchor.parent == chest && Slot && Slot.IsChildOf(Anchor) &&
                    (Slot == withdrawalManager.WeaponJNT_generic || Slot == withdrawalManager.WeaponJNT);
            }
        }

        private static StandingRig standingRig;
        private static bool strokeFallback;

        private static void ClearStandingRig()
        {
            standingRig = null;
            strokeFallback = false;
        }

        // The native TPS state starts transitioning out during the pull.
        // Only follow it into the verified standing locomotion state.
        private static bool StandingReturn()
        {
            if (execution.Stance != SoldierPose.Idle || execution.FromStrike < BladeStop) return false;
            int walk = Animator.StringToHash(WalkState);
            int current = withdrawalAnimator.GetCurrentAnimatorStateInfo(0).fullPathHash;
            if (!withdrawalAnimator.IsInTransition(0)) return current == walk;
            return (current == walk || current == Animator.StringToHash(StabState)) &&
                withdrawalAnimator.GetNextAnimatorStateInfo(0).fullPathHash == walk;
        }

        // Every correction belongs to exactly one rendered frame. Restore in
        // reverse order, and yield individual joints rewritten by the game.
        private struct StrokeEdit
        {
            internal Transform Node, Parent;
            internal Quaternion Before, After;
            internal Vector3 Start, End;
            internal bool Moved, Rotated;
        }
        private static readonly StrokeEdit[] strokeEdits = new StrokeEdit[12];
        private static int strokeCount;

        private static void SetStrokePose(Transform node, Quaternion rotation, Vector3? point = null)
        {
            if (!float.IsFinite((rotation * Vector3.forward).sqrMagnitude) ||
                (point.HasValue && !float.IsFinite(point.Value.sqrMagnitude)))
                throw new InvalidOperationException("Invalid standing pose.");
            ref var edit = ref strokeEdits[strokeCount];
            edit = new StrokeEdit { Node = node, Parent = node.parent, Before = node.localRotation };
            ++strokeCount;
            node.rotation = rotation;
            edit.After = node.localRotation;
            edit.Rotated = true;
            if (!point.HasValue) return;
            edit.Start = node.localPosition;
            node.position = point.Value;
            edit.End = node.localPosition;
            edit.Moved = true;
        }

        private static void RestoreStrokePose()
        {
            RestoreFpsGun();
            while (strokeCount > 0)
            {
                ref var edit = ref strokeEdits[--strokeCount];
                try
                {
                    var node = edit.Node;
                    if (!node || !edit.Parent || node.parent != edit.Parent) continue;
                    if (edit.Moved && (node.localPosition - edit.End).sqrMagnitude < 1e-9f)
                        node.localPosition = edit.Start;
                    if (edit.Rotated)
                    {
                        // Compare two axes directly. acos(dot(q,q)) can report
                        // a spurious angle after several world/local conversions.
                        var now = node.localRotation;
                        if ((now * Vector3.forward - edit.After * Vector3.forward).sqrMagnitude < 1e-8f &&
                            (now * Vector3.up - edit.After * Vector3.up).sqrMagnitude < 1e-8f)
                            node.localRotation = edit.Before;
                    }
                }
                catch (Exception e) { AimUnavailable("arm reset " + e.Message); }
                finally { edit = default; }
            }
        }

        private static Quaternion StrokeSwing(Vector3 a, Vector3 b, float weight, float limit)
        {
            var axis = Vector3.Cross(a.normalized, b.normalized);
            if (axis.sqrMagnitude < 1e-10f) return Quaternion.identity;
            float angle = MathF.Atan2(axis.magnitude, Vector3.Dot(a.normalized, b.normalized)) * (180f / MathF.PI);
            return Quaternion.AngleAxis(Math.Min(limit, angle) * weight, axis.normalized);
        }

        // Solve in world space. ER2's view arms are authored along Y and
        // the body arms along +/-X. Never translate an elbow or wrist.
        private static void BendArm(StrokeArm arm, Vector3 grip, Quaternion wrist,
            Vector3 hint, float weight)
        {
            var origin = arm.Upper.position;
            var upper = arm.Elbow.position - origin;
            var fore = arm.Hand.position - arm.Elbow.position;
            var line = grip - origin;
            float d = line.magnitude;
            if (d < .035f || !float.IsFinite(d)) throw new InvalidOperationException("Wrist too close to shoulder.");
            var axis = line / d;
            float along = (upper.sqrMagnitude - fore.sqrMagnitude + d * d) / (2f * d);
            float radius = MathF.Sqrt(Math.Max(0, upper.sqrMagnitude - along * along));
            var native = upper - axis * Vector3.Dot(upper, axis);
            var pole = hint - axis * Vector3.Dot(hint, axis);
            if (pole.sqrMagnitude < .0001f) pole = native;
            if (pole.sqrMagnitude < 1e-8f) throw new InvalidOperationException("No elbow direction.");
            // Rotate in the bend plane so a change of native elbow side
            // cannot interpolate through a zero vector and pop the wrist.
            var bend = pole.normalized;
            if (native.sqrMagnitude > 1e-7f && weight < 1f)
            {
                float angle = MathF.Atan2(Vector3.Dot(axis, Vector3.Cross(native, pole)),
                    Vector3.Dot(native, pole)) * (180f / MathF.PI);
                bend = Quaternion.AngleAxis(angle * weight, axis) * native.normalized;
            }
            var desired = axis * along + bend * radius;
            SetStrokePose(arm.Upper, StrokeSwing(upper, desired, 1, 180) * arm.Upper.rotation);
            SetStrokePose(arm.Elbow, StrokeSwing(arm.Hand.position - arm.Elbow.position,
                grip - arm.Elbow.position, 1, 180) * arm.Elbow.rotation);
            SetStrokePose(arm.Hand, wrist);
            if ((arm.Hand.position - grip).sqrMagnitude > .000025f)
                throw new InvalidOperationException("Wrist outside solved grip.");
        }

        private static float ArmLength(StrokeArm arm)
        {
            float a = (arm.Upper.position - arm.Elbow.position).magnitude;
            float b = (arm.Elbow.position - arm.Hand.position).magnitude;
            if (!(a > .10f && a < .45f && b > .10f && b < .45f))
                throw new InvalidOperationException("Unexpected arm lengths.");
            return a + b;
        }

        // The two hands and rifle are one rigid group. Solve for the furthest
        // common center along the chest line. If an off-axis target would
        // overextend either arm, pull back the whole rifle, never one grip.
        private static float ReachLimit(Vector3 offset, Vector3 axis, float radius)
        {
            float depth = Vector3.Dot(offset, axis);
            return MathF.Sqrt(Math.Max(0f, radius * radius - (offset - axis * depth).sqrMagnitude)) - depth;
        }

        private static Vector3 LimitGrip(Vector3 point, Vector3 center, float length)
        {
            var offset = point - center;
            return offset.sqrMagnitude > length * length ? center + offset.normalized * length : point;
        }

        private static void AdvanceShoulders(StandingRig rig, Transform lower, StrokeKey pose,
            Vector3 forward, Vector3 right, float trim, float follow, Vector3 viewDrop)
        {
            var chest = rig.Chest;
            var baseRotation = chest.rotation;
            var span = rig.Right.Upper.position - rig.Left.Upper.position;
            float yaw = MathF.Atan2(-Vector3.Dot(span, forward), Vector3.Dot(span, right)) * (180f / MathF.PI);
            float turn = Math.Clamp(18f - yaw, -24f, 32f) * pose.Body - 6f * pose.Dip;
            var twist = Quaternion.AngleAxis(turn, Vector3.up);
            if (rig.First)
            {
                // Move the view arms only. The camera is on a separate branch.
                var advance = forward * ((.26f - trim) * pose.Body - .065f * pose.Dip + follow) - Vector3.up * (.035f * pose.Body);
                SetStrokePose(chest, twist * baseRotation, chest.position + advance - viewDrop);
            }
            else
            {
                var back = chest.position - lower.position;
                if (back.y < .075f || back.sqrMagnitude > .36f)
                    throw new InvalidOperationException("Unexpected standing spine.");
                float slope = MathF.Atan2(Vector3.Dot(back, forward), back.y) * (180f / MathF.PI);
                float lean = Math.Clamp(48f - slope, -8f, 30f) * pose.Body * (1f - trim / .15f);
                // Rotate from the lower spine to compress the elbows against
                // the planted rifle. Limit the extra bend on a short rig.
                if (follow > 0f)
                {
                    float height = (Quaternion.AngleAxis(lean, right) * back).y;
                    lean += Math.Min(7f, follow / Math.Max(.10f, height) * (180f / MathF.PI));
                }
                SetStrokePose(lower, Quaternion.AngleAxis(lean, right) * lower.rotation);
                // Compensate the native head/neck pitch while advancing the chest.
                SetStrokePose(chest, twist * baseRotation);
            }

            // Leading shoulder reaches around the stock. The rear elbow
            // remains bent and then opens outward on the downward recovery.
            var left = rig.Left.Collar;
            var rear = rig.Right.Collar;
            SetStrokePose(left, Quaternion.AngleAxis(14f * pose.Reach, Vector3.up) * left.rotation);
            SetStrokePose(rear, Quaternion.AngleAxis(-9f * pose.Body + 12f * pose.Dip, Vector3.up) * rear.rotation);
        }

        private static bool TryStandingMotion(Transform chest, Transform lower, bool first,
            float elapsed, Vector3 target, Vector3 direction, Transform muzzle, Camera camera)
        {
            if (strokeFallback) return false;
            var pose = SampleStroke(elapsed);
            if (pose.Reach == 0f && pose.Body == 0f && pose.Dip == 0f) return true;
            string view = first ? "FPS" : "TPS";
            try
            {
                if (!first && (!lower || chest.name != "CenterSpine2_BJ"))
                    throw new InvalidOperationException("Missing lower spine.");
                var rig = standingRig ??= new StandingRig(chest, first);
                if (!rig.Valid(chest, first)) throw new InvalidOperationException("Unrecognized arm or weapon hierarchy.");
                var l = rig.Left;
                var r = rig.Right;
                var origin = chest.position;
                var high = Vector3.up;
                var forward = new Vector3(direction.x, 0f, direction.z).normalized;
                if (forward.sqrMagnitude < .5f) throw new InvalidOperationException("No horizontal aim.");
                var right = Vector3.Cross(high, forward);
                var native = (l.Hand.position + r.Hand.position) * .5f;
                var half = l.Hand.position - native;
                var leftAngle = l.Hand.rotation;
                var rightAngle = r.Hand.rotation;
                var anchorPoint = rig.Anchor.position;
                var anchorAngle = rig.Anchor.rotation;
                float leftLength = ArmLength(l), rightLength = ArmLength(r);
                bool measured = muzzle && muzzle.IsChildOf(rig.Anchor);
                var barrel = measured ? EstimatedTip(muzzle) - native : direction;
                if (barrel.sqrMagnitude < .01f || half.sqrMagnitude > .25f ||
                    !float.IsFinite(barrel.sqrMagnitude + half.sqrMagnitude))
                    throw new InvalidOperationException("Invalid weapon geometry.");

                // Estimate excess depth at full reach from the distance ahead
                // of the supporting grip. Absorb it in the torso first so the
                // lead elbow can still open on a close hit with a long rifle.
                float bladeAhead = barrel.magnitude - Vector3.Dot(half, barrel.normalized);
                float predicted = (first ? .26f : .15f) + leftLength + .04f + bladeAhead;
                float trim = measured ? Math.Clamp(predicted - (target - origin).magnitude - .28f,
                    0f, first ? .14f : .08f) : 0f;
                // Sample the unmodified FPS gun before twisting the shoulders.
                var eye = first && !measured && camera ? camera.transform : null;
                var marker = anchorPoint;
                var bore = direction;
                if (eye) ReadFpsBore(rig, eye, native, ref marker, ref bore);
                // The animated weapon joint can keep turning relative to its
                // parent. Plant the same frame we used to guide the barrel.
                var plantFrame = rig.BoreFrame ? rig.BoreFrame : rig.Anchor;
                var plantPosition = plantFrame.position;
                var plantRotation = plantFrame.rotation;
                // Translate the FPS arm rig and its aim reference together.
                // This preserves barrel pitch, forward reach and the two grips.
                // Ease the full drop out over the entire pullback so the
                // weapon doesn't spring upward as the planted hold releases.
                var viewDrop = first && camera
                    ? (camera.transform.rotation * high) * (FpsThrustDrop * FpsDriveWeight(elapsed, SettleEnd - BladeStop))
                    : Vector3.zero;
                AdvanceShoulders(rig, lower, pose, forward, right, trim, rig.ShoulderFollow(elapsed), viewDrop);
                var center = chest.position + forward * .28f + right * .035f - high * .095f;
                var start = native + (chest.position - origin);
                var aimLine = target - viewDrop - center;
                var aim = aimLine.normalized;
                Quaternion swing;
                if (eye)
                    swing = CenterFpsStroke(eye, elapsed, pose.Reach, marker - native, bore,
                        ref start, ref center, ref aim);
                else swing = StrokeSwing(barrel, aim, pose.Reach, 60f);
                if (Vector3.Dot(aim, forward) < .08f)
                    throw new InvalidOperationException("Target behind the grips.");
                // ER2 can start retracting the underlying pose before our
                // brace ends. Hold the weapon anchor relative to the victim
                // while reachable and blend it back into the recorded pull.
                float keep = rig.Peak ? 1f - SmoothRamp((elapsed - BladeStop) / .12f) : 0f;
                if (keep > 0f)
                    swing = Quaternion.Lerp(swing, rig.PlantAngle * Quaternion.Inverse(plantRotation), keep);
                var grip = swing * half;
                var leftBase = l.Upper.position - grip;
                var rightBase = r.Upper.position + grip;
                float travel = Math.Min(ReachLimit(center - leftBase, aim, leftLength * .994f),
                    ReachLimit(center - rightBase, aim, rightLength * .91f));
                if (measured)
                    travel -= Math.Clamp(travel + barrel.magnitude - aimLine.magnitude - .29f, 0f, .045f);
                var goal = center + aim * travel;
                var mid = start + (goal - start) * pose.Reach -
                    (forward * .12f + high * .09f - right * .03f) * pose.Dip;
                if (keep > 0f)
                    mid += (target + rig.PlantOffset + swing * (native - plantPosition) - mid) * keep;
                for (int i = 0; i < 6; ++i)
                {
                    var last = mid;
                    mid = LimitGrip(mid, leftBase, leftLength);
                    mid = LimitGrip(mid, rightBase, rightLength);
                    if ((last - mid).sqrMagnitude < 1e-10f) break;
                }
                float guide = Math.Min(1f, pose.Reach + .8f * pose.Dip);
                BendArm(l, mid + grip, swing * leftAngle, -high - right * .48f - forward * .18f, guide);
                BendArm(r, mid - grip, swing * rightAngle,
                    right * (.94f + .5f * pose.Dip) - high * .83f - forward * .50f, guide);

                // TPS carries the gun on the right wrist. FPS has an independent
                // weapon pivot and must receive the same rigid motion once.
                if (first)
                {
                    SetStrokePose(rig.Anchor, swing * anchorAngle, mid + swing * (anchorPoint - native));
                    if (eye && rig.Weapon != null) rig.Weapon.Stage(rig.Anchor, eye);
                }
                if (eye && elapsed >= -.13f && elapsed < BladeStop && (!rig.PathReported || (!rig.Peak && elapsed >= -1e-5f)))
                {
                    rig.PathReported = true;
                    var phase = elapsed >= -1e-5f ? "impact" : "drive";
                    LogFpsPath(eye, phase, rig.BoreSource, mid + swing * (marker - native), swing * bore, target);
                }
                // Sample the last available pose at least 60 ms before the
                // strike. World-space grip travel includes the actual step.
                if (!rig.Peak && elapsed >= -.13f && elapsed <= -.06f + 1e-5f)
                {
                    rig.DriveStart = mid;
                    rig.DriveAxis = forward;
                    rig.DriveAt = elapsed;
                }
                if (rig.Peak && elapsed <= BladeStop)
                {
                    rig.MaxSlip = Math.Max(rig.MaxSlip, (plantFrame.position - target - rig.PlantOffset).magnitude);
                    rig.MaxFollow = Math.Max(rig.MaxFollow, Vector3.Dot(chest.position - rig.ChestAtPlant, forward));
                }

                if ((!rig.Peak && elapsed >= -.00001f && elapsed < BladeStop) ||
                    (!rig.Pull && elapsed >= .30f))
                {
                    bool pull = elapsed >= .30f;
                    if (pull) rig.Pull = true;
                    else
                    {
                        rig.Peak = true;
                        rig.PlantedAt = Math.Max(0f, elapsed);
                        rig.ChestAtPlant = chest.position;
                        rig.PlantOffset = plantFrame.position - target;
                        rig.PlantAngle = plantFrame.rotation;
                    }
                    float extension = Vector3.Dot(mid - native, forward);
                    float lead = (l.Hand.position - l.Upper.position).magnitude / leftLength;
                    float rear = (r.Hand.position - r.Upper.position).magnitude / rightLength;
                    string tip = measured ? $"estimated tip past chest={Vector3.Dot(EstimatedTip(muzzle) - target, aim):F3}m" : "view axis";
                    if (first) tip += $", view drop={viewDrop.magnitude:F3}m";
                    if (!pull && rig.DriveAt < 0f)
                        tip += $", final drive={Vector3.Dot(mid - rig.DriveStart, rig.DriveAxis):F3}m in " +
                            $"{(elapsed - rig.DriveAt) * 1000f:F0}ms";
                    string slip = pull && rig.Peak
                        ? $", max hold slip={rig.MaxSlip:F3}m, chest follow={rig.MaxFollow:F3}m" : "";
                    Plugin.Info($"Standing motion {view} {(pull ? "withdrawal" : "impact")} at {execution.Age:F3}s, " +
                        $"grip travel={extension:F3}m, arm reach={lead:P0}/{rear:P0}, {tip}{slip}.");
                }
                return true;
            }
            catch (Exception e)
            {
                RestoreStrokePose();
                standingRig = null;
                strokeFallback = true;
                Plugin.Info($"Standing motion {view} fallback to stock alignment. {e.Message}");
                return false;
            }
        }
    }
}
