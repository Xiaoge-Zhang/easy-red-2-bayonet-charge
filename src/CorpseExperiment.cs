using System;
using System.Collections.Generic;
using UnityEngine;

namespace ER2BayonetCharge
{
    // Kept alive by BepInEx even if the player controller stops updating on death.
    public sealed class CorpseDriver : MonoBehaviour
    {
        public CorpseDriver(IntPtr ptr) : base(ptr) { }
        public void FixedUpdate()
        {
            if (this != Charge.CorpseHost) return;
            // Undo the last rendered torso bend before the physics simulation.
            Charge.RestoreFinisherAim();
            Charge.TickCorpse(true);
        }
        public void LateUpdate() { if (this == Charge.CorpseHost) Charge.TickCorpse(false); }
        public void OnDisable()
        {
            if (this != Charge.CorpseHost) return;
            Charge.ReleaseCorpse("driver disabled");
            Charge.CorpseHost = null;
        }
    }

    internal static partial class Charge
    {
        internal static CorpseDriver CorpseHost;
        private static CorpsePose corpse;
        private static int lastCorpseTick;

        private static CorpsePose PrepareCorpse(Soldier attacker, Soldier victim, SoldierPose pose)
        {
            if (!CorpseHost) return null;
            try { return new CorpsePose(attacker, victim, pose, battleId); }
            catch (Exception e) { Plugin.Info("Corpse test skipped before contact. " + e.Message); return null; }
        }

        // The only entry is after Kill returned with a confirmed death.
        private static void BeginCorpse(CorpsePose pending)
        {
            if (pending == null) return;
            ReleaseCorpse("next contact");
            corpse = pending;
            TickCorpse(false);
            if (corpse != null && !corpse.HasManager) ReleaseCorpse("no manager on dead soldier");
        }

        internal static void ReleaseCorpse(string reason)
        {
            var old = corpse;
            corpse = null;
            old?.Release(reason);
            if (old != null && old == execution) EndWithdrawal(reason, reason == "timer");
        }

        internal static void TickCorpse(bool physics)
        {
            var action = corpse;
            if (action == null) return;
            try
            {
                lastCorpseTick = Time.frameCount;
                if (!Plugin.Ready || !CorpseHost || !Solo(out int scene) || action.Scene != scene)
                    ReleaseCorpse("battle ended or changed");
                else if (!OnFoot(action.Attacker) || action.Attacker != owner)
                    ReleaseCorpse("attacker died or unavailable");
                else if (!action.ReleasedAtStrike && !action.SameBody)
                    ReleaseCorpse("victim or rig reclaimed");
                else if (Pause.IsPaused() || Time.timeScale <= 0)
                    action.PauseClock();
                else if (!controller || controller != PlayerController.currentController ||
                    Soldier.CurrentControlledSoldierOrNull() != action.Attacker)
                    ReleaseCorpse("control changed");
                else
                {
                    string reason = action.Advance(physics);
                    if (reason == null) return;
                    // A delayed native death sometimes provides a manager but
                    // never supplies the three usable joints. Keep one impact.
                    bool fallback = action == execution && !action.Paired && action.SameBody && CanWithdraw();
                    if (fallback) execution = null;
                    ReleaseCorpse(reason);
                    if (fallback) ResumeUnpaired();
                }
            }
            catch (Exception e)
            {
                // Never take the charge, kill feedback or other mods down with this experiment.
                ReleaseCorpse("failed " + e.GetType().Name + " " + e.Message);
            }
        }
    }

    internal sealed partial class CorpsePose
    {
        private const float AcquireWindow = .18f;
        internal readonly int Scene;
        internal readonly Soldier Attacker;
        private readonly Soldier victim;
        private readonly SoldierPose stance;
        private readonly Vector3 front, toward, attackerPoint, ground;
        private readonly Transform hipHint, spineHint, chestHint, upperHint, headHint, leftHint, rightHint;
        private readonly List<Bone> bones = new();
        private RagdollManager manager;
        private Transform root;
        private Bone hips, spine, head;
        private float started, pauseAt = -1;
        private bool holding, measured, midTurn;
        private string missing = "waiting for native ragdoll";

        // Reading the living rig is optional. The experiment never sets animator state,
        // keeps the victim alive, defers Kill or asks the game to ragdoll a second time.
        internal CorpsePose(Soldier attacker, Soldier target, SoldierPose pose, int scene)
        {
            Attacker = attacker;
            Scene = scene;
            victim = target;
            stance = pose;
            started = Time.time;
            front = Horizontal(target.transform.forward);
            toward = Horizontal(attacker.transform.position - target.transform.position);
            if (toward.sqrMagnitude < .01f) toward = Horizontal(-attacker.transform.forward);
            if (front.sqrMagnitude < .01f) front = toward;
            attackerPoint = attacker.transform.position + Vector3.up * ChargeState.TipHeight;
            var normal = target.m_GroundNormal.normalized;
            ground = normal.y > .75f ? normal : Vector3.up;
            if (stance == SoldierPose.Idle)
            {
                // Use the living soldier's last direction for a little upper
                // body follow-through. Don't transfer running speed to physics.
                try
                {
                    var v = target.GetCurrentVelocity();
                    v.y = 0f;
                    if (float.IsFinite(v.sqrMagnitude)) approachVelocity = v;
                }
                catch (Exception) { /* A stationary reaction needs no controller. */ }
            }
            try
            {
                var animator = target.m_Animator;
                if (animator && animator.isInitialized && animator.isHuman)
                {
                    hipHint = animator.GetBoneTransform(HumanBodyBones.Hips);
                    spineHint = animator.GetBoneTransform(HumanBodyBones.Spine);
                    chestHint = animator.GetBoneTransform(HumanBodyBones.Chest);
                    upperHint = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                    headHint = animator.GetBoneTransform(HumanBodyBones.Head);
                    leftHint = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    rightHint = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                }
            }
            catch (Exception e) { Plugin.Info("Corpse test using native bone names. " + e.Message); }
        }

        private static Vector3 Horizontal(Vector3 v) => new Vector3(v.x, 0, v.z).normalized;

        internal bool SameBody => victim && victim.IsDead && (!holding ||
            (manager && victim.ragdoll_manager == manager && manager.ragdollized &&
             root && hips.Node && hips.Node.IsChildOf(root)));
        internal bool HasManager => manager;
        internal bool ReleasedAtStrike { get; private set; }
        internal bool Paired => holding || ReleasedAtStrike;
        internal bool HasAimPoint => ReleasedAtStrike || (holding && SameBody);
        private Vector3 impactPoint;
        internal float TurnedAt { get; private set; } = -1f;
        internal bool TurnComplete => TurnedAt >= 0f;
        // One schedule per captured victim drives both views, cue, movement
        // and physics handoff. Preserve the original low-target schedule.
        internal float StrikeAt => stance == SoldierPose.Idle ? turnSeconds + Charge.FpsApproach : 1.04f;
        internal float FromStrike => Age - StrikeAt;
        internal float Age => Math.Max(0f, (pauseAt >= 0 ? pauseAt : Time.time) - started);
        internal SoldierPose Stance => stance;
        internal Vector3 Chest => ReleasedAtStrike ? impactPoint :
            spine.Body.position + (head.Body.position - spine.Body.position) * .15f;

        // Stop controlling the defeated soldier on the very same update as
        // the impact cue. Keep only a world-space aim point and the attack
        // clock for the remaining animation, even if ER2 recycles the body.
        internal void HandOffAtStrike()
        {
            if (!holding || ReleasedAtStrike) return;
            impactPoint = Chest;
            neckAtStrike = head.Body.position - spine.Body.position;
            Release("impact", atStrike: true);
            holding = false;
            ReleasedAtStrike = true;
        }

        internal void PauseClock()
        {
            if (pauseAt < 0) pauseAt = Time.time;
        }

        internal string Advance(bool physics)
        {
            float now = Time.time;
            if (pauseAt >= 0)
            {
                started += Math.Max(0, now - pauseAt);
                pauseAt = -1;
            }
            float age = now - started;
            if (!float.IsFinite(age) || age < -.2f) return "clock reset";
            if (age >= StrikeAt + Charge.WithdrawalSeconds - 1e-5f) return "timer";
            if (ReleasedAtStrike) return null;
            if (!holding)
            {
                if (age > AcquireWindow)
                {
                    if (manager && !manager.ragdollized)
                    {
                        var start = manager.startBone;
                        missing += $", root={(start ? start.name : "none")}, bodies=" +
                            (start ? start : victim.transform).GetComponentsInChildren<Rigidbody>(true).Length;
                    }
                    return missing;
                }
                manager = victim.ragdoll_manager;
                if (!manager) missing = "no manager on dead soldier";
                else if (!manager.ragdollized) missing = "native ragdoll flag stayed off";
                else if (TryMap())
                {
                    foreach (var b in bones) b.Hold();
                    holding = true;
                    started = now;
                    Plugin.Info($"Corpse test held {stance}, {bones.Count} bones, {hips.Name}/{spine.Name}/{head.Name}, " +
                        $"delay={age:F3}s, {TurnPlan()}");
                }
                return null;
            }
            if (!physics) return null;

            foreach (var b in bones)
                if (!b.Body || !b.Body.isKinematic || !b.Node.IsChildOf(hips.Node))
                    return "bone removed or reclaimed";
            if (!midTurn && age >= (stance == SoldierPose.Idle ? turnSeconds * .5f : .25f))
            {
                midTurn = true;
                ReadTurn("turning", age);
            }
            if (!measured && TurnComplete)
            {
                measured = true;
                chestAtTurn = Chest;
                neckAtTurn = head.Body.position - spine.Body.position;
                ReadTurn("facing", age);
            }
            Pose(age);
            // Even a slow render frame waits for the last pelvis/roll target
            // to be submitted in FixedUpdate before the thrust can begin.
            if (!TurnComplete && age >= turnSeconds) TurnedAt = age;
            return null;
        }

        private sealed class Bone
        {
            internal readonly Rigidbody Body;
            internal readonly Transform Node;
            internal readonly string Name;
            internal readonly Vector3 Position;
            internal readonly Quaternion Rotation;
            internal readonly bool Collisions;
            internal bool Upper, Back, Held;
            internal Bone Shoulder;
            internal Vector3 Next;
            internal Quaternion Motion;
            internal Quaternion Change => Body.rotation * Quaternion.Inverse(Rotation);

            internal Bone(Rigidbody body)
            {
                Body = body;
                Node = body.transform;
                Name = Node.name;
                Position = body.position;
                Rotation = body.rotation;
                Collisions = body.detectCollisions;
            }

            internal void Hold()
            {
                Held = true;
                Body.isKinematic = true;
                Body.detectCollisions = false;
            }
        }

        // The game builds physical parts at runtime. Use the manager for ownership
        // and the actual hips -> spine -> head chain to disambiguate duplicate names.
        // Map everything before changing anything. Never grab the soldier root or gun.
        private bool TryMap()
        {
            bones.Clear();
            hips = spine = head = null;
            root = manager.startBone;
            if (!root) root = hipHint ? hipHint : victim.transform;
            var bodies = root.GetComponentsInChildren<Rigidbody>(true);
            if (bodies.Length > 96) { missing = "unexpectedly large rig"; return false; }

            var assigned = manager.rigidbodyToAddList;
            var known = new HashSet<int>();
            if (assigned != null)
                for (int i = 0, n = Math.Min(96, assigned.Count); i < n; ++i)
                {
                    Transform t = assigned[i];
                    if (t) known.Add(t.GetInstanceID());
                }

            string sample = "";
            int dynamicCount = 0;
            for (int i = 0; i < bodies.Length; ++i)
            {
                var body = bodies[i];
                if (!body || body.transform == victim.transform) continue;
                if (i < 14) sample += " " + body.transform.name + (body.isKinematic ? "(K)" : "");
                if (body.isKinematic) continue;
                ++dynamicCount;
                var b = new Bone(body);
                var node = b.Node;
                var part = node.GetComponent<BodyPart>();
                var unit = part ? part.GetUnit() : null;
                if (unit && unit != victim) continue;
                bool pelvis = node == hipHint || b.Name is "CenterHips_BJ" or "Hips" or "Pelvis";
                bool skull = node == headHint || b.Name is "CenterHead_BJ" or "Head" ||
                    (unit && part.bodyPart == BodyPartType.head);
                bool back = node == spineHint || node == chestHint || node == upperHint ||
                    b.Name is "CenterSpine_BJ" or "CenterSpine1_BJ" or "CenterSpine2_BJ" or "Spine" or "Chest" ||
                    (unit && part.bodyPart == BodyPartType.chest);
                if (!pelvis && !skull && !back && !unit && !known.Contains(node.GetInstanceID()) &&
                    !(b.Name.EndsWith("_BJ", StringComparison.Ordinal) &&
                      (b.Name.StartsWith("Left", StringComparison.Ordinal) ||
                       b.Name.StartsWith("Right", StringComparison.Ordinal) || b.Name == "CenterNeck_BJ"))) continue;
                if (pelvis) hips = b;
                else if (skull) head = b;
                else if (back) b.Back = true;
                bones.Add(b);
            }

            if (hips != null && head != null && head.Node.IsChildOf(hips.Node))
            {
                // Lowest physical spine segment on this particular head's branch.
                foreach (var b in bones)
                    if (b.Back && b.Node.IsChildOf(hips.Node) && head.Node.IsChildOf(b.Node) &&
                        (spine == null || spine.Node.IsChildOf(b.Node))) spine = b;
            }
            if (spine == null)
            {
                missing = $"incomplete chain, root={root.name}, total={bodies.Length}, dynamic={dynamicCount}, " +
                    $"assigned={known.Count}, hips={hips?.Name}, head={head?.Name}, bones={sample}";
                return false;
            }
            bones.RemoveAll(b => !b.Node.IsChildOf(hips.Node));
            foreach (var b in bones)
            {
                float radius = (b.Position - hips.Position).sqrMagnitude;
                if (!float.IsFinite(radius) || radius > 4f)
                { missing = "invalid or stretched rig"; return false; }
                b.Upper = b.Node.IsChildOf(spine.Node);
            }
            return PlanTurn();
        }

        private static float Ease(float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        // Carry only the missing horizontal speed into free simulation. Keep
        // the game's sideways motion, fall and spin, and never counteract a
        // faster existing push. The added speed is itself bounded even for
        // a body moving toward the attacker.
        private static float TransferMomentum(Rigidbody body, Vector3 away, float speed)
        {
            var velocity = body.velocity;
            if (!float.IsFinite(velocity.sqrMagnitude) || velocity.sqrMagnitude > 16f) return 0f;
            float delta = Math.Clamp(speed - Vector3.Dot(velocity, away), 0f, speed);
            if (delta > 0f) body.velocity = velocity + away * delta;
            return delta;
        }

        internal void Release(string reason, bool atStrike = false)
        {
            if (ReleasedAtStrike) return;
            int restored = 0, errors = 0, reclaimed = 0;
            // The manager can recycle this hierarchy. Never impose the previous
            // death's collision settings or dynamic state on the next soldier.
            bool ours = false;
            try { ours = SameBody && manager && victim.ragdoll_manager == manager && manager.ragdollized; }
            catch (Exception) { ++errors; }
            foreach (var b in bones)
            {
                if (!b.Held) continue;
                b.Held = false;
                try
                {
                    if (!ours || !b.Body || !hips.Node || !b.Node.IsChildOf(hips.Node))
                    { ++reclaimed; continue; }
                }
                catch (Exception) { ++errors; continue; }
                try { b.Body.detectCollisions = b.Collisions; }
                catch (Exception) { ++errors; }
                try
                {
                    if (!b.Body.isKinematic) continue;
                    b.Body.isKinematic = false;
                    ++restored;
                    b.Body.WakeUp();
                }
                catch (Exception) { ++errors; }
            }
            string travel = atStrike && measured
                ? $", chest travel since turn={(impactPoint - chestAtTurn).magnitude:F3}m" : "";
            if (travel.Length > 0 && !Prone)
                travel += $", chest back={Vector3.Dot(chestAtTurn - impactPoint, goal):F3}m" +
                    $", head forward relative to spine={Vector3.Dot(neckAtStrike - neckAtTurn, goal):F3}m";
            // Only a regular strike on an intact rig gets a single push.
            // The frozen contact direction cannot follow later camera turns.
            // Let the chest lead the pelvis and leave a prone body grounded.
            if (atStrike && holding && ours && !Prone && restored == bones.Count &&
                errors == 0 && toward.sqrMagnitude > .99f && toward.sqrMagnitude < 1.01f)
            {
                try
                {
                    if (SameBody && head.Node.IsChildOf(spine.Node) &&
                        !spine.Body.isKinematic && !hips.Body.isKinematic)
                    {
                        float speed = Crouched ? .78f : 1.2f;
                        float chestPush = TransferMomentum(spine.Body, -toward, speed);
                        float hipPush = TransferMomentum(hips.Body, -toward, speed / 3f);
                        travel += $", added speed chest={chestPush:F3}m/s, hips={hipPush:F3}m/s";
                    }
                }
                catch (Exception) { ++errors; }
            }
            Plugin.Info($"Corpse test {(holding || restored > 0 ? "released" : "skipped")} {stance}, " +
                $"{reason}, elapsed={Time.time - started:F3}s, restored={restored}/{bones.Count}, reclaimed={reclaimed}, errors={errors}{travel}.");
        }
    }
}
