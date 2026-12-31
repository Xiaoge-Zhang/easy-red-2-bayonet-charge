using System;
using UnityEngine;
using Pipeline = UnityEngine.Rendering.RenderPipelineManager;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void ImpactMotionTests(Action<int> steps)
        {
            static void LinkMotor(CorpseRig _)
            {
                player.m_controller.transform = player.transform;
                player.velocity = Vector3.forward * 4f;
            }
            var saved = ResourcesManager.mainCamera;
            try
            {
                foreach (var stance in new[] { SoldierPose.Idle, SoldierPose.Crouch, SoldierPose.Prone })
                foreach (bool first in new[] { true, false })
                {
                    var rig = new CorpseRig(first: first, stance: stance, poseBeforeHit: LinkMotor);
                    var lens = ResourcesManager.mainCamera = new Camera();
                    var mirror = new Camera();
                    var start = player.transform.position;
                    var normal = Quaternion.AngleAxis(23f, Vector3.up);
                    lens.transform.localRotation = normal;
                    var motor = player.m_controller;
                    int strike = stance == SoldierPose.Idle ? 30 : 52;
                    float distance = stance == SoldierPose.Idle ? .22f : stance == SoldierPose.Crouch ? .15f : .10f;
                    steps(4);
                    float firstPart = motor.total.z;
                    Check(firstPart > distance * .25f && firstPart < distance * .7f &&
                        !canSprint && forwardAxis == 0, "Begin a bounded step during the victim turn");
                    player.transform.rotation = Quaternion.AngleAxis(16f, Vector3.up);
                    steps(strike - 7);
                    float at60 = motor.total.z;
                    steps(2);
                    float at20 = motor.total.z;
                    Check(motor.total.z > firstPart && motor.total.z < distance && Pipeline.Subscribers == 0,
                        "Keep driving until the last frame without dipping early");
                    steps(1);
                    if (first)
                        Console.WriteLine($"Simulated {stance} step, last 60 ms {motor.total.z - at60:F4}m, " +
                            $"last 20 ms {motor.total.z - at20:F4}m, total {motor.total.z:F4}m.");
                    float terminal = motor.total.z - at60;
                    float expectedTravel = stance == SoldierPose.Idle ? .0726f :
                        stance == SoldierPose.Crouch ? .0295f : .0197f;
                    Check(Math.Abs(terminal - expectedTravel) < .001f && motor.total.z - at20 > terminal / 3f,
                        $"Accelerate the final step, preserving the low-target timing ({stance})");
                    rig.Released("planted after step " + stance);
                    Check((player.transform.position - start - Vector3.forward * distance).magnitude < .001f &&
                        Logged("Final step impact") && rig.victim.deathCount == 1 && DamageFeedback.count == 1,
                        $"One forward step and one contact for {stance}, actual={motor.total.z:F3}m");
                    int moves = motor.requests;
                    steps(3);
                    Pipeline.Begin(mirror);
                    Check(Quaternion.Angle(mirror.transform.localRotation, Quaternion.identity) < .01f &&
                        Quaternion.Angle(lens.transform.localRotation, normal) < .01f, "No dip on other cameras");
                    Pipeline.End(mirror);
                    Pipeline.Begin(lens);
                    var expected = first ? normal * Quaternion.AngleAxis(1.25f, Vector3.right) : normal;
                    Check(Quaternion.Angle(lens.transform.localRotation, expected) < .05f &&
                        (!first || lens.transform.forward.y < -.02f) && lens.transform.position.sqrMagnitude == 0 &&
                        Pipeline.Subscribers == (first ? 2 : 0), "Downward pitch only for the rendering FPS lens");
                    Pipeline.Begin(lens);
                    Pipeline.End(mirror);
                    Check(Quaternion.Angle(lens.transform.localRotation, expected) < .05f, "No stacking or unrelated reset");
                    Pipeline.End(lens);
                    Check(Quaternion.Angle(lens.transform.localRotation, normal) < .01f, "Return native view after render");
                    steps(3);
                    Pipeline.Begin(lens);
                    if (first) Check(lens.transform.forward.y > -.02f && lens.transform.forward.y < -.005f,
                        "Dip returns smoothly to neutral");
                    Pipeline.End(lens);
                    steps(6);
                    Check(Pipeline.Subscribers == 0 && motor.requests == moves && Logged("FPS impact dip rendered") == first,
                        "No motion during pullback, detach only the active FPS camera");
                    steps(20);
                }

                foreach (int rate in new[] { 24, 30, 60, 90, 144 })
                {
                    var rig = new CorpseRig(poseBeforeHit: LinkMotor);
                    var lens = ResourcesManager.mainCamera = new Camera();
                    float start = Time.time, physics = .02f, maximum = 0f;
                    for (int i = 1; i <= rate; ++i)
                    {
                        float savedTime = Time.time;
                        while (physics <= (float)i / rate + .00001f)
                        {
                            Time.time = start + physics;
                            Charge.CorpseHost.FixedUpdate();
                            physics += .02f;
                        }
                        Time.time = savedTime;
                        float previous = player.m_controller.total.z;
                        Frame(dt: 1f / rate, moving: false);
                        float advance = player.m_controller.total.z - previous;
                        Check(advance >= 0f && advance <= .07501f && (previous < .21999f || advance < .00002f),
                            $"No extra step or jump at {rate} Hz");
                        Charge.CorpseHost.LateUpdate();
                        Pipeline.Begin(lens);
                        maximum = Math.Max(maximum, -lens.transform.forward.y);
                        Pipeline.End(lens);
                        Check(lens.transform.forward.y == 0f, $"Restore pitch at {rate} Hz");
                    }
                    rig.Released("final step at " + rate + " Hz");
                    float moved = player.m_controller.total.z;
                    float pitch = MathF.Asin(maximum) * 180f / MathF.PI;
                    Check(Math.Abs(moved - .22f) < .002f && pitch > 1f && pitch <= 1.251f &&
                        Pipeline.Subscribers == 0, $"Step/dip at {rate}Hz, {moved:F3}m, {pitch:F2}deg");
                    Console.WriteLine($"Simulated {rate} Hz, final step {moved:F3}m, peak FPS dip {pitch:F2} deg.");
                }

                var close = new CorpseRig(poseBeforeHit: r =>
                {
                    LinkMotor(r);
                    player.velocity = Vector3.forward * 7.8f;
                });
                steps(31);
                close.Released("close hit");
                Check(Logged("Final step skipped, close contact") && player.m_controller.requests == 0,
                    "A very close hit requires no further movement");
                Charge.ControllerOff(pc);

                foreach (var stop in new[] { "wall", "airborne", "replaced", "reload", "death", "back", "pause" })
                {
                    var rig = new CorpseRig(poseBeforeHit: LinkMotor);
                    var motor = player.m_controller;
                    steps(1);
                    var here = player.transform.position;
                    if (stop == "wall") motor.wall = true;
                    if (stop == "airborne") player.IsGrounded = false;
                    if (stop == "replaced") player.m_controller = new CharacterController();
                    if (stop == "death") player.Kill();
                    if (stop == "pause") Pause.paused = true;
                    Frame(moving: false, action: stop == "reload" ? GameInput.Reload :
                        stop == "back" ? GameInput.MoveBack : null);
                    Charge.CorpseHost.LateUpdate();
                    motor.wall = false;
                    player.IsGrounded = true;
                    steps(4);
                    Check((player.transform.position - here).sqrMagnitude < 1e-8f,
                        "No deferred step after " + stop);
                    if (stop == "pause")
                    {
                        Pause.paused = false;
                        // The first driver tick rebases the paused clock.
                        steps(2);
                        float resumed = (player.transform.position - here).magnitude;
                        Check(resumed > .01f && resumed < .05f,
                            $"Resume just the next part of the step, actual={resumed:F4}m");
                    }
                    if (stop == "wall") Check(Logged("Final step obstructed"), "Record a stopped step");
                    Charge.ControllerOff(pc);
                }

                foreach (var stop in new[] { "swap", "death", "reload", "replacement", "missed end", "listener failure" })
                {
                    var rig = new CorpseRig();
                    var lens = ResourcesManager.mainCamera = new Camera();
                    Pipeline.failBegin = stop == "listener failure";
                    steps(33);
                    Pipeline.failBegin = false;
                    Pipeline.Begin(lens);
                    if (stop == "listener failure")
                    {
                        Check(Pipeline.Subscribers == 0 && Logged("FPS dip unavailable") && Logged("Finisher strike Idle"),
                            "Failed subscription leaves a working strike and no orphan camera listener");
                        Charge.ControllerOff(pc);
                        continue;
                    }
                    Check(lens.transform.forward.y < -.02f, "Active dip before " + stop);
                    var expected = Quaternion.identity;
                    if (stop == "replacement")
                    {
                        expected = Quaternion.AngleAxis(19, Vector3.right);
                        lens.transform.localRotation = expected;
                        Pipeline.End(lens);
                    }
                    if (stop == "swap") player.fps = false;
                    if (stop == "death") player.Kill();
                    Frame(moving: false, action: stop == "reload" ? GameInput.Reload : null);
                    Check(Quaternion.Angle(lens.transform.localRotation, expected) < .01f,
                        "Restore only the mod's pitch before input after " + stop);
                    if (stop is "swap" or "death" or "reload")
                        Check(Pipeline.Subscribers == 0, "End the dip immediately on " + stop);
                    Charge.ControllerOff(pc);
                    Check(Pipeline.Subscribers == 0, "Release render hooks on controller shutdown");
                }
            }
            finally
            {
                ResourcesManager.mainCamera = saved;
                Pipeline.failBegin = false;
                Pause.paused = false;
            }
        }
    }
}
