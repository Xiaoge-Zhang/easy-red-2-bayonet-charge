using System;
using System.Collections.Generic;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private sealed class CorpseRig
        {
            public readonly Soldier victim;
            public readonly RagdollManager manager;
            public readonly Rigidbody hips, spine, head, arm, rightArm, leftShin, rightShin, gear, prop;
            public readonly List<Rigidbody> bones = new();
            public readonly Vector3 anchor;
            public Vector3 ChestForward =>
                Vector3.Cross(rightArm.position - arm.position, head.position - spine.position).normalized;
            public Vector3 FootCenter => (leftShin.position + rightShin.position) * .5f -
                (leftShin.rotation * Vector3.up + rightShin.rotation * Vector3.up) * .21f;

            public CorpseRig(bool first = true, bool delayed = false, string missing = "", bool generic = false,
                SoldierPose stance = SoldierPose.Idle, float heading = 90f, Action<CorpseRig> poseBeforeHit = null)
            {
                var withdrawal = SetupWithdrawal(first);
                Begin();
                var root = new GameObject("Enemy");
                victim = root.AddComponent<Soldier>();
                victim.faction = "B";
                victim.Pose = stance;
                root.transform.position = player.transform.position + Vector3.forward * 1.8f;
                // The attacker is always toward world -Z. Choose the initial facing independently.
                root.transform.rotation = Quaternion.AngleAxis(heading, Vector3.up);
                var animator = victim.m_Animator = root.AddComponent<Animator>();
                manager = victim.ragdoll_manager = root.AddComponent<RagdollManager>();

                bool prone = stance == SoldierPose.Prone, crouch = stance == SoldierPose.Crouch;
                anchor = root.transform.position + Vector3.up * (prone ? .2f : crouch ? .55f : .95f);
                // Local X points right, Y toward the head and Z out of the chest.
                // At heading 90 prone, these axes point along -Z, +X and -Y respectively.
                var basis = root.transform.rotation * (prone ? Quaternion.AngleAxis(90f, Vector3.right) : Quaternion.identity);
                Rigidbody Make(string name, Transform parent, Vector3 offset)
                {
                    var go = new GameObject(name);
                    go.transform.parent = parent;
                    var body = go.AddComponent<Rigidbody>();
                    body.position = anchor + basis * offset;
                    body.rotation = basis;
                    return body;
                }
                Rigidbody Bone(string name, Transform parent, Vector3 offset, HumanBodyBones slot, BodyPartType type)
                {
                    var body = Make(name, parent, offset);
                    if (!generic)
                    {
                        var part = body.gameObject.AddComponent<BodyPart>();
                        part.unit = victim;
                        part.bodyPart = type;
                        animator.bones[slot] = body.transform;
                        manager.rigidbodyToAddList.Add(body.transform);
                    }
                    bones.Add(body);
                    return body;
                }

                hips = Bone("CenterHips_BJ", root.transform, Vector3.zero, HumanBodyBones.Hips, BodyPartType.auto_detect);
                manager.startBone = hips.transform;
                if (missing != "spine")
                    spine = Bone("CenterSpine2_BJ", hips.transform, new(0, .45f, 0), HumanBodyBones.Chest, BodyPartType.chest);
                var upper = spine?.transform ?? hips.transform;
                if (missing != "head")
                    head = Bone("CenterHead_BJ", upper, new(0, .71f, 0), HumanBodyBones.Head, BodyPartType.head);
                arm = Bone("LeftArm_BJ", upper, new(-.18f, .50f, 0), HumanBodyBones.LeftUpperArm, BodyPartType.arm_l);
                rightArm = Bone("RightArm_BJ", upper, new(.18f, .50f, 0), HumanBodyBones.RightUpperArm, BodyPartType.arm_r);
                Bone("LeftForeArm_BJ", arm.transform, new(-.24f, .23f, .07f), HumanBodyBones.LeftLowerArm, BodyPartType.arm_l);
                Bone("RightForeArm_BJ", rightArm.transform, new(.24f, .23f, .07f), HumanBodyBones.RightLowerArm, BodyPartType.arm_r);
                var left = Bone("LeftUpLeg_BJ", hips.transform, new(-.10f, -.04f, 0), HumanBodyBones.LeftUpperLeg, BodyPartType.leg_l);
                var right = Bone("RightUpLeg_BJ", hips.transform, new(.10f, -.04f, 0), HumanBodyBones.RightUpperLeg, BodyPartType.leg_r);
                float knee = crouch ? -.13f : -.47f, reach = crouch ? .42f : .02f;
                leftShin = Bone("LeftLeg_BJ", left.transform, new(-.14f, knee, reach), HumanBodyBones.LeftLowerLeg, BodyPartType.leg_l);
                rightShin = Bone("RightLeg_BJ", right.transform, new(.14f, knee, reach), HumanBodyBones.RightLowerLeg, BodyPartType.leg_r);
                arm.detectCollisions = false;
                gear = Make("Backpack", upper, new(0, .32f, -.15f));
                prop = Make("Holster", hips.transform, new(.18f, -.11f, 0));
                prop.isKinematic = true;
                if (!generic) manager.rigidbodyToAddList.Add(prop.transform);
                else animator.isHuman = false;
                if (missing == "manager") victim.ragdoll_manager = null;

                poseBeforeHit?.Invoke(this);
                victim.deathAction = () =>
                {
                    Check(victim.IsDead && victim.deathCount == 1 && Charge.Mode == Phase.Recovering &&
                        withdrawal.plays == 0 && player.m_Animator.fades == 0,
                        "Native death precedes both parts of the finisher");
                    Untouched("inside Kill");
                    victim.m_Animator = null;
                    manager.ragdollized = !delayed;
                };
                var target = Body(victim, 1.8f);
                if (stance != SoldierPose.Idle)
                    target.transform.position = root.transform.position + Vector3.up * (stance == SoldierPose.Prone ? .22f : .72f);
                Physics.world = new[] { target };
                Frame(dt: .1f);
                Check(victim.IsDead && victim.deathCount == 1 && DamageFeedback.count == 1,
                    "The native kill and feedback are immediate before either rig starts moving");
                bool fallback = missing == "manager";
                Check(withdrawal.plays == (fallback && first ? 1 : 0) &&
                    player.m_Animator.fades == (fallback && !first ? 1 : 0),
                    fallback ? "No manager retains the original withdrawal" :
                    "Give the victim time to turn before starting the attacker's stab");
                Charge.TickCorpse(false);
            }

            private void GearUntouched()
            {
                Check(!gear.isKinematic && gear.detectCollisions && gear.moves + gear.rotations + gear.wakes == 0 &&
                    prop.isKinematic && prop.detectCollisions && prop.moves + prop.rotations + prop.wakes == 0,
                    "Unlisted gear and an already kinematic prop keep their own physics");
            }
            public void Untouched(string reason)
            {
                foreach (var b in bones)
                    Check(!b.isKinematic && b.detectCollisions == (b != arm) && b.moves + b.rotations + b.wakes == 0,
                        "Native body untouched " + reason + " on " + b.transform.name);
                GearUntouched();
            }
            public void Held()
            {
                foreach (var b in bones)
                    Check(b.isKinematic && !b.detectCollisions, "Hold only the victim's " + b.transform.name);
                GearUntouched();
            }
            public void Released(string reason)
            {
                foreach (var b in bones)
                    Check(!b.isKinematic && b.detectCollisions == (b != arm) && b.wakes == 1,
                        "Restore original physics after " + reason + " on " + b.transform.name);
                Check(Plugin.Ready && victim.IsDead && victim.deathCount == 1 && DamageFeedback.count == 1,
                    "No extra death or feedback after " + reason);
                GearUntouched();
            }
        }

        private static void CorpseTests()
        {
            void Steps(int count)
            {
                for (int i = 0; i < count; ++i)
                {
                    Frame(dt: Time.fixedDeltaTime, moving: false);
                    Time.inFixedTimeStep = true;
                    Charge.CorpseHost.FixedUpdate();
                    Time.inFixedTimeStep = false;
                    Charge.CorpseHost.LateUpdate();
                }
            }

            foreach (bool first in new[] { true, false })
            {
                var rig = new CorpseRig(first);
                Steps(31); // .62 s, the blade is planted after a 90-degree turn.
                rig.Released("planted blade");
                Check(player.fpsManager.activeOverrides.Count == (first ? 2 : 1) &&
                    player.m_Animator.state == (first ? Animator.Strafe : Animator.Stab) &&
                    canShoot && !canSprint, "Only the active view plays the stab at full extension");
                Check((rig.hips.position - rig.anchor).magnitude < .04f && rig.arm.moves > 0,
                    "Hips stay planted and the arm travels with the upper body");
                Check(rig.head.transform.forward.z < -.05f, "Head turns toward the attacker");

                Pause.paused = true;
                Time.timeScale = 0;
                Frame(dt: 3f, moving: false);
                Charge.TickCorpse(false);
                rig.Released("pause after strike");
                Pause.paused = false;
                Time.timeScale = 1;
                Steps(25); // 1.12 s plus the paused wall-clock interval.
                rig.Released("end of withdrawal");
                Check(!Logged("Withdrawal ended"), "Pause preserves the remaining pullback");
                Steps(4);
                rig.Released("1.16 s of unpaused gameplay");
                Check(Charge.Mode == Phase.Recovering && !canSprint &&
                    player.fpsManager.activeOverrides.Count == 1 && forwardAxis == 1,
                    "Release movement and the attacker's layer, keep the original winded timer");
            }

            TurnTests(Steps);
            TurnTimingTests(Steps);
            ImpactHandoffTests(Steps);
            ImpactMotionTests(Steps);
            FpsAimTests(Steps);
            ExecutionTests(Steps);

            foreach (string reason in new[] { "death", "injury", "controller", "battle", "soldier" })
            {
                var rig = new CorpseRig();
                Steps(21);
                rig.Held();
                switch (reason)
                {
                    case "death": player.Kill(); break;
                    case "injury": player.IsInjured = true; break;
                    case "controller": PlayerController.currentController = new PlayerController(); break;
                    case "battle": BattleManager.instance = new BattleManager(); break;
                    case "soldier": Soldier.local = new Soldier(); break;
                }
                // No further PlayerController.Update call is guaranteed on death.
                Charge.TickCorpse(false);
                rig.Released(reason);
            }

            var late = new CorpseRig(delayed: true);
            Steps(4);
            late.Untouched("before native ragdoll");
            late.manager.ragdollized = true;
            Steps(4);
            late.Held();
            Steps(52); // 1.20 s after contact, still less than 1.16 s after capture.
            late.Released("delayed strike");
            Check(!Logged("Withdrawal ended"), "Delayed acquisition shifts the independent player tail");
            Steps(5);
            late.Released("delayed native ragdoll");

            var stale = new CorpseRig(delayed: true);
            Steps(15);
            stale.manager.ragdollized = true;
            Steps(5);
            stale.Untouched("after the capture window closed");

            foreach (string missing in new[] { "manager", "spine", "head" })
            {
                var incomplete = new CorpseRig(missing: missing);
                Steps(15);
                incomplete.Untouched("without " + missing);
            }

            var failure = new CorpseRig();
            Steps(5);
            failure.Held();
            failure.arm.throwOnMove = true;
            Steps(2);
            failure.Released("failure moving a later limb");

            var generic = new CorpseRig(generic: true);
            Steps(23);
            generic.Held();
            Check(generic.head.moves > 0 && generic.head.transform.forward.z < -.05f,
                "Named ER2 bones work without a humanoid avatar, body part hints or a live animator");
            Charge.ControllerOff(pc);
            generic.Released("controller disabled");

            var watchdog = new CorpseRig();
            watchdog.Held();
            for (int i = 0; i < 12; ++i) Frame(moving: false);
            watchdog.Released("independent pose driver missing");

            foreach (var reason in new[] { "reused", "manager changed", "native reset" })
            {
                var rig = new CorpseRig();
                Steps(8);
                rig.Held();
                int moves = rig.head.moves;
                if (reason == "reused") { rig.victim.IsDead = false; rig.victim.IsAlive = true; }
                if (reason == "manager changed") rig.victim.ragdoll_manager = new RagdollManager();
                if (reason == "native reset") rig.manager.ragdollized = false;
                // ER2 has taken the body back and set its own collision preferences.
                rig.arm.detectCollisions = true;
                Pause.paused = true;
                Charge.CorpseHost.LateUpdate();
                Pause.paused = false;
                Steps(4);
                Check(rig.head.moves == moves && rig.head.wakes == 0 && rig.arm.detectCollisions &&
                    rig.arm.isKinematic, "Leave reclaimed bodies alone after " + reason);
            }

            var rest = BepInEx.Config.timings["WindedSeconds"];
            float previous = rest.Value;
            rest.Value = .5f;
            var fast = new CorpseRig();
            Steps(35);
            fast.Released("short winded timer");
            Check(canSprint && Charge.Mode == Phase.Ready, "Short recovery is independent of the pose");
            Physics.world = Array.Empty<Collider>();
            Begin();
            fast.Released("next charge during previous pose");
            rest.Value = previous;
            Charge.Reset();
            FPSAnimationCollection.fps_anims.Clear();
        }
    }
}
