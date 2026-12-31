using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal sealed partial class CorpsePose
    {
        // The attacker's position and the rig are sampled once. Do not keep
        // steering a corpse toward the camera as the player runs past it.
        private Vector3 facing, turnAxis, side, goal, lowerFacing;
        private float chestTurn, hipTurn, pitch, look, initialTwist, floor, peakClearance;
        private bool shoulders;
        private float turnSeconds = .67f;
        private Vector3 approachVelocity, chestAtTurn, neckAtTurn, neckAtStrike;
        private Bone leftShoulder;
        private bool Prone => stance == SoldierPose.Prone;
        private bool Crouched => stance == SoldierPose.Crouch;
        private const float Deg = 180f / MathF.PI;

        private static Vector3 OnPlane(Vector3 v, Vector3 normal) =>
            v - normal * Vector3.Dot(v, normal);

        private static float Around(Vector3 axis, Vector3 a, Vector3 b)
        {
            a = OnPlane(a, axis);
            b = OnPlane(b, axis);
            float sin = Vector3.Dot(axis, Vector3.Cross(a, b));
            float cos = Vector3.Dot(a, b);
            if (MathF.Abs(sin) < .00001f) return cos < 0 ? 180f : 0;
            return MathF.Atan2(sin, cos) * Deg;
        }

        private static float Elevation(Vector3 v, Vector3 normal) =>
            MathF.Asin(Math.Clamp(Vector3.Dot(v.normalized, normal), -1f, 1f)) * Deg;

        private bool PlanTurn()
        {
            Bone left = null, right = null, leftLeg = null, rightLeg = null;
            floor = -.12f;
            foreach (var b in bones)
            {
                if (b.Upper)
                {
                    if (b.Node == leftHint || b.Name == "LeftArm_BJ") left = b;
                    if (b.Node == rightHint || b.Name == "RightArm_BJ") right = b;
                }
                else
                {
                    if (b.Name == "LeftUpLeg_BJ") leftLeg = b;
                    if (b.Name == "RightUpLeg_BJ") rightLeg = b;
                }
                floor = Math.Min(floor, Vector3.Dot(ground, b.Position - hips.Position));
            }

            // The imported bones do not share a local forward axis. Infer the
            // chest plane from the two upper arm sockets and the spine instead.
            var length = head.Position - hips.Position;
            var span = left != null && right != null ? right.Position - left.Position : Vector3.zero;
            var normal = Vector3.Cross(span, length);
            shoulders = span.sqrMagnitude > .01f && normal.sqrMagnitude > .001f;
            if (shoulders)
            {
                leftShoulder = left;
                foreach (var b in bones)
                {
                    if (!b.Upper) continue;
                    if (b.Node.IsChildOf(left.Node)) b.Shoulder = left;
                    else if (b.Node.IsChildOf(right.Node)) b.Shoulder = right;
                }
            }
            facing = shoulders ? normal.normalized : (Prone ? -ground : front);
            var target = attackerPoint - hips.Position;
            if (Prone)
            {
                // Roll in place about the long axis on the slope. Limit how far
                // the chest and face bank toward a player beside the body.
                turnAxis = OnPlane(length, ground).normalized;
                if (turnAxis.sqrMagnitude < .5f) turnAxis = OnPlane(front, ground).normalized;
                side = Vector3.Cross(turnAxis, ground).normalized;
                if (turnAxis.sqrMagnitude < .5f || OnPlane(facing, turnAxis).sqrMagnitude < .1f)
                { missing = "no reliable prone roll axis"; return false; }
                float toPlayer = Around(turnAxis, ground, target);
                float bank = Math.Clamp(toPlayer, -10f, 10f);
                goal = Quaternion.AngleAxis(bank, turnAxis) * ground;
                chestTurn = hipTurn = Around(turnAxis, facing, goal);
                look = Math.Clamp(toPlayer - bank, -24f, 24f);
                var rolledNeck = Quaternion.AngleAxis(chestTurn, turnAxis) * (head.Position - spine.Position);
                pitch = Math.Clamp(10f - Elevation(rolledNeck, ground), -12f, 38f);
                lowerFacing = facing;
            }
            else
            {
                turnAxis = Vector3.up;
                goal = Horizontal(target);
                if (goal.sqrMagnitude < .5f) goal = toward;
                if (Horizontal(facing).sqrMagnitude < .5f) facing = front;
                side = Vector3.Cross(turnAxis, facing).normalized;
                lowerFacing = front;
                if (leftLeg != null && rightLeg != null)
                {
                    var pelvisFront = Vector3.Cross(rightLeg.Position - leftLeg.Position, turnAxis);
                    if (pelvisFront.sqrMagnitude > .0025f) lowerFacing = pelvisFront.normalized;
                }
                initialTwist = Math.Clamp(Around(turnAxis, lowerFacing, facing), -70f, 70f);
                chestTurn = Around(turnAxis, facing, goal);
                float total = chestTurn + initialTwist;
                // Turn by the same route as the torso even when crossing +/-180.
                // A crouch can take up to 55 degrees in the waist without moving a knee.
                hipTurn = Crouched ? total - Math.Clamp(total, -55f, 55f) : total;
                if (MathF.Abs(hipTurn) > 210f)
                {
                    chestTurn -= MathF.CopySign(360f, hipTurn);
                    hipTurn -= MathF.CopySign(360f, hipTurn);
                }
                float current = Elevation(facing, turnAxis);
                float desired = Crouched
                    ? Math.Clamp(Elevation(attackerPoint - spine.Position, turnAxis) + 16f, 26f, 36f)
                    : 12f;
                pitch = Math.Clamp(desired - current, -20f, Crouched ? 60f : 40f);
                // Keep the gaze near the attacker instead of pitching the face
                // up by the full chest angle as the body arches back.
                float eye = Elevation(attackerPoint + Vector3.up * .42f - head.Position, turnAxis);
                look = Math.Clamp(eye - current - pitch, -25f, 15f);
            }
            if (goal.sqrMagnitude < .5f || side.sqrMagnitude < .5f ||
                !float.IsFinite(chestTurn + hipTurn + pitch + look + floor))
            { missing = "invalid pose geometry"; return false; }
            if (stance == SoldierPose.Idle)
            {
                // A soldier already facing us only needs the brief chest lift.
                // Allow more time for a rear hit or a twisted aiming stance.
                float travel = Math.Max(MathF.Abs(chestTurn), MathF.Abs(hipTurn));
                turnSeconds = .12f + .28f * Math.Min(travel / 180f, 1f);
            }
            return true;
        }

        private void Pose(float time)
        {
            // Standing turns finish the chest and pelvis together. The head
            // leads, while the feet catch up during the last part of the turn.
            bool standing = stance == SoldierPose.Idle;
            float progress = time / turnSeconds;
            float upper = chestTurn * Ease(standing ? (progress - .025f) / .975f :
                (time - .025f) / (Prone ? .56f : .49f));
            float lower = hipTurn * Ease(standing ? (progress - .10f) / .90f :
                (time - .080f) / (Prone ? .59f : .54f));
            float twist = initialTwist + upper - lower;
            // Do not correct an already twisted aiming stance in one physics tick.
            float limit = Prone ? 24f : (Crouched ? Math.Max(60f, MathF.Abs(initialTwist)) : 70f);
            lower += twist - Math.Clamp(twist, -limit, limit);
            float lift = Ease(standing ? (progress - .08f) / .92f : (time - (Prone ? .25f : .10f)) / .41f);
            float headProgress = standing ? progress / .81f : time / (Prone ? .50f : .38f);
            float lead = Math.Clamp(chestTurn * Ease(headProgress) - upper, -24f, 24f);
            var pelvis = Quaternion.AngleAxis(lower, turnAxis);
            Quaternion chest, skull;
            if (Prone)
            {
                var raise = Quaternion.AngleAxis(pitch * lift, side);
                chest = raise * Quaternion.AngleAxis(upper, turnAxis);
                skull = raise * Quaternion.AngleAxis(upper + lead + look * lift, turnAxis);
            }
            else
            {
                chest = Quaternion.AngleAxis(upper, turnAxis) * Quaternion.AngleAxis(-pitch * lift, side);
                skull = Quaternion.AngleAxis(upper + lead, turnAxis) *
                    Quaternion.AngleAxis(-(pitch + look) * lift, side);
            }

            // The body faces the attacker before the blade advances, but is
            // still moving at impact. Start the brace during the turn and
            // retain speed at the handoff instead of easing into a held pose.
            float start = Math.Max(0f, turnSeconds - .09f);
            float t = Math.Clamp((time - start) / (StrikeAt - start), 0f, 1f);
            float brace = t * t * (2f - t);
            float follow = Math.Clamp((time - start - .055f) / (StrikeAt - start - .055f), 0f, 1f);
            float flinch = follow * follow;
            var across = Prone ? side : Vector3.Cross(turnAxis, goal).normalized;
            var bankAxis = Prone ? turnAxis : goal;
            float bias = chestTurn < 0f ? -1f : 1f;
            // Move joint anchors with their parents. Every point is derived
            // from the original world pose, never from the last solver step.
            var pivot = hips.Position + pelvis * (spine.Position - hips.Position);
            Quaternion neck;
            if (Prone)
            {
                // The back stays on the slope. Tuck the chin and try to lift
                // the shoulders while the player closes the remaining gap.
                chest = Quaternion.AngleAxis(4f * brace, across) * chest;
                skull = Quaternion.AngleAxis(12f * brace, across) * skull;
                neck = chest;
            }
            else
            {
                // Pivot the upper body around the hips. Leave the knees and
                // feet on their original contact plane, including in crouch.
                float momentum = Math.Min(6f, approachVelocity.magnitude * 1.5f) *
                    Ease(time / .16f) * (1f - Ease(time / StrikeAt));
                var carry = momentum > .001f ? Quaternion.AngleAxis(momentum,
                    Vector3.Cross(Vector3.up, approachVelocity).normalized) : Quaternion.identity;
                // Gather slightly forward, then pull the shoulders back as the
                // point arrives. Most of the recoil is rotation, so the chest
                // stays within reach. Positive pitch about 'across' tucks down.
                float gather = 4f * t * (1f - t);
                float recoil = flinch * follow;
                float sway = (standing ? 2.5f : 1.5f) * gather * gather - (standing ? 4f : 2.5f) * recoil;
                var lean = Quaternion.AngleAxis(sway, across) *
                    Quaternion.AngleAxis(bias * 2.5f * brace, bankAxis) * carry;
                pivot = hips.Position + lean * (pivot - hips.Position);
                chest = Quaternion.AngleAxis(-(standing ? 4f : 2f) * recoil, across) * lean * chest;
                // The neck folds toward the blade even as the ribs move away.
                // Keep the original spine-to-head distance and tip the chin
                // independently of the shoulder rotation.
                neck = Quaternion.AngleAxis((standing ? 14f : 10f) * brace, across) * chest;
                skull = Quaternion.AngleAxis((standing ? 16f : 12f) * brace + 4f * flinch, across) * carry * skull;
            }
            // The left forearm comes up defensively before the other catches
            // up. Keep the smaller prone motion clear of the ground.
            var leftMotion = Quaternion.AngleAxis(-11f * brace, bankAxis) *
                Quaternion.AngleAxis(Prone ? 14f * flinch : -19f * brace, across) * chest;
            var rightMotion = Quaternion.AngleAxis(14f * flinch, bankAxis) *
                Quaternion.AngleAxis(Prone ? 9f * brace : -6f * flinch, across) * chest;
            float clearance = 0f;
            foreach (var b in bones)
            {
                if (b.Shoulder != null)
                {
                    var socket = b.Shoulder.Position;
                    b.Motion = b.Shoulder == leftShoulder ? leftMotion : rightMotion;
                    b.Next = pivot + chest * (socket - spine.Position) + b.Motion * (b.Position - socket);
                    if (!Prone && b.Name == "LeftForeArm_BJ")
                        b.Motion = Quaternion.AngleAxis(-18f * flinch, across) * b.Motion;
                }
                else
                {
                    b.Next = b.Upper ? pivot + (b == head ? neck : chest) * (b.Position - spine.Position)
                        : hips.Position + pelvis * (b.Position - hips.Position);
                    b.Motion = b == head ? skull : b.Upper ? chest : pelvis;
                }
                if (Prone)
                    clearance = Math.Max(clearance, floor - Vector3.Dot(ground, b.Next - hips.Position));
            }

            // Use the captured contact plane to keep the lower shoulder clear as
            // the body rolls onto its side. Never translate toward the attacker.
            peakClearance = Math.Max(peakClearance, clearance);
            var offset = ground * Math.Min(.16f, clearance);
            foreach (var b in bones)
            {
                b.Body.MovePosition(b.Next + offset);
                b.Body.MoveRotation(b.Motion * b.Rotation);
            }
        }

        private string TurnPlan() =>
            $"basis={(shoulders ? "shoulders" : "fallback")}, {(Prone ? "roll" : "yaw")} target={chestTurn:F1} deg, " +
            $"hips target={hipTurn:F1} deg, lift={pitch:F1} deg, turn={turnSeconds:F3}s, strike={StrikeAt:F3}s.";

        private void ReadTurn(string stage, float age)
        {
            // Read the simulated bodies before issuing this tick's targets.
            // Head-only rotation excludes all motion inherited from the chest.
            var chest = spine.Change;
            var skull = head.Change;
            var now = chest * facing;
            float remaining = Around(turnAxis, now, goal);
            float relative = Around(turnAxis, now, skull * facing);
            float hip = Around(turnAxis, lowerFacing, hips.Change * lowerFacing);
            string clearance = Prone ? $", peak lift requested={peakClearance:F3}m, capped={peakClearance > .16f}" : "";
            Plugin.Info($"Corpse test readback {stance} {stage} at {age:F2}s, {(Prone ? "roll" : "yaw")} " +
                $"hips={hip:F1}, chest={Around(turnAxis, facing, now):F1}, remaining={remaining:F1}, " +
                $"chest elevation={Elevation(now, Prone ? ground : Vector3.up):F1}, " +
                $"head relative={relative:F1}, head-only angle={Quaternion.Angle(chest, skull):F1} deg, " +
                $"hip travel={(hips.Body.position - hips.Position).magnitude:F3}m{clearance}.");
        }
    }
}
