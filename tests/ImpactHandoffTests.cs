using System;
using BepInEx.Logging;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void ImpactHandoffTests(Action<int> steps)
        {
            static int Sounds() => ManualLogSource.Entries.FindAll(line =>
                line.StartsWith("Hit audio #") && line.Contains(" submitted ")).Count;
            static int Strikes() => ManualLogSource.Entries.FindAll(line =>
                line.StartsWith("Finisher strike ")).Count;
            static void Render()
            {
                if (player.fps) Charge.AimFirstPerson(player.fpsManager);
                else Charge.AimThirdPerson(player);
            }

            var savedCamera = ResourcesManager.mainCamera;
            try
            {
                // Isolate the flinch from running momentum. In this fixture
                // the player is toward -Z, regardless of the starting yaw.
                foreach (var pose in new[] { SoldierPose.Idle, SoldierPose.Crouch })
                {
                    var rig = new CorpseRig(stance: pose, heading: 90f,
                        poseBeforeHit: r => r.victim.velocity = Vector3.zero);
                    var elbow = rig.bones.Find(b => b.transform.name == "LeftForeArm_BJ");
                    int turn = pose == SoldierPose.Idle ? 14 : 34;
                    int strike = pose == SoldierPose.Idle ? 30 : 52;
                    steps(turn);
                    var start = rig.spine.position;
                    var neck = rig.head.position - start;
                    float chin = rig.head.transform.forward.y;
                    float pitch = rig.spine.transform.forward.y;
                    float height = elbow.position.y - rig.arm.position.y;
                    steps(strike - turn - 1);
                    rig.Held();
                    var tucked = rig.head.position - rig.spine.position;
                    float retreat = rig.spine.position.z - start.z;
                    float rise = elbow.position.y - rig.arm.position.y - height;
                    Check(retreat > .01f && retreat < .065f && rig.spine.transform.forward.y > pitch + .04f,
                        $"Upper body recoils within reach in {pose}, retreat={retreat:F3}m");
                    Check(tucked.z < neck.z - .01f && rig.head.transform.forward.y < chin - .10f &&
                        Math.Abs(tucked.magnitude - neck.magnitude) < .001f,
                        $"Chin tucks toward player as shoulders move away in {pose}, neck travel={neck.z - tucked.z:F3}m");
                    Check(rise > .025f, $"Defensive forearm rises in {pose}, lift={rise:F3}m");
                    steps(1);
                    rig.Released("at the end of the flinch " + pose);
                    Check(Logged("head forward relative to spine=") && Logged("chest back="),
                        $"Log the measured flinch on handoff for {pose}");
                    steps(30);
                }

                foreach (bool first in new[] { true, false })
                foreach (var pose in new[] { SoldierPose.Idle, SoldierPose.Crouch, SoldierPose.Prone })
                {
                    string label = $"{pose} {(first ? "FPS" : "TPS")}";
                    var rig = new CorpseRig(first: first, stance: pose);
                    AttachAimRig(player, first, articulated: true);
                    var item = player.handHeldItemPos;
                    var point = item.position;
                    AttachStandingArm(player.leftArm, true, first);
                    var hand = AttachStandingArm(player.rightArm, false, first);
                    if (!first)
                    {
                        item.parent = hand;
                        item.position = point;
                        item.rotation = Quaternion.identity;
                    }
                    ResourcesManager.mainCamera = player.cameraPosition.gameObject.AddComponent<Camera>();
                    var muzzle = player.gun.firePos;
                    var rest = muzzle.position;
                    int impact = pose == SoldierPose.Idle ? 30 : 52;
                    steps(impact - 12);
                    var chest = rig.spine.position + .15f * (rig.head.position - rig.spine.position);
                    steps(8);
                    var skull = rig.head.position;
                    var arm = rig.arm.rotation;
                    var head = rig.head.rotation;
                    var torso = rig.spine.rotation;
                    steps(3);
                    rig.Held();
                    Check((rig.head.position - skull).magnitude > .0005f ||
                        Quaternion.Angle(rig.arm.rotation, arm) > .1f ||
                        Quaternion.Angle(rig.head.rotation, head) > .1f ||
                        Quaternion.Angle(rig.spine.rotation, torso) > .1f,
                        $"Receiver keeps reacting during the final approach in {label}");
                    if (pose == SoldierPose.Idle)
                        Check((rig.spine.position + .15f * (rig.head.position - rig.spine.position) - chest).magnitude > .003f,
                            $"Standing chest continues moving after turning in {label}");
                    Check(Strikes() == 0 && Sounds() == 0, $"No early impact in {label}");
                    Check(rig.spine.velocity.sqrMagnitude == 0 && rig.hips.velocity.sqrMagnitude == 0,
                        $"No push before impact in {label}");

                    steps(1);
                    Render();
                    rig.Released("impact frame " + label);
                    float speed = pose == SoldierPose.Idle ? 1.2f : pose == SoldierPose.Crouch ? .78f : 0f;
                    Check((rig.spine.velocity - speed * Vector3.forward).magnitude < .001f &&
                        (rig.hips.velocity - (speed / 3f) * Vector3.forward).magnitude < .001f &&
                        Logged("added speed chest=") == (speed > 0f),
                        $"Transfer only horizontal speed at release in {label}");
                    Check(rig.bones.TrueForAll(b => b == rig.spine || b == rig.hips || b.velocity.sqrMagnitude == 0) &&
                        rig.prop.velocity.sqrMagnitude == 0 && rig.gear.velocity.sqrMagnitude == 0,
                        $"Leave head, limbs and equipment to native physics in {label}");
                    var planted = muzzle.position;
                    Check(Strikes() == 1 && Sounds() == 1 && (planted - rest).magnitude > .025f,
                        $"Ragdoll, strike and sound coincide while the rifle stays extended in {label}");
                    var writes = rig.bones.ConvertAll(b => b.moves + b.rotations);

                    // Simulate a falling body that is immediately removed or
                    // recycled. The rifle must still aim at the old impact.
                    rig.spine.position += Vector3.right * 3f;
                    rig.head.position -= Vector3.up;
                    rig.spine.velocity = rig.hips.velocity = Vector3.zero;
                    if (first) rig.victim.destroyed = true;
                    else rig.victim.ragdoll_manager = new RagdollManager();
                    steps(5);
                    Render();
                    Check((muzzle.position - planted).magnitude < .003f && !Logged("Withdrawal ended"),
                        $"Released body cannot drag or cancel the rifle in {label}");
                    steps(15);
                    Render();
                    Check(!Logged("Withdrawal ended") && (muzzle.position - planted).magnitude > .02f,
                        $"Independent pullback after despawn in {label}");
                    steps(10);
                    Check(Logged("Withdrawal ended") && (muzzle.position - rest).magnitude < .001f &&
                        Strikes() == 1 && Sounds() == 1, $"Finish once after despawn in {label}");
                    Check(rig.spine.velocity.sqrMagnitude == 0 && rig.hips.velocity.sqrMagnitude == 0,
                        $"No repeated push after release in {label}");
                    for (int i = 0; i < rig.bones.Count; ++i)
                        Check(rig.bones[i].moves + rig.bones[i].rotations == writes[i] && rig.bones[i].wakes == 1,
                            $"No scripted body writes or second wake after the impact in {label}");
                }

                foreach (var (incoming, expected) in new[] { (.8f, 1.2f), (2f, 2f), (-2f, -.8f), (-6f, -6f) })
                {
                    var rig = new CorpseRig();
                    steps(29);
                    rig.spine.velocity = new Vector3(.4f, -.5f, incoming);
                    rig.spine.angularVelocity = Vector3.right;
                    rig.hips.velocity = new Vector3(.2f, -.35f, .7f);
                    steps(1);
                    rig.Released("moving ragdoll");
                    Check((rig.spine.velocity - new Vector3(.4f, -.5f, expected)).magnitude < .001f &&
                        (rig.spine.angularVelocity - Vector3.right).sqrMagnitude == 0 &&
                        (rig.hips.velocity - new Vector3(.2f, -.35f, .7f)).sqrMagnitude == 0,
                        $"Bound the chest push and preserve existing motion at {incoming} m/s");
                    steps(30);
                }

                foreach (string reason in new[] { "interrupted", "reclaimed", "partial release" })
                {
                    var rig = new CorpseRig();
                    steps(29);
                    if (reason == "interrupted") player.Kill();
                    else if (reason == "reclaimed") rig.victim.ragdoll_manager = new RagdollManager();
                    else rig.leftShin.isKinematic = false;
                    steps(2);
                    Check(rig.spine.velocity.sqrMagnitude == 0 && rig.hips.velocity.sqrMagnitude == 0 &&
                        !Logged("added speed chest="), $"Skip impact push for {reason}");
                }

                foreach (bool death in new[] { true, false })
                {
                    var rig = new CorpseRig();
                    steps(31);
                    rig.Released("before interruption of the pullback");
                    int moves = rig.head.moves;
                    Check(player.fpsManager.activeOverrides.Count == 2, "Pullback remains active after handoff");
                    if (death) player.Kill();
                    Frame(moving: false, action: death ? null : GameInput.Reload);
                    Charge.CorpseHost.LateUpdate();
                    Check(player.fpsManager.activeOverrides.Count == 1 &&
                        rig.head.moves == moves && Strikes() == 1 && Sounds() == 1,
                        "Death or reload interrupts only the outstanding player animation");
                    rig.Released("after interruption of the pullback");
                }
            }
            finally { ResourcesManager.mainCamera = savedCamera; }
        }
    }
}
