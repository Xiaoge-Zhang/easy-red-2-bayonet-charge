using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void TurnTests(Action<int> steps)
        {
            static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);
            static float Length(Rigidbody b) => (b.position - b.transform.parent.position).magnitude;

            // Front, slight angle, either flank and directly behind. Include a small
            // yaw so a crouching soldier turning on the spot cannot pass by pivoting
            // the knees along with the chest on every contact.
            foreach (var pose in new[] { SoldierPose.Idle, SoldierPose.Crouch, SoldierPose.Prone })
            foreach (float heading in new[] { 180f, 145f, 90f, -90f, 0f })
            {
                var rig = new CorpseRig(stance: pose, heading: heading);
                string scenario = $"{pose} at heading {heading}";
                var forward = rig.victim.transform.forward;
                bool prone = pose == SoldierPose.Prone;
                Check(rig.bones.Count == 11 &&
                    Vector3.Dot(rig.ChestForward, prone ? -Vector3.up : forward) > .99f,
                    "Start in the actual contact pose for " + scenario);
                var startHead = rig.head.position;
                var startFeet = rig.FootCenter;
                var lengths = rig.bones.ConvertAll(Length);
                var rotations = rig.bones.ConvertAll(body => body.rotation);
                float maxStep = 0, maxStretch = 0, maxSwing = 0, maxLift = 0, maxHipDrift = 0;

                for (int tick = 0; tick < 42; ++tick)
                {
                    steps(1);
                    for (int i = 0; i < rig.bones.Count; ++i)
                    {
                        var body = rig.bones[i];
                        maxStep = Math.Max(maxStep, Quaternion.Angle(rotations[i], body.rotation));
                        rotations[i] = body.rotation;
                        if (body != rig.hips)
                            maxStretch = Math.Max(maxStretch, Math.Abs(Length(body) - lengths[i]));
                    }
                    maxHipDrift = Math.Max(maxHipDrift, Flat(rig.hips.position - rig.anchor).magnitude);
                    maxLift = Math.Max(maxLift, rig.hips.position.y - rig.anchor.y);
                    if (prone)
                    {
                        maxSwing = Math.Max(maxSwing, Flat(rig.head.position - startHead).magnitude);
                        maxSwing = Math.Max(maxSwing, Flat(rig.FootCenter - startFeet).magnitude);
                    }
                }
                if (pose == SoldierPose.Idle) rig.Released("standing strike");
                else rig.Held();
                Check(maxStep < 25f && maxStretch < .025f,
                    $"Continuous turn with connected limbs for {scenario}, peak step {maxStep:F1} deg, stretch {maxStretch:F3} m");
                Check(maxHipDrift < .05f && maxLift < (prone ? .18f : .04f),
                    "Pelvis stays at the contact point for " + scenario);
                var chest = rig.ChestForward;
                var pelvis = Flat(rig.hips.transform.forward).normalized;
                if (prone)
                {
                    Check(chest.y > .94f && maxSwing < .12f && rig.head.position.y > .05f &&
                        rig.head.position.y < .45f, "Roll belly up about the long axis for " + scenario);
                }
                else
                {
                    Check(Flat(chest).normalized.z < -.98f, "Chest faces the attacker for " + scenario);
                    if (pose == SoldierPose.Crouch)
                    {
                        Check(chest.y > .12f && rig.head.position.y < 1.4f &&
                            Math.Abs(rig.hips.position.y - rig.anchor.y) < .04f,
                            "Crouch stays low with the chest angled upward for " + scenario);
                        if (heading >= 145f)
                            Check(Vector3.Dot(pelvis, forward) > .99f &&
                                (rig.FootCenter - startFeet).magnitude < .03f,
                                "Small crouched turns leave hips and feet planted for " + scenario);
                        else
                            Check(pelvis.z < -.35f, "Hips share a large crouched turn for " + scenario);
                    }
                    else
                    {
                        Check(pelvis.z < -.98f && chest.y > .03f && chest.y < .5f,
                            "Standing turn includes the lower body and a mild backward lean for " + scenario);
                    }
                }
                steps(40);
                rig.Released(scenario);
            }

            // The player should be able to run past the contact without dragging
            // the victim. The torso may already have turned as part of aiming.
            foreach (float twist in new[] { -60f, 40f, 65f })
            {
                var rig = new CorpseRig(stance: SoldierPose.Crouch, heading: 135f, poseBeforeHit: r =>
                {
                    var rot = Quaternion.AngleAxis(twist, Vector3.up);
                    foreach (var b in r.bones)
                    {
                        if (!b.transform.IsChildOf(r.spine.transform)) continue;
                        b.position = r.spine.position + rot * (b.position - r.spine.position);
                        b.rotation = rot * b.rotation;
                    }
                });
                player.transform.position += Vector3.right * 4f;
                steps(43);
                rig.Held();
                Check(Flat(rig.ChestForward).normalized.z < -.995f, "Account for aim twist at contact");
                Check(Vector3.Dot(rig.hips.transform.forward, rig.victim.transform.forward) > .998f,
                    "Keep a small crouched turn inside the waist");
                steps(40);
                rig.Released("aim twist");
            }

            foreach (float incline in new[] { -25f, 18f })
            {
                var bank = Quaternion.AngleAxis(incline, Vector3.forward);
                var slope = bank * Vector3.up;
                var rig = new CorpseRig(stance: SoldierPose.Prone, poseBeforeHit: r =>
                {
                    r.victim.m_GroundNormal = slope;
                    foreach (var b in r.bones)
                    {
                        b.position = r.anchor + bank * (b.position - r.anchor);
                        b.rotation = bank * b.rotation;
                    }
                });
                steps(43);
                rig.Held();
                Check(Vector3.Dot(slope, rig.ChestForward) > .93f, "Prone rolls follow the slope");
                Check((rig.hips.position - rig.anchor).magnitude < .05f, "Settle after rolling on a slope");
                steps(40);
                rig.Released("slope");
            }

            foreach (var stance in new[] { SoldierPose.Idle, SoldierPose.Crouch, SoldierPose.Prone })
            {
                var rig = new CorpseRig(stance: stance, heading: 0);
                steps(13);
                rig.Held();
                var mid = rig.head.rotation;
                int moves = rig.head.moves;
                player.Kill();
                Charge.CorpseHost.LateUpdate();
                rig.Released("attacker death while turning " + stance);
                Charge.CorpseHost.FixedUpdate();
                Check(moves == rig.head.moves && Quaternion.Angle(mid, rig.head.rotation) < .1f,
                    "No scripted motion after death or forced snap to the final pose");
            }
        }
    }
}
