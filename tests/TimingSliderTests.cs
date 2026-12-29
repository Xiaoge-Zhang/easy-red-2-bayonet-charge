using System;
using BepInEx;
using Corvostudio.SettingsData;
using Photon.Pun;
using UnityEngine;
using UnityEngine.UI;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void TimingSliderTests(Plugin plugin)
        {
            Init();
            var max = Config.timings["MaximumChargeSeconds"];
            var rest = Config.timings["WindedSeconds"];
            var gui = SettingsGUI_V2.instance = new SettingsGUI_V2();
            var content = new GameObject("content").AddComponent<RectTransform>();
            gui.contentPage = content;
            content.sizeDelta = new Vector2(460, 300);
            new GameObject("native").transform.SetParent(content, false);
            void Tick()
            {
                ++Time.frameCount;
                Charge.GameplaySettings(gui);
            }
            Slider Row(int index) => content.GetChild(index).gameObject.GetComponentInChildren<Slider>(true);
            string Label(int index, int part) => content.GetChild(index).GetChild(part).gameObject.GetComponent<Text>().text;
            bool Clean() => content.childCount == 1 && content.GetChild(0).name == "native" &&
                content.sizeDelta.x == 460 && content.sizeDelta.y == 300;
            SettingsGUI_V2.currentOpenedMenu = (int)SettingsPage.controls;
            Tick();
            Check(Clean(), "Controls page unaffected");
            SettingsGUI_V2.currentOpenedMenu = (int)SettingsPage.gameplay;
            gui.fillingRoutine = new object(); Tick();
            Check(Clean(), "Wait for the native content");
            gui.fillingRoutine = null;
            PhotonNetwork.InRoom = true; Tick();
            Check(Clean(), "No online page changes");
            PhotonNetwork.InRoom = false;
            Tick();
            Check(content.childCount == 4 && content.GetChild(1).name == "Bayonet Charge" &&
                content.sizeDelta.y == 388 && content.sizeDelta.x == 460, "Append two rows with heading");
            var charge = Row(2);
            var recovery = Row(3);
            Check(charge.minValue == 1 && charge.maxValue == 30 && charge.wholeNumbers &&
                charge.value == 10 && Label(2, 0) == "Max charge (s)" && Label(2, 1) == "10", "Charge defaults");
            Check(recovery.minValue == .5f && recovery.maxValue == 10 && !recovery.wholeNumbers &&
                recovery.value == 2.5f && Label(3, 0) == "Winded time (s)" &&
                Label(3, 1) == 2.5f.ToString("0.#"), "Winded defaults");
            int builds = SettingSlider.creates;
            for (int i = 0; i < 20; ++i) Tick();
            Check(SettingSlider.creates == builds && charge.onValueChanged.events.Count == 1 &&
                recovery.onValueChanged.events.Count == 1, "No duplicated listeners or rows");
            charge.value = 16.8f;
            Check(max.Value == 17 && Label(2, 1) == "17" && rest.Value == 2.5f, "Independent charge edit");
            recovery.value = 3.74f;
            Check(recovery.value == 3.5f && rest.Value == 3.5f && max.Value == 17 &&
                Label(3, 1) == 3.5f.ToString("0.#"), "Snap and display half seconds");
            recovery.SetValueWithoutNotify(6.26f);
            recovery.onValueChanged.Invoke(0);
            Check(rest.Value == 6.5f && recovery.value == 6.5f && SettingSlider.stockEvent == 0,
                "Ignore stale native arguments, do not trigger stock settings handlers");
            recovery.value = float.NaN;
            Check(rest.Value == 6.5f && recovery.value == 6.5f, "Ignore invalid slider reading");

            var artillery = new GameObject("Artillery Crew");
            artillery.transform.SetParent(content, false);
            content.sizeDelta = new Vector2(460, 900);
            Tick();
            Check(Row(2) == charge && Row(3) == recovery && content.sizeDelta.y == 900 &&
                content.childCount == 5, "Preserve a second mod below this section");
            var stale = charge.onValueChanged.events[0];
            gui.isActiveAndEnabled = false;
            charge.value = 9;
            Tick();
            Check(content.childCount == 5 && content.sizeDelta.y == 900 && Row(2) == charge,
                "Hiding a shared panel preserves row positions until the real page clear");
            Check(max.Value == 17, "Reject edits while page hidden");
            Charge.ClearSettings(gui);
            Check(content.childCount == 2 && content.GetChild(1) == artillery.transform &&
                content.sizeDelta.y == 900 && charge.onValueChanged.events.Count == 0 &&
                recovery.onValueChanged.events.Count == 0, "Leave foreign rows and their height alone");
            gui.isActiveAndEnabled = true; Tick();
            Check(content.childCount == 2, "No late insertion into a settled Artillery layout");
            artillery.transform.SetParent(null, false);
            content.sizeDelta = new Vector2(460, 300);
            SettingSlider.reverseFields = true;
            Tick();
            Check(Row(2) != charge && Row(2).value == 17 && Row(3).value == 6.5f &&
                Label(2, 0) == "Max charge (s)" && Label(2, 1) == "17", "Reopen with alternate label wiring");
            Row(2).SetValueWithoutNotify(2);
            stale.Invoke(2); Tick();
            Check(max.Value == 17 && Row(2).value == 17, "Ignore stale callbacks after rebuild");
            Check(plugin.Unload() && Clean(), "Unload restores native page");
            plugin.Load(); Tick();
            Check(Plugin.Ready && Row(2).value == 17 && Row(3).value == 6.5f, "Read saved values on reload");
            SettingSlider.reverseFields = false;

            Row(2).value = 1;
            Row(3).value = .5f;
            Begin();
            Pause.paused = true; Frame(dt:4f);
            Row(2).value = 30; Row(3).value = 10;
            Pause.paused = false;
            Frame(dt:.99f);
            Check(Charge.Mode == Phase.Charging, "Active charge keeps duration across pause");
            Frame(dt:.01f);
            Check(Charge.Mode == Phase.Recovering && !canSprint && canShoot &&
                PlayerGUI.lastText == $"Winded  -  {.5f:0.#} s", "Timer and notice use captured settings");
            Frame(dt:.49f); Check(!canSprint && Charge.Mode == Phase.Recovering, "Minimum winded not early");
            Frame(dt:.01f); Check(canSprint && Charge.Mode == Phase.Ready, "Minimum winded ends on time");
            Begin();
            for (int i = 0; i < 29; ++i) Frame(dt:1f);
            Check(Charge.Mode == Phase.Charging && speed > 1f, "Next charge uses maximum setting");
            Frame(dt:1f);
            Check(Charge.Mode == Phase.Recovering && !canSprint && PlayerGUI.lastText == "Winded  -  10 s",
                "Maximum duration expires and updates notice");
            Row(3).value = .5f;
            Frame(dt:9.99f); Check(!canSprint && canAim && canMelee, "Current recovery cannot be shortened");
            Frame(dt:.01f); Check(Charge.Mode == Phase.Ready && canSprint, "Maximum recovery ends on time");
            Init(); Row(3).value = 4; Begin(); Frame(action:GameInput.MoveBack);
            Frame(dt:3.99f); Check(!canSprint && canShoot && canAim, "Custom sprint lock after cancel");
            Frame(dt:.01f); Check(Charge.Mode == Phase.Ready && canSprint, "Cancelled charge uses winded slider");
            var manager = SetupWithdrawal(); Row(3).value = .5f;
            var victim = LandHit(); Frame(dt:.5f);
            Check(victim.deathCount == 1 && manager.plays == 1 && manager.activeOverrides.Count == 1 &&
                Charge.Mode == Phase.Ready && canSprint, "Short winded timer releases withdrawal cleanly");
            Charge.ClearSettings(gui);
            Check(Clean(), "Original height after menu cleanup");
            max.Value = float.PositiveInfinity; rest.Value = float.NaN;
            Charge.BindTimings(max, rest);
            Check(max.Value == 10 && rest.Value == 2.5f, "Invalid config falls back to defaults");
            max.Value = -20; rest.Value = 40;
            Charge.BindTimings(max, rest);
            Check(max.Value == 1 && rest.Value == 10, "Bound out-of-range config");
            max.Value = 10; rest.Value = 2.5f;
            foreach (string fault in new[] { "missing", "partial", "empty", "throw", "nan", "constant" })
            {
                SettingSlider.fail = fault;
                SettingSlider.failAt = SettingSlider.creates + 2;
                Tick(); Tick();
                Check(Clean() && Plugin.Ready && SettingSlider.creates == SettingSlider.failAt,
                    "Roll back partial layout and throttle retries on " + fault);
                Charge.ClearSettings(gui);
            }
            SettingSlider.fail = ""; SettingSlider.failAt = -1;
            Tick();
            Check(content.childCount == 4 && Row(3).value == 2.5f, "Recover after layout fault");
            SettingsGUI_V2.currentOpenedMenu = (int)SettingsPage.controls; Tick();
            Check(Clean(), "Tab change cleanup");
            SettingsGUI_V2.instance = null;
        }
    }
}
