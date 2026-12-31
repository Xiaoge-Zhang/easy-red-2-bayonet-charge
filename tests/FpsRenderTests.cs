using System;
using UnityEngine;
using Pipeline = UnityEngine.Rendering.RenderPipelineManager;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void FpsRenderTests(Action<int> steps)
        {
            const float expectedDrop = .12f;
            // Compare the same attached rifle with and without the view
            // adjustment. Roll the camera so a world-down shift would also
            // introduce an unwanted sideways movement on screen.
            foreach (float roll in new[] { 0f, 14f })
            {
                Vector3[] SampleHeight(bool useView, out Vector3 pull)
                {
                    var victim = new CorpseRig();
                    AttachAimRig(player, true, true);
                    var left = AttachStandingArm(player.leftArm, true, true);
                    var right = AttachStandingArm(player.rightArm, false, true);
                    var lens = player.cameraPosition.gameObject.AddComponent<Camera>();
                    lens.transform.rotation = Quaternion.AngleAxis(roll, Vector3.forward);
                    ResourcesManager.mainCamera = useView ? lens : null;
                    var muzzle = player.gun.firePos;
                    var rest = muzzle.position;
                    steps(30);
                    Charge.AimFirstPerson(player.fpsManager);
                    var points = new[] { muzzle.position, left.position, right.position, muzzle.forward, lens.transform.position };
                    steps(5);
                    Charge.AimFirstPerson(player.fpsManager);
                    Check((muzzle.position - points[0]).magnitude < .001f, "No extra drop during the planted hold");
                    steps(9); // 280 ms after contact, just as the plant blend finishes.
                    Charge.AimFirstPerson(player.fpsManager);
                    pull = muzzle.position;
                    steps(16);
                    Check((muzzle.position - rest).magnitude < .001f, "Restore the full rifle height on recovery");
                    victim.Released("view height");
                    return points;
                }
                var original = SampleHeight(false, out var normalPull);
                var lowered = SampleHeight(true, out var lowPull);
                var up = Quaternion.AngleAxis(roll, Vector3.forward) * Vector3.up;
                for (int i = 0; i < original.Length; ++i)
                    Check((original[i] - lowered[i] - up * (i < 3 ? expectedDrop : 0f)).magnitude < .001f,
                        $"Lower rifle and both hands together without changing direction or camera at {roll} deg, point {i}");
                float remaining = Vector3.Dot(normalPull - lowPull, up);
                Check(remaining > .60f * expectedDrop && remaining < .80f * expectedDrop,
                    "Ease the lower grip back through the withdrawal");
                Console.WriteLine($"Simulated FPS rifle drop at {roll} deg roll: {Vector3.Dot(original[0] - lowered[0], up):F3}m, " +
                    $"remaining at 280 ms: {remaining:F3}m.");
                var eye = player.cameraPosition;
                var target = eye.position + eye.forward * 2f - up * .4f;
                var point = eye.position + eye.forward - up * .2f;
                Check(Math.Abs(Charge.TipHeightAtChest(eye, point, target)) < .001f &&
                    Math.Abs(Charge.TipHeightAtChest(eye, point + up * .10f, target) - .20f) < .001f &&
                    Math.Abs(Charge.TipHeightAtChest(eye, point - up * .10f, target) + .20f) < .001f &&
                    float.IsNaN(Charge.TipHeightAtChest(eye, eye.position, target)),
                    "Account for tip and chest depth when measuring visible vertical alignment");
            }

            // The live Type 96 and Arisaka muzzles were outside GenericWeapon.
            // Sample the gun itself in the main render pass, including the last
            // native pose write after the FPS arms have already moved.
            var mirror = new Camera();
            foreach (bool parented in new[] { false, true })
            {
                var victim = new CorpseRig();
                var chest = AttachAimRig(player, true, true);
                float restHeight = chest.position.y;
                var hand = AttachStandingArm(player.leftArm, true, true);
                AttachStandingArm(player.rightArm, false, true);
                var lens = ResourcesManager.mainCamera = player.cameraPosition.gameObject.AddComponent<Camera>();
                var gun = player.gun;
                gun.genericSlot = true;
                var node = gun.transform;
                var point = node.position;
                var holder = new GameObject("Weapon holder").transform;
                holder.rotation = Quaternion.AngleAxis(31f, Vector3.up);
                node.parent = parented ? holder : null;
                node.position = point;
                node.rotation = Quaternion.AngleAxis(-10f, Vector3.up);
                var support = gun.leftHandHoldPosition;
                support.parent = node;
                support.relative = true;
                support.position = hand.position;
                var muzzle = gun.firePos;
                var gripSpan = (support.position - muzzle.position).magnitude;
                float TipX() => Vector3.Dot(muzzle.position + muzzle.forward * .28f -
                    (muzzle.rotation * Vector3.up) * .04f - lens.transform.position,
                    lens.transform.rotation * Vector3.right);
                float uncorrected = 0f, worst = 0f, gap = 0f, at60 = 0f;
                var planted = Vector3.zero;
                for (int i = 1; i <= 57; ++i)
                {
                    steps(1);
                    Charge.AimFirstPerson(player.fpsManager);
                    if (i >= 21)
                    {
                        node.position = point - Vector3.right * (parented ? .16f : .10f);
                        node.rotation = Quaternion.AngleAxis((parented ? -15f : -11f) - i * .1f, Vector3.up);
                    }
                    var original = node.localPosition;
                    var rotation = node.localRotation;
                    bool Native() => (node.localPosition - original).sqrMagnitude < 1e-10f &&
                        Quaternion.Angle(node.localRotation, rotation) < .01f;
                    Pipeline.Begin(mirror);
                    Check(Native(), "Unrelated render pass leaves the held weapon alone");
                    Pipeline.End(mirror);
                    var before = TipX();
                    Pipeline.Begin(lens);
                    if (i >= 24 && i <= 37)
                    {
                        float body = Charge.SampleStroke((i - 30) * .02f).Body;
                        Check(Math.Abs(restHeight - chest.position.y - .035f * body - expectedDrop) < .001f,
                            "Detached rifle and supporting arm share the lower pose throughout drive and impact");
                        if (i == 27) at60 = node.position.z;
                        if (i == 30)
                        {
                            uncorrected = before;
                            planted = node.position;
                            Check(planted.z - at60 > .15f && planted.z - at60 < .20f,
                                "The rendered gun follows the accelerated grip through contact");
                            Console.WriteLine($"Simulated detached gun, last 60 ms {node.position.z - at60:F4}m.");
                        }
                        if (i > 30)
                            Check((node.position - planted).magnitude < .001f,
                                "Weapon stays planted while the shoulders keep moving");
                        worst = Math.Max(worst, Math.Abs(TipX()));
                        gap = Math.Max(gap, (support.position - hand.position).magnitude);
                        Check(before < -.29f && Math.Abs(TipX()) < .003f && Math.Abs(muzzle.forward.x) < .001f,
                            $"Detached gun follows the forward thrust at frame {i}, tip {before:F3}m to {TipX():F3}m");
                        Check(Math.Abs((support.position - muzzle.position).magnitude - gripSpan) < .0001f &&
                            gap < .005f, $"Rigid gun stays with the supporting hand, gap {gap:F4}m");
                        var held = node.position;
                        Pipeline.Begin(lens);
                        Pipeline.End(mirror);
                        Check((node.position - held).sqrMagnitude < 1e-9f, "No double offset or early restore");
                    }
                    if (i <= 30) Check(Math.Abs(lens.transform.forward.y) < .001f, "No camera dip on approach");
                    if (i >= 55) Check(Native() && Pipeline.Subscribers == 0, "Release the gun after the pull");
                    Pipeline.End(lens);
                    Check(Native(), "Restore the native local weapon pose after every frame");
                }
                Console.WriteLine($"Detached gun (parented={parented}), default impact {uncorrected:F3}m, " +
                    $"peak corrected lateral error {worst:F4}m, max grip gap {gap:F4}m.");
                foreach (string line in BepInEx.Logging.ManualLogSource.Entries)
                    if (line.Contains("impact, rigid=True")) Console.WriteLine("Simulated " + line);
                Check(Logged("FPS render end impact") && Logged("drive, rigid=True") && Logged("impact, rigid=True") &&
                    Logged("projected tip above chest=") && !Logged("projected tip above chest=NaN") &&
                    DamageFeedback.count == 1 && victim.victim.deathCount == 1, "Check actual muzzle at both cues, one hit");
                victim.Released("render alignment");
            }

            foreach (var change in new[] { "reparent", "overwrite", "missed end", "death", "swap",
                "stale", "muzzle", "unmatched", "reload", "shutdown", "pause" })
            {
                var victim = new CorpseRig();
                AttachAimRig(player, true, true);
                var hand = AttachStandingArm(player.leftArm, true, true);
                AttachStandingArm(player.rightArm, false, true);
                var lens = ResourcesManager.mainCamera = player.cameraPosition.gameObject.AddComponent<Camera>();
                var gun = player.gun;
                gun.genericSlot = true;
                var node = gun.transform;
                var rest = node.position;
                node.parent = null;
                node.position = rest;
                node.rotation = Quaternion.AngleAxis(-15f, Vector3.up);
                var support = gun.leftHandHoldPosition;
                support.parent = node;
                support.relative = true;
                support.position = hand.position + (change == "unmatched" ? Vector3.right : Vector3.zero);
                steps(21);
                Charge.AimFirstPerson(player.fpsManager);
                steps(12);
                Charge.AimFirstPerson(player.fpsManager);
                var position = node.localPosition;
                var rotation = node.localRotation;
                if (change == "stale") steps(1);
                if (change == "muzzle") gun.firePos = new GameObject("Replacement").transform;
                if (change == "pause") Pause.paused = true;
                Pipeline.Begin(lens);
                bool active = change is not ("stale" or "muzzle" or "unmatched" or "pause");
                Check((Math.Abs(node.forward.x) < .001f) == active, $"Only move the current matched gun ({change})");
                Pause.paused = false;
                switch (change)
                {
                    case "reparent":
                        node.parent = new GameObject("New parent").transform;
                        position = node.localPosition;
                        rotation = node.localRotation;
                        Pipeline.End(lens);
                        break;
                    case "overwrite":
                        node.localPosition = position = new Vector3(.5f, .1f, .2f);
                        node.localRotation = rotation = Quaternion.AngleAxis(27f, Vector3.right);
                        Pipeline.End(lens);
                        break;
                    case "death": player.Kill(); break;
                    case "swap": player.fps = false; break;
                    case "shutdown": Charge.ControllerOff(pc); break;
                }
                Frame(moving: false, action: change == "reload" ? GameInput.Reload : null);
                Check((node.localPosition - position).sqrMagnitude < 1e-9f &&
                    Quaternion.Angle(node.localRotation, rotation) < .01f &&
                    Math.Abs(lens.transform.forward.y) < .001f, $"No stale render or lost native update ({change})");
                Charge.ControllerOff(pc);
                Check(Pipeline.Subscribers == 0, $"No listener left behind ({change})");
                victim.Released("render guard " + change);
            }
        }
    }
}
