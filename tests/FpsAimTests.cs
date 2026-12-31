using System;
using UnityEngine;
using Pipeline = UnityEngine.Rendering.RenderPipelineManager;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void FpsAimTests(Action<int> steps)
        {
            var camera = ResourcesManager.mainCamera;
            try
            {
                // Camera right must stay screen-relative under yaw, pitch and roll.
                var eye = new GameObject("Eye").transform;
                eye.position = new Vector3(704f, 21f, -138f);
                foreach (float yaw in new[] { 0f, 90f, 165f, -90f })
                {
                    eye.rotation = Quaternion.AngleAxis(yaw, Vector3.up) *
                        Quaternion.AngleAxis(18f, Vector3.right) * Quaternion.AngleAxis(-7f, Vector3.forward);
                    var right = eye.rotation * Vector3.right;
                    var up = eye.rotation * Vector3.up;
                    var bore = Quaternion.AngleAxis(-11f, up) * eye.forward;
                    foreach (float x in new[] { .051f, -.097f })
                    for (int frame = -13; frame <= 0; ++frame)
                    {
                        float time = frame * .01f;
                        var target = eye.position + eye.forward * 1.35f + right * x - .20f * up;
                        var start = eye.position + eye.forward * .28f - right * .045f;
                        var center = eye.position + eye.forward * .55f + right * .085f;
                        var aim = (target - center).normalized;
                        var offset = .06f * bore + .02f * right;
                        float reach = Charge.SampleStroke(time).Reach;
                        var swing = Charge.CenterFpsStroke(eye, time, reach, offset, bore, ref start, ref center, ref aim);
                        var point = start + (center + aim * .16f - start) * reach + swing * offset;
                        Check(Math.Abs(Vector3.Dot(point - eye.position, right)) < .0002f &&
                            Math.Abs(Vector3.Dot(swing * bore, right)) < .0002f && Vector3.Dot(aim, up) < -.1f,
                            $"Drive stays in the screen's vertical plane at {yaw} deg, x={x}, t={time}");
                    }
                }

                // A detached world muzzle reproduces the view-axis fallback
                // from the playtest. Keep a separate marker on the simulated
                // weapon so we can still compare its projected direction.
                float Sample(bool first, bool useCamera, bool measured, SoldierPose pose, float yaw = 0f)
                {
                    var rig = new CorpseRig(first: first, stance: pose);
                    AttachAimRig(player, first, true);
                    var slot = player.handHeldItemPos;
                    var point = slot.position;
                    var left = AttachStandingArm(player.leftArm, true, first);
                    var right = AttachStandingArm(player.rightArm, false, first);
                    if (!first)
                    {
                        slot.parent = right;
                        slot.position = point;
                        slot.rotation = Quaternion.identity;
                    }
                    var muzzle = player.gun.firePos;
                    if (!measured) player.gun.firePos = new GameObject("WorldMuzzle").transform;
                    var lens = player.cameraPosition.gameObject.AddComponent<Camera>();
                    ResourcesManager.mainCamera = useCamera ? lens : null;
                    if (yaw != 0f) player.fpsManager.WeaponJNT.rotation = Quaternion.AngleAxis(yaw, Vector3.up);
                    var rest = muzzle.position;
                    var muzzleRotation = muzzle.rotation;
                    var hands = right.position - left.position;
                    var origin = player.transform.position;
                    void Render()
                    {
                        if (first) Charge.AimFirstPerson(player.fpsManager);
                        else Charge.AimThirdPerson(player);
                    }
                    steps(pose == SoldierPose.Idle ? 30 : 52);
                    Render();
                    rig.Released("visual calibration");
                    var held = muzzle.position;
                    float x = (held + muzzle.forward * .28f - lens.transform.position).x;
                    Check((player.transform.position - origin).sqrMagnitude == 0 &&
                        Quaternion.Angle(lens.transform.rotation, Quaternion.identity) < .05f &&
                        ((right.position - left.position) - muzzle.rotation * Quaternion.Inverse(muzzleRotation) * hands).magnitude < .003f &&
                        !Logged("fallback to stock alignment"), "Both hands follow the rifle without rotating the view");
                    if (pose == SoldierPose.Idle)
                        Check(Logged("FPS path impact") == (first && useCamera && !measured),
                            "Correction only on the unmeasured first-person rig");
                    steps(5);
                    Render();
                    Check((held - muzzle.position).magnitude < .003f,
                        "Corrected rifle remains planted through shoulder follow-through");
                    steps(25);
                    Check((muzzle.position - rest).magnitude < .001f && DamageFeedback.count == 1 &&
                        rig.victim.deathCount == 1, "Recover cleanly without changing hit registration");
                    return x;
                }

                foreach (var pose in new[] { SoldierPose.Idle, SoldierPose.Crouch, SoldierPose.Prone })
                {
                    float before = Sample(true, false, false, pose);
                    float after = Sample(true, true, false, pose);
                    Console.WriteLine($"Simulated {pose} FPS marker lateral movement {before:F3}m to {after:F3}m.");
                    if (pose == SoldierPose.Idle)
                        Check(after > before && Math.Abs(after) < Math.Abs(before), "Standing marker moves toward center");
                    else
                        Check(Math.Abs(after - before) < .001f, "Avoid pushing right-side low targets farther right");
                }
                float tilted = Sample(true, false, false, SoldierPose.Idle, -7f);
                float adjusted = Sample(true, true, false, SoldierPose.Idle, -7f);
                Console.WriteLine($"Simulated left-angled FPS marker {tilted:F3}m to {adjusted:F3}m.");
                Check(adjusted > tilted + .045f && Math.Abs(adjusted) < .003f,
                    "A visibly left-angled weapon gets a stronger correction");
                // Simulate the logged off-center contacts with an animated
                // weapon joint. Check the complete articulated solve, including
                // the arm limits and the rendered marker, throughout the drive.
                foreach (float x in new[] { .051f, -.097f })
                {
                    var rig = new CorpseRig();
                    AttachAimRig(player, true, true);
                    AttachStandingArm(player.leftArm, true, true);
                    AttachStandingArm(player.rightArm, false, true);
                    var lens = ResourcesManager.mainCamera = player.cameraPosition.gameObject.AddComponent<Camera>();
                    lens.transform.position -= x * Vector3.right;
                    var visible = player.gun.firePos;
                    player.gun.firePos = new GameObject("OtherMuzzle").transform;
                    var joint = player.fpsManager.WeaponJNT;
                    float peakError = 0f, depth = 0f;
                    for (int i = 1; i <= 35; ++i)
                    {
                        steps(1);
                        joint.rotation = Quaternion.AngleAxis(-5f - i * .2f, Vector3.up);
                        Charge.AimFirstPerson(player.fpsManager);
                        Pipeline.Begin(lens);
                        if (i >= 24)
                        {
                            var point = visible.position + visible.forward * .28f - lens.transform.position;
                            peakError = Math.Max(peakError, Math.Abs(point.x));
                            Check(Math.Abs(visible.forward.x) < .001f &&
                                (i > 30 || point.z > depth), $"Straight advance at {x}m on frame {i}");
                            depth = point.z;
                        }
                        Pipeline.End(lens);
                    }
                    Check(peakError < .003f && Logged("FPS path drive") && Logged("FPS path impact") &&
                        Logged("FPS render muzzle under anchor=False") && !Logged("fallback to stock alignment"),
                        $"Centered through reach limits and plant, max lateral error={peakError:F4}m");
                    Console.WriteLine($"Simulated FPS drive at chest offset {x:F3}m, max lateral error {peakError:F4}m.");
                    steps(26);
                    rig.Released("centered stroke");
                }
                foreach (var (first, measured) in new[] { (false, false), (false, true), (true, true) })
                    Check(Math.Abs(Sample(first, true, measured, SoldierPose.Idle) -
                        Sample(first, false, measured, SoldierPose.Idle)) < .001f,
                        "TPS and rigs with a measured muzzle retain the chest alignment");

                foreach (bool matched in new[] { false, true })
                {
                    // An unparented world gun may follow the hands separately.
                    // Use the muzzle only with a corresponding support grip.
                    var rig = new CorpseRig();
                    AttachAimRig(player, true, true);
                    var left = AttachStandingArm(player.leftArm, true, true);
                    AttachStandingArm(player.rightArm, false, true);
                    var lens = ResourcesManager.mainCamera = player.cameraPosition.gameObject.AddComponent<Camera>();
                    var slot = player.fpsManager.WeaponJNT_generic;
                    slot.rotation = Quaternion.AngleAxis(-9f, Vector3.up);
                    var gun = player.gun;
                    gun.genericSlot = true;
                    var before = gun.transform.position;
                    gun.transform.parent = null;
                    gun.transform.position = before;
                    gun.transform.rotation = slot.rotation;
                    var support = gun.leftHandHoldPosition;
                    support.parent = gun.transform;
                    support.position = left.position + (matched ? Vector3.zero : Vector3.right);
                    var point = gun.firePos.position;
                    var axis = gun.firePos.forward;
                    steps(21);
                    Charge.AimFirstPerson(player.fpsManager);
                    steps(9);
                    Charge.AimFirstPerson(player.fpsManager);
                    Check(Logged(matched ? "source=grip-matched muzzle" : "source=FPS joint") &&
                        Logged("slot=GenericWeapon") && Math.Abs(slot.forward.x) < .001f &&
                        (gun.firePos.position - point).sqrMagnitude < 1e-8f &&
                        (gun.firePos.forward - axis).sqrMagnitude < 1e-8f,
                        "Center the selected FPS slot while reading the separate gun only");
                    steps(30);
                    rig.Released("generic weapon slot");
                }
                FpsRenderTests(steps);
            }
            finally { ResourcesManager.mainCamera = camera; }
        }
    }
}
