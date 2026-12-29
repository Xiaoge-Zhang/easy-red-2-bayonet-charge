using System;
using BepInEx.Configuration;
using Corvostudio.SettingsData;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        private const float HeadingHeight = 32f;
        private static readonly TimingSlider maximumTime =
            new("Max charge (s)", 1f, 30f, 1f, ChargeState.DefaultMaxSeconds);
        private static readonly TimingSlider windedTime =
            new("Winded time (s)", .5f, 10f, .5f, ChargeState.DefaultRestSeconds);
        private static RectTransform settingsPage;
        private static GameObject timingHeading;
        private static float baseHeight, timingHeight;
        private static int settingsGeneration, retrySettingsAt;
        private static bool timingsVisible;

        internal static void BindTimings(ConfigEntry<float> maximum, ConfigEntry<float> winded)
        {
            maximumTime.Bind(maximum);
            windedTime.Bind(winded);
        }

        private sealed class TimingSlider
        {
            private readonly string caption;
            private readonly float min, max, step, standard;
            private ConfigEntry<float> setting;
            private GameObject root;
            private Slider control;
            private Text number;
            private float displayed = -1f;
            private UnityAction<float> changed;
            internal Text Title { get; private set; }
            internal bool Attached => root && root.transform.parent == settingsPage && control && Title && number;
            internal float Seconds => Snap(setting.Value);

            internal TimingSlider(string caption, float min, float max, float step, float standard)
            {
                this.caption = caption;
                this.min = min;
                this.max = max;
                this.step = step;
                this.standard = standard;
            }

            private float Snap(float seconds) => !float.IsFinite(seconds) ? standard :
                MathF.Round(Math.Clamp(seconds, min, max) / step, MidpointRounding.AwayFromZero) * step;

            internal void Bind(ConfigEntry<float> entry)
            {
                setting = entry;
                if (setting.Value != Seconds) setting.Value = Seconds;
            }

            internal float Create(float y)
            {
                int generation = settingsGeneration;
                Il2CppSystem.Action<Text> title = (Action<Text>)(label =>
                {
                    Title = label;
                    label.text = caption;
                });
                changed = (Action<float>)(_ =>
                {
                    try
                    {
                        if (generation != settingsGeneration || !timingsVisible || !Attached ||
                            !root.activeInHierarchy || !CurrentGameplayPage(SettingsGUI_V2.instance)) return;
                        // ER2 can pass a stale event argument. Read the actual slider
                        // for both mouse drags and native numeric entry.
                        float raw = control.value;
                        float selected = Snap(raw);
                        if (float.IsFinite(raw) && selected != Seconds)
                        {
                            setting.Value = selected;
                            Plugin.Info($"Bayonet {caption} = {Seconds:0.#}");
                        }
                        Refresh();
                    }
                    catch (Exception e) { Plugin.Info("Timing edit failed. " + e.Message); }
                });
                var row = new SettingSlider(title, Seconds, changed, min, max, null, 1f, step == 1f);
                int before = settingsPage.childCount;
                float next;
                try { next = row.Create(settingsPage, y); }
                finally
                {
                    if (settingsPage.childCount == before + 1) root = settingsPage.GetChild(before).gameObject;
                }
                if (!root || !float.IsFinite(next) || next >= y)
                    throw new InvalidOperationException("Unexpected Gameplay slider layout.");
                control = root.GetComponentInChildren<Slider>(true);
                number = row.label && row.label != Title ? row.label : row.text;
                if (!Attached || number == Title) throw new InvalidOperationException("Missing Gameplay slider or value.");
                // Use ER2's prefab and navigation, but save only to this plugin.
                control.onValueChanged = new Slider.SliderEvent();
                control.minValue = min;
                control.maxValue = max;
                control.wholeNumbers = step == 1f;
                Refresh();
                control.onValueChanged.AddListener(changed);
                return next;
            }

            internal void Refresh()
            {
                float seconds = Seconds;
                if (control.value != seconds) control.SetValueWithoutNotify(seconds);
                if (displayed == seconds) return;
                // The editable field must stay numeric. Units belong in the caption.
                number.text = seconds.ToString("0.#");
                displayed = seconds;
            }

            internal void Remove()
            {
                if (control && changed != null) control.onValueChanged.RemoveListener(changed);
                RemoveTimingRow(root);
                root = null;
                control = null;
                number = Title = null;
                changed = null;
                displayed = -1f;
            }
        }

        private static bool GameplayOpen(SettingsGUI_V2 gui) =>
            Plugin.Ready && gui && gui == SettingsGUI_V2.instance && gui.isActiveAndEnabled &&
            SettingsGUI_V2.currentOpenedMenu == (int)SettingsPage.gameplay && gui.fillingRoutine == null &&
            gui.contentPage && gui.contentPage.gameObject.activeInHierarchy &&
            !(PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode) &&
            !(BattleManager.instance && MatchData.data != null && MatchData.data.isMultiplayer);

        private static bool CurrentGameplayPage(SettingsGUI_V2 gui) =>
            GameplayOpen(gui) && settingsPage && settingsPage == gui.contentPage;

        internal static void GameplaySettings(SettingsGUI_V2 __instance)
        {
            if (!Plugin.Ready || __instance != SettingsGUI_V2.instance) return;
            try
            {
                // A hidden panel can be reused. Leave its baseline intact while
                // sections below us collapse, until ER2 actually clears the page.
                if (timingsVisible && settingsPage && settingsPage == __instance.contentPage &&
                    (!__instance.isActiveAndEnabled || !settingsPage.gameObject.activeInHierarchy)) return;
                if (!GameplayOpen(__instance)) { RemoveSettings(); return; }
                if (timingsVisible)
                {
                    // Other plugins can append their sections after these rows.
                    // Only validate our own controls and the owning page.
                    if (!settingsPage || settingsPage != __instance.contentPage || !timingHeading ||
                        timingHeading.transform.parent != settingsPage || !maximumTime.Attached || !windedTime.Attached)
                        RemoveSettings();
                    else
                    {
                        maximumTime.Refresh();
                        windedTime.Refresh();
                        return;
                    }
                }
                if (Time.frameCount < retrySettingsAt) return;
                var page = __instance.contentPage.GetComponent<RectTransform>();
                if (!page || page.childCount == 0 || !(page.sizeDelta.y > 0f)) return;
                // Mount on the first complete frame, before Artillery Crew measures
                // its baseline. Never invalidate an already settled Artillery layout.
                for (int i = 0; i < page.childCount; ++i)
                    if (page.GetChild(i).name == "Artillery Crew") return;
                settingsPage = page;
                baseHeight = page.sizeDelta.y;
                timingHeading = new GameObject("Bayonet Charge");
                timingHeading.layer = page.gameObject.layer;
                var rect = timingHeading.AddComponent<RectTransform>();
                rect.SetParent(page, false);
                rect.anchorMin = new Vector2(0, 1);
                rect.anchorMax = Vector2.one;
                rect.pivot = new Vector2(.5f, 1);
                rect.anchoredPosition = new Vector2(0, -baseHeight);
                rect.sizeDelta = new Vector2(0, HeadingHeight);
                var heading = timingHeading.AddComponent<Text>();
                float y = maximumTime.Create(-baseHeight - HeadingHeight);
                timingHeight = -windedTime.Create(y);
                heading.raycastTarget = false;
                heading.font = maximumTime.Title.font;
                heading.fontSize = 21;
                heading.color = Color.white;
                heading.alignment = TextAnchor.MiddleCenter;
                heading.text = "Bayonet Charge";
                page.sizeDelta = new Vector2(page.sizeDelta.x, timingHeight);
                timingsVisible = true;
                Plugin.Info("Added Bayonet Charge timing sliders to Gameplay.");
            }
            catch (Exception e)
            {
                RemoveSettings();
                retrySettingsAt = Time.frameCount + 180;
                Plugin.Info("Gameplay timing sliders unavailable. " + e.Message);
            }
        }

        internal static void ClearSettings(SettingsGUI_V2 __instance)
        {
            if (__instance != SettingsGUI_V2.instance) return;
            retrySettingsAt = 0;
            RemoveSettings();
        }

        private static void RemoveTimingRow(GameObject row)
        {
            if (!row || row.transform.parent != settingsPage) return;
            row.SetActive(false);
            row.transform.SetParent(null, false);
            Object.Destroy(row);
        }

        internal static void RemoveSettings()
        {
            if (ReferenceEquals(settingsPage, null)) return;
            ++settingsGeneration;
            try
            {
                if (timingsVisible && settingsPage && Mathf.Approximately(settingsPage.sizeDelta.y, timingHeight))
                    settingsPage.sizeDelta = new Vector2(settingsPage.sizeDelta.x, baseHeight);
                maximumTime.Remove();
                windedTime.Remove();
                RemoveTimingRow(timingHeading);
            }
            catch (Exception e) { Plugin.Info("Gameplay slider cleanup skipped. " + e.Message); }
            finally
            {
                timingsVisible = false;
                timingHeading = null;
                settingsPage = null;
            }
        }
    }
}
