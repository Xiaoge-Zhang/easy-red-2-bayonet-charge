using System;
using UnityEngine;

namespace UnityEngine
{
    public class Camera : Component { }
    public partial class Transform
    {
        // Articulated attacker nodes inherit their parents' rigid transforms.
        // The physics fixture still records the victim's world-space poses.
        public bool relative;
        public Quaternion localRotation = Quaternion.identity;
        public Vector3 localPosition;
    }
}

public partial class FPSGunManager
{
    public Transform WeaponJNT_generic, WeaponJNT, FPSCamBone;
    public void LateUpdate() { }
}
public partial class Soldier
{
    public Transform spineRotPos, leftArm, rightArm, handHeldItemPos, cameraPosition;
    public void LateUpdate() { }
}
public partial class GenericGun { public Transform firePos; }
public static partial class ResourcesManager { public static Camera mainCamera; }

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static Transform AttachAimRig(Soldier unit, bool first, bool articulated = false)
        {
            var chest = unit.transform.position + Vector3.up * 1.30f;
            Transform Node(string name, Transform parent, Vector3 position)
            {
                var node = new GameObject(name).transform;
                node.parent = parent;
                node.relative = articulated && parent != unit.transform;
                node.position = position;
                return node;
            }

            var root = Node("RIGROOT_BJ", unit.transform, chest);
            var parent = !first && articulated ? Node("CenterSpine_BJ", root, chest - Vector3.up * .315f) : root;
            var pivot = Node(first ? "CenterSpine2_BJ" : "CenterSpine1_BJ", parent,
                !first && articulated ? chest - Vector3.up * .15f : chest);
            var camera = Node("Camera1stBone", root, chest + Vector3.up * .3f);
            unit.cameraPosition = camera;
            var shoulderRoot = !first && articulated ? Node("CenterSpine2_BJ", pivot, chest) : pivot;
            unit.leftArm = Node("LeftArm_BJ", Node("LeftShoulder_BJ", shoulderRoot, chest), chest - Vector3.right * .18f);
            unit.rightArm = Node("RightArm_BJ", Node("RightShoulder_BJ", shoulderRoot, chest), chest + Vector3.right * .18f);
            unit.spineRotPos = pivot;
            unit.handHeldItemPos = Node("Item", unit.rightArm, chest + Vector3.forward * .3f);
            var manager = unit.fpsManager;
            manager.transform = root;
            manager.WeaponJNT_generic = Node("GenericWeapon", pivot, chest + Vector3.forward * .3f);
            manager.WeaponJNT = Node("WeaponJNT", manager.WeaponJNT_generic, chest + Vector3.forward * .4f);
            manager.FPSCamBone = camera;
            var weapon = first ? manager.WeaponJNT : unit.handHeldItemPos;
            unit.gun.transform = Node("Gun", weapon, chest + Vector3.forward * .4f);
            unit.gun.firePos = Node("Muzzle", unit.gun.transform, chest + Vector3.forward);
            return pivot;
        }

        private static void AimTests(Action<int> steps)
        {
            static void Late(Soldier unit, bool first)
            {
                if (first) Charge.AimFirstPerson(unit.fpsManager);
                else Charge.AimThirdPerson(unit);
            }

            var savedCamera = ResourcesManager.mainCamera;
            try
            {
                foreach (bool first in new[] { true, false })
                foreach (var stance in new[] { SoldierPose.Idle, SoldierPose.Crouch, SoldierPose.Prone })
                {
                    var victim = new CorpseRig(first: first, stance: stance);
                    var pivot = AttachAimRig(player, first, articulated: true);
                    var lower = pivot.parent;
                    var upper = player.leftArm.parent.parent;
                    var muzzle = player.gun.firePos;
                    var camera = ResourcesManager.mainCamera = player.cameraPosition.gameObject.AddComponent<Camera>();
                    var eye = camera.transform.position;
                    var basePosition = player.transform.position;
                    var origin = upper.position;
                    var rest = muzzle.position;
                    var left = player.leftArm.position;
                    var right = player.rightArm.position;
                    // A 90-degree standing turn reaches impact at .60 s.
                    // Crouch and prone retain the 1.04 s clock.
                    int impactTick = stance == SoldierPose.Idle ? 30 : 52;
                    steps(impactTick - 18);
                    Late(player, first);
                    Check((muzzle.position - rest).magnitude < .001f, "Rifle waits for the turn");
                    steps(12); // 120 ms before impact
                    Late(player, first);
                    float early = (upper.position - origin).magnitude;
                    steps(2); // 80 ms before impact, the late reach diagnostic
                    Late(player, first);
                    steps(4); // impact
                    Late(player, first);
                    float advance = (upper.position - origin).magnitude;
                    var planted = muzzle.position;
                    Vector3 chest = victim.spine.position + .15f * (victim.head.position - victim.spine.position);
                    Vector3 tip = planted + muzzle.rotation * new Vector3(0, -.04f, .28f);
                    Vector3 aim = (chest - origin).normalized;
                    float extra = Vector3.Dot(tip - origin, aim) - new Vector3(0, -.04f, 1.28f).magnitude;
                    Check(advance > (first ? .279f : .11f) && advance < (first ? .481f : .16f) &&
                        early > .005f && early < advance * .65f,
                        $"Deeper final push for {stance}, FPS={first}, early={early:F4} final={advance:F4}");
                    Check(extra > (first ? .27f : .08f),
                        $"Bayonet reaches farther along the chest line for {stance}, FPS={first}, extra={extra:F3}m");
                    Check(Logged("estimated tip past chest=") && Logged("approach at ") && Logged("impact at "),
                        "Record the actual rendered approach and impact pose separately");
                    Check((camera.transform.position - eye).magnitude < .001f &&
                        (player.transform.position - basePosition).magnitude < .001f &&
                        Math.Abs((player.rightArm.position - player.leftArm.position).magnitude - (right - left).magnitude) < .001f &&
                        Math.Abs((muzzle.position - upper.position).magnitude - (rest - origin).magnitude) < .001f,
                        "Hands and rifle advance together without camera or player displacement");
                    if (!first)
                        Check(Math.Abs((upper.position - lower.position).magnitude - .315f) < .001f &&
                            Quaternion.Angle(lower.rotation, Quaternion.identity) > 20f,
                            "Waist leans with no change to spine length");
                    Charge.CorpseHost.FixedUpdate();
                    Check((muzzle.position - rest).magnitude < .001f && (upper.position - origin).magnitude < .001f,
                        "Revert visual-only pose before physics");
                    steps(5);
                    Late(player, first);
                    Check((muzzle.position - planted).magnitude < .001f, "No drift at full extension");
                    Charge.ControllerOff(pc);
                    victim.Released("articulated rig interrupted");
                    Check((muzzle.position - rest).magnitude < .001f && (upper.position - origin).magnitude < .001f,
                        "Both spine adjustments restore on controller loss");
                }
                foreach (bool first in new[] { true, false })
                foreach (var pose in new[] { SoldierPose.Crouch, SoldierPose.Prone })
                {
                    var victim = new CorpseRig(first: first, stance: pose);
                    var pivot = AttachAimRig(player, first);
                    var origin = pivot.position;
                    var other = new Soldier { fps = first, m_Animator = new Animator() };
                    other.fpsManager = new FPSGunManager { unit = other };
                    var otherPivot = AttachAimRig(other, first);
                    var camera = ResourcesManager.mainCamera = player.cameraPosition.gameObject.AddComponent<Camera>();
                    var eye = camera.transform.position;
                    var playerPosition = player.transform.position;

                    steps(52); // 1.04 s, the first planted frame
                    victim.Released("planted at the cached impact point");
                    Late(other, first);
                    Late(player, !first);
                    Check(Quaternion.Angle(otherPivot.rotation, Quaternion.identity) < .1f &&
                        Quaternion.Angle(pivot.rotation, Quaternion.identity) < .1f,
                        "Only the attacking soldier's active camera rig may aim");
                    Late(player, first);
                    Check(pivot.forward.y < -.01f && pivot.forward.z > 0f,
                        $"Aim the {(first ? "first" : "third")}-person spine down toward {pose}");
                    Check((camera.transform.position - eye).magnitude < .0001f &&
                        Quaternion.Angle(camera.transform.rotation, Quaternion.identity) < .1f &&
                        (player.transform.position - playerPosition).magnitude < .0001f &&
                        Quaternion.Angle(player.transform.rotation, Quaternion.identity) < .1f,
                        "Aim the hands and rifle without moving the camera or player");
                    if (!first)
                        Check((pivot.position - origin).magnitude < .0001f, "Keep the body spine attached");

                    steps(1);
                    Check(Quaternion.Angle(pivot.rotation, Quaternion.identity) < .1f &&
                        (pivot.position - origin).magnitude < .0001f,
                        "Restore the last visual adjustment before the next player update");
                    Late(player, first);
                    Check(pivot.forward.y < -.01f, "Pose remains available for the next rendered frame");
                    bool nativeChange = pose == SoldierPose.Prone;
                    if (nativeChange)
                    {
                        pivot.rotation = Quaternion.AngleAxis(25f, Vector3.up);
                        pivot.position = origin + Vector3.right * .03f;
                    }
                    var expectedRotation = nativeChange ? pivot.rotation : Quaternion.identity;
                    var expectedPosition = nativeChange ? pivot.position : origin;
                    Charge.ControllerOff(pc);
                    victim.Released("aimed attack interrupted");
                    Check(Quaternion.Angle(pivot.rotation, expectedRotation) < .1f &&
                        (pivot.position - expectedPosition).magnitude < .0001f,
                        "Clean up only the visual transform still owned by the finisher");
                }
            }
            finally { ResourcesManager.mainCamera = savedCamera; }
        }
    }
}
