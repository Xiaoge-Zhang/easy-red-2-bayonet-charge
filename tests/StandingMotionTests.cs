using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        // Approximate a bent, two-handed starting pose using the measured ER2
        // segment lengths. Give the joints different local axes in each view.
        private static Transform AttachStandingArm(Transform arm, bool left, bool first)
        {
            var side = left ? "Left" : "Right";
            float sign = left ? -1f : 1f;
            arm.parent.localPosition = new Vector3(sign * .0915f, .10f, 0);
            arm.localPosition = Vector3.right * (sign * .0927f);
            Transform Segment(string name, Transform parent, Vector3 offset)
            {
                var bone = new GameObject(side + name + "_BJ").transform;
                bone.parent = parent;
                bone.relative = true;
                bone.position = parent.position + offset;
                return bone;
            }
            var axis = first ? Vector3.up : Vector3.right;
            arm.rotation = Quaternion.AngleAxis(sign * 37f, axis);
            var elbow = Segment("ForeArm", arm, .2515f * (left
                ? new Vector3(0, -.8f, .66f) : new Vector3(.4f, -.9f, -.3f)).normalized);
            elbow.rotation = Quaternion.AngleAxis(-sign * 23f, axis);
            if (first) Segment("ForeArmTwist", elbow, Vector3.zero);
            var hand = Segment("Hand", elbow, .2707f * (left
                ? new Vector3(.7f, .1f, .9f) : new Vector3(-.8f, .13f, .68f)).normalized);
            hand.rotation = Quaternion.AngleAxis(sign * 15f, Vector3.forward);
            return hand;
        }

        private static void StandingMotionTests(Action<int> steps)
        {
            var savedCamera = ResourcesManager.mainCamera;
            try
            {
                StandingSamplingTests(steps);
                foreach (bool first in new[] { true, false })
                foreach (string test in new[] { "full", "death", "reload", "missing", "crouch", "prone", "retake" })
                {
                    string view = first ? "FPS" : "TPS";
                    var stance = test == "crouch" ? SoldierPose.Crouch :
                        test == "prone" ? SoldierPose.Prone : SoldierPose.Idle;
                    var victim = new CorpseRig(first: first, stance: stance);
                    AttachAimRig(player, first, articulated: true);
                    var item = player.handHeldItemPos;
                    var itemPoint = item.position;
                    var left = AttachStandingArm(player.leftArm, true, first);
                    var right = AttachStandingArm(player.rightArm, false, first);
                    if (!first)
                    {
                        item.gameObject.name = "RightHandWeaponJoint_BJ";
                        item.parent = right;
                        item.position = itemPoint;
                        item.rotation = Quaternion.identity;
                    }
                    if (test == "missing") left.gameObject.name = "UnrecognizedJoint";
                    var camera = ResourcesManager.mainCamera = player.cameraPosition.gameObject.AddComponent<Camera>();
                    var root = player.transform.position;
                    var eye = camera.transform.position;
                    var muzzle = player.gun.firePos;
                    var rest = muzzle.position;
                    var lead = left.position;
                    var rear = right.position;
                    var leftBend = left.parent.localRotation;
                    var rightBend = right.parent.localRotation;
                    var leftAngle = left.rotation;
                    var rightAngle = right.rotation;
                    float startReach = (lead - player.leftArm.position).magnitude;
                    void Restored()
                    {
                        Check((left.position - lead).magnitude < .001f && (right.position - rear).magnitude < .001f &&
                            (muzzle.position - rest).magnitude < .001f &&
                            Quaternion.Angle(left.parent.localRotation, leftBend) < .15f &&
                            Quaternion.Angle(right.parent.localRotation, rightBend) < .15f,
                            $"{view} restores both elbows, hands and gun on {test}");
                    }
                    void Sample(int ticks)
                    {
                        steps(ticks);
                        if (first) Charge.AimFirstPerson(player.fpsManager);
                        else Charge.AimThirdPerson(player);
                        Check((camera.transform.position - eye).magnitude < .001f &&
                            (player.transform.position - root).magnitude < .001f &&
                            Quaternion.Angle(camera.transform.rotation, Quaternion.identity) < .15f,
                            $"{view} standing motion leaves camera and player root alone");
                        foreach (var hand in new[] { left, right })
                        {
                            var elbow = hand.parent;
                            Check(Math.Abs((hand.position - elbow.position).magnitude - .2707f) < .001f &&
                                Math.Abs((elbow.position - elbow.parent.position).magnitude - .2515f) < .001f,
                                $"{view} fixed arm segment lengths");
                        }
                        float leftError = (left.position - muzzle.position - muzzle.rotation * (lead - rest)).magnitude;
                        float rightError = (right.position - muzzle.position - muzzle.rotation * (rear - rest)).magnitude;
                        float leftTwist = Quaternion.Angle(left.rotation, muzzle.rotation * leftAngle);
                        float rightTwist = Quaternion.Angle(right.rotation, muzzle.rotation * rightAngle);
                        Check(leftError < .003f && rightError < .003f && leftTwist < .3f && rightTwist < .3f,
                            $"{view} holds the rifle with both wrists through {test} at {Time.time:F3}s, " +
                            $"position errors={leftError:F5}/{rightError:F5}, angles={leftTwist:F3}/{rightTwist:F3}");
                    }

                    // 90-degree standing strike at .60 s, low targets at 1.04 s.
                    int impactTick = stance == SoldierPose.Idle ? 30 : 52;
                    Sample(impactTick - 18);
                    Restored();
                    Sample(12);
                    var approach = left.position;
                    if (test == "full")
                    {
                        Sample(3); // 60 ms before impact
                        var earlyGrip = (left.position + right.position) * .5f;
                        Sample(2); // 20 ms before impact
                        var lateGrip = (left.position + right.position) * .5f;
                        Sample(1);
                        var finalGrip = (left.position + right.position) * .5f;
                        float travel = finalGrip.z - (lead.z + rear.z) * .5f;
                        float last = (finalGrip.z - earlyGrip.z) / travel;
                        Console.WriteLine($"Simulated {view} grips, last 60 ms {finalGrip.z - earlyGrip.z:F4}m " +
                            $"({last:P1}), last 20 ms {finalGrip.z - lateGrip.z:F4}m, total {travel:F4}m.");
                        Check(last > .30f && last < .50f && (finalGrip.z - lateGrip.z) > (finalGrip.z - earlyGrip.z) / 3f &&
                            Logged("final drive="),
                            $"{view} drives into contact, final 60 ms={last:P1}");
                    }
                    else Sample(6);
                    if (stance != SoldierPose.Idle || test == "missing")
                    {
                        Check(Quaternion.Angle(left.parent.localRotation, leftBend) < .15f &&
                            Quaternion.Angle(right.parent.localRotation, rightBend) < .15f,
                            $"{view} leaves native elbows on {test}");
                        Charge.ControllerOff(pc);
                    }
                    else
                    {
                        Check(Logged("Standing motion " + view) && Logged("impact") &&
                            left.position.z > approach.z && approach.z > lead.z &&
                            (left.position - player.leftArm.position).magnitude > startReach + .01f &&
                            Quaternion.Angle(left.parent.localRotation, leftBend) > 1f &&
                            Quaternion.Angle(right.parent.localRotation, rightBend) > 1f,
                            $"{view} drives the leading hand and articulates both elbows");
                        var held = muzzle.position;
                        if (test == "retake")
                        {
                            // A newly animated wrist belongs to ER2. Restore
                            // the other joints without clobbering its change.
                            var other = Quaternion.AngleAxis(33, Vector3.right);
                            left.localRotation = other;
                            Charge.ControllerOff(pc);
                            Check(Quaternion.Angle(left.localRotation, other) < .1f &&
                                (muzzle.position - rest).magnitude < .001f, view + " leaves reclaimed wrist alone");
                            victim.Released("reclaimed wrist");
                            continue;
                        }
                        else if (test == "death") { player.Kill(); Charge.CorpseHost.FixedUpdate(); }
                        else if (test == "reload") Frame(moving: false, action: GameInput.Reload);
                        else
                        {
                            var chest = player.leftArm.parent.parent;
                            var atContact = chest.position;
                            Charge.CorpseHost.FixedUpdate();
                            Restored();
                            Sample(3);
                            float advance = chest.position.z - atContact.z;
                            Check(advance > .030f && advance < .040f && (muzzle.position - held).magnitude < .003f,
                                $"{view} shoulders continue past the planted weapon, advance={advance:F3}m");
                            Sample(2);
                            Check((held - muzzle.position).magnitude < .003f, view + " holds the impact pose");
                            Sample(3);
                            Check((chest.position - atContact).magnitude < .001f && (muzzle.position - held).magnitude < .003f,
                                view + " absorbs the impulse by the end of the planted hold");
                            if (!first) player.m_Animator.next = Animator.Strafe;
                            Sample(6); // Just after the native clip starts its transition out.
                            Check(muzzle.position.z < held.z && muzzle.position.z > rest.z, view + " begins withdrawal");
                            if (!first) { player.m_Animator.state = Animator.Strafe; player.m_Animator.next = 0; }
                            Sample(5); // 0.38 s after extension
                            Check(right.position.y < rear.y - .01f && right.position.z < rear.z,
                                view + " pulls down and back past neutral");
                            steps(10);
                        }
                    }
                    Restored();
                    victim.Released(view + " " + test);
                }
            }
            finally { ResourcesManager.mainCamera = savedCamera; }
        }

        private static void StandingSamplingTests(Action<int> steps)
        {
            // The default side-on standing fixture needs .26 s to turn
            // and .34 s to reach the planted pose at 50 Hz physics.
            const float impact = .60f;
            const int impactTick = 30;
            // Preserve the recorded entry and return while retiming the drive.
            foreach (var (time, reach) in new[] { (-.267f, .08f), (-.2f, .24f), (-.133f, .40f), (-.067f, .63f),
                (0f, 1f), (.16f, 1f), (.265f, .74f), (.345f, .26f), (.49f, 0f) })
                Check(Math.Abs(Charge.SampleStroke(time).Reach - reach) < .0001f, "Reference grip timing");
            Check(Charge.SampleStroke(-.008f).Reach < .98f && Charge.SampleStroke(.008f).Reach == 1f,
                "The rifle keeps moving up to the strike and stops sharply");

            Transform Bind(bool first)
            {
                AttachAimRig(player, first, true);
                var anchor = player.handHeldItemPos;
                var item = anchor.position;
                AttachStandingArm(player.leftArm, true, first);
                var hand = AttachStandingArm(player.rightArm, false, first);
                if (!first)
                {
                    anchor.parent = hand;
                    anchor.position = item;
                    anchor.rotation = Quaternion.identity;
                }
                ResourcesManager.mainCamera = player.cameraPosition.gameObject.AddComponent<Camera>();
                return player.gun.firePos;
            }
            void Render()
            {
                Charge.AimThirdPerson(player);
                Charge.AimFirstPerson(player.fpsManager);
            }
            foreach (bool first in new[] { true, false })
            foreach (int rate in new[] { 24, 30, 60, 90, 144 })
            {
                var rig = new CorpseRig(first: first);
                var muzzle = Bind(first);
                var rest = muzzle.position;
                var chest = player.leftArm.parent.parent;
                var chestOrigin = chest.position;
                float start = Time.time, nextFixed = .02f;
                var previous = rest;
                var planted = Vector3.zero;
                float chestAtPlant = 0f, follow = 0f;
                int holds = 0;
                for (int i = 1; i <= rate * 1.7f; ++i)
                {
                    float age = (float)i / rate, saved = Time.time;
                    while (nextFixed <= age + .00001f)
                    {
                        Time.time = start + nextFixed;
                        Charge.CorpseHost.FixedUpdate();
                        nextFixed += .02f;
                    }
                    Time.time = saved;
                    Frame(dt: 1f/rate, moving: false);
                    Charge.CorpseHost.LateUpdate();
                    // Even if the native clip starts pulling its base pose
                    // back by 2 cm during our hold, the weapon stays planted.
                    float sinceImpact = age - impact;
                    float shift = Math.Clamp(1f - MathF.Abs(sinceImpact - .13f) / .065f, 0f, 1f);
                    chest.position = chestOrigin - Vector3.forward * (.02f * shift);
                    Render();
                    var current = muzzle.position;
                    Check((current - previous).magnitude * rate < 9f, $"No jump in standing motion at {rate} Hz");
                    if (age < .26f)
                        Check((current - rest).magnitude < .001f, "Wait for the turn before advancing");
                    if (sinceImpact >= -.00001f && sinceImpact < .159f)
                    {
                        if (holds++ == 0)
                        {
                            planted = current;
                            chestAtPlant = chest.position.z;
                        }
                        follow = Math.Max(follow, chest.position.z - chestAtPlant);
                        Check((current - planted).magnitude < .001f && current.z > rest.z + .12f,
                            $"Stable planted rifle at {rate} Hz");
                    }
                    previous = current;
                }
                string view = first ? "FPS" : "TPS";
                Check(follow > .015f && follow < .045f,
                    $"{view} shoulder follow from first rendered contact at {rate} Hz, advance={follow:F3}m");
                Check(holds >= 3 && (muzzle.position - rest).magnitude < .001f &&
                    Logged("Standing motion " + view + " impact") && Logged("Standing motion " + view + " withdrawal") &&
                    !Logged("fallback to stock alignment"), $"Full skeletal stroke and reset at {rate} Hz");
                rig.Released("sampled standing motion");
                if (rate == 60)
                    foreach (string line in BepInEx.Logging.ManualLogSource.Entries)
                        if (line.StartsWith("Standing motion ")) Console.WriteLine("Simulated " + line);
            }
            foreach (bool before in new[] { true, false })
            {
                var rig = new CorpseRig(first: before);
                var old = Bind(before);
                var rest = old.position;
                steps(impactTick - 6); // swap during the approach
                Render();
                Check((old.position - rest).magnitude > .02f, "Standing motion before view swap");
                player.fps = !before;
                steps(1);
                Check((old.position - rest).magnitude < .001f, "Restore outgoing rig on view swap");
                var current = Bind(!before);
                var basePoint = current.position;
                steps(6);
                Render();
                Check(Logged("Standing motion " + (before ? "TPS" : "FPS") + " impact") &&
                    current.position.z > basePoint.z + .12f, "Incoming rig reaches the shared impact");
                steps(30);
                rig.Released("standing swap");
                Check((current.position - basePoint).magnitude < .001f &&
                    BepInEx.Logging.ManualLogSource.Entries.FindAll(s => s.StartsWith("Finisher strike ")).Count == 1,
                    "One strike and a clean reset across the camera switch");
            }
            foreach (bool first in new[] { true, false })
            foreach (float offset in new[] { -.20f, .20f })
            {
                var rig = new CorpseRig(first: first, poseBeforeHit: body =>
                {
                    foreach (var bone in body.bones)
                        bone.position += new Vector3(offset, offset * .5f, .28f);
                });
                var muzzle = Bind(first);
                muzzle.position += Vector3.forward * offset;
                var rest = muzzle.position;
                if (offset < 0) player.gun.firePos = null;
                // The lateral displacement changes the required turn angle.
                // Check the actual first strike frame for each target.
                bool sampled = false;
                for (int i = 0; i < 80; ++i)
                {
                    steps(1);
                    Render();
                    if (!sampled && Logged("Finisher strike Idle"))
                    {
                        sampled = true;
                        bool centerDrive = first && offset < 0; // Detached FPS muzzle.
                        bool aligned = centerDrive ? Math.Abs(muzzle.position.x - rest.x) < .003f :
                            (muzzle.position.x - rest.x) * offset > 0;
                        Check(aligned && muzzle.position.z > rest.z + .1f,
                            "Center the FPS fallback and preserve measured chest tracking");
                    }
                }
                Check(sampled && Logged(offset < 0 ? "view axis" : "estimated tip past chest") &&
                    !Logged("fallback to stock alignment") && (muzzle.position - rest).magnitude < .001f,
                    "Offset standing strike restores the weapon with or without a muzzle marker");
                rig.Released("offset standing strike");
            }
            // Cross the native TPS clip's entry cutoff during a camera change.
            // The late return still renders and never replays the contact.
            var late = new CorpseRig();
            Bind(true);
            steps(impactTick + 1);
            Render();
            steps(14);
            player.fps = false;
            var tailMuzzle = Bind(false);
            var original = tailMuzzle.position;
            steps(1);
            Render();
            Check(player.m_Animator.fades == 0 && Logged("Standing motion TPS withdrawal") &&
                (tailMuzzle.position - original).magnitude > .01f, "Join standing recovery without restarting the stab");
            steps(14);
            late.Released("late TPS switch");
            Check((tailMuzzle.position - original).magnitude < .001f, "Late return restores the rifle");
        }
    }
}
