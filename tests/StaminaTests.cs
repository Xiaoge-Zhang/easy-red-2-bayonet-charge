using System;
using BepInEx.Logging;
using Photon.Pun;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        // Physics runs separately from the controller's Update. Simulate a native
        // debit between frames, including the final physics step after contact.
        private static void PhysicsCost(Soldier soldier, int amount = 10)
        {
            Time.inFixedTimeStep = true;
            try { soldier.DecreaseStamina(amount); }
            finally { Time.inFixedTimeStep = false; }
        }

        private static void StaminaTests()
        {
            Init(); Frame(); PhysicsCost(player);
            Check(player.spent == 10, "Ordinary sprint still drains stamina");
            Frame("press"); PhysicsCost(player);
            Check(player.spent == 20, "A pending tap never grants free sprinting");
            player.exhausted = true; Frame("release");
            Check(Charge.Mode == Phase.Ready && canMelee, "Must still be eligible on launch");

            var max = BepInEx.Config.timings["MaximumChargeSeconds"];
            var rest = BepInEx.Config.timings["WindedSeconds"];
            foreach (var (duration, delay) in new[] { (10f, 2.5f), (30f, .5f), (1f, 10f) })
            foreach (bool first in new[] { true, false })
            {
                Init();
                max.Value = duration;
                rest.Value = delay;
                player.staminaCount = 1;
                player.fps = first;
                Begin();
                for (int i = 0; i < (int)duration; ++i)
                {
                    PhysicsCost(player);
                    Check(player.staminaCount == 1 && !player.exhausted && player.spent == 0 &&
                        Charge.Mode == Phase.Charging, "Charge protects only its sprint drain, second " + i);
                    Frame(dt:1f);
                }
                Check(Charge.Mode == Phase.Recovering && !canSprint && canShoot &&
                    Logged("Charge ended (time limit)") && Logged($"Sprint costs skipped={(int)duration}."),
                    "Configured charge duration at minimal stamina");
                Frame(dt:delay - .01f);
                Check(!canSprint && !Logged("Winded ended"), "No early timer completion");
                Frame(dt:.01f);
                Check(Charge.Mode == Phase.Ready && canSprint && player.staminaCount == 1 &&
                    Logged($"Winded ended (timer) after {delay:F3}s. Target={delay:F3}s") &&
                    Logged("completed=True") && Logged("Stamina=1, tired=False"), "Timed release with diagnostics");
                PhysicsCost(player); Frame();
                Check(player.exhausted && player.spent == 10 && player.staminaCount == 0,
                    "Ordinary sprint can exhaust the soldier again");
                Check(ManualLogSource.Entries.FindAll(s => s.Contains("Winded ended")).Count == 1,
                    "Exactly one release report");
            }
            max.Value = 10; rest.Value = 2.5f;
            Init(); Begin();
            var ai = new Soldier { isSprinting = true };
            PhysicsCost(ai);
            player.DecreaseStamina(10);
            PhysicsCost(player, 18); PhysicsCost(player, 50);
            Check(ai.spent == 10 && player.spent == 78, "AI, non-physics, breath and jump costs are native");
            player.isSprinting = false; PhysicsCost(player);
            Check(player.spent == 88, "Ignore a non-sprint debit with the same amount");
            player.isSprinting = true;
            player.slowDownMovement_time = Time.time + 1f;
            PhysicsCost(player);
            Check(player.spent == 98, "Do not match a debit during a native movement slowdown");

            Init(); player.staminaCount = 1;
            var target = LandHit();
            PhysicsCost(player);
            Check(target.deathCount == 1 && Charge.Mode == Phase.Recovering && player.spent == 0,
                "No trailing sprint debit in physics after the final charging move");
            Frame(dt:.5f); PhysicsCost(player, 18);
            Check(player.exhausted && player.spent == 18, "Native stamina costs still apply in recovery");
            Pause.paused = true; Frame(dt:5f); Pause.paused = false;
            Frame(dt:2f);
            Check(Charge.Mode == Phase.Ready && Logged($"Winded ended (timer) after {2.5f:F3}s") &&
                Logged($"real time including pauses={7.5f:F3}s") && Logged("sprint costs skipped=1. Stamina=0, tired=True"),
                "Log elapsed game and wall time and distinguish independent native fatigue");

            Init(); Begin();
            player.exhausted = true;
            Frame();
            Check(Charge.Mode == Phase.Charging && player.exhausted, "External fatigue does not end the timer or get cleared");
            Frame(action:GameInput.MoveBack);
            Frame(dt:2.5f);
            Check(Charge.Mode == Phase.Ready && player.exhausted && Logged("completed=True"),
                "No extension or stamina restoration on cancellation");

            foreach (string reason in new[] { "swap", "dead", "injured", "seat", "online", "new battle",
                "controller", "pause", "disabled" })
            {
                Init(); Begin();
                switch (reason)
                {
                    case "swap": Soldier.local = ai; break;
                    case "dead": player.Kill(); break;
                    case "injured": player.IsInjured = true; break;
                    case "seat": player.inVehicle = true; break;
                    case "online": PhotonNetwork.InRoom = true; break;
                    case "new battle": BattleManager.instance = new BattleManager(); break;
                    case "controller": PlayerController.currentController = new PlayerController(); break;
                    case "pause": Pause.paused = true; break;
                    case "disabled": Charge.ControllerOff(pc); break;
                }
                PhysicsCost(player);
                Check(player.spent == 10, "Validate live ownership before skipping costs on " + reason);
            }
            Init(); Begin(); Frame(action:GameInput.MoveBack); Frame(dt:.25f);
            player.Kill(); Frame(); Frame();
            Check(Charge.Mode == Phase.Ready && Logged("Winded ended (soldier unavailable or off foot)") &&
                Logged("completed=False") && !Logged("Winded ended (timer)") &&
                ManualLogSource.Entries.FindAll(s => s.Contains("Winded ended")).Count == 1,
                "Early reset is reported once and never counts as a successful timer completion");
        }
    }
}
