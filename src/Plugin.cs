using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

[assembly: AssemblyVersion("0.6.10.0")]

namespace ER2BayonetCharge
{
    [BepInPlugin(Id, "Bayonet Charge", "0.6.10")]
    [BepInProcess("Easy Red 2.exe")]
    public sealed class Plugin : BasePlugin
    {
        internal const string Id = "er2.bayonet.charge";
        private Harmony hooks;
        private static ManualLogSource logger;
        private static bool messages;
        internal static bool Ready { get; private set; }
        internal static ConfigEntry<int> ImpactChoice { get; private set; }

        public override void Load()
        {
            logger = Log;
            if (!Config.Bind("General", "Enabled", true, "Enable the single-player charge on launch.").Value)
                return;
            messages = Config.Bind("General", "ShowMessages", true, "Brief charge and recovery notices.").Value;
            ImpactChoice = Config.Bind("Audio", "HitSound", HitAudio.DefaultChoice,
                "1 = melee, 2-4 = body impacts 1-3, 5 = body thud. Ctrl+F9 previews, Ctrl+F10 saves.");
            Charge.BindTimings(Config.Bind("Gameplay", "MaximumChargeSeconds", ChargeState.DefaultMaxSeconds,
                "Maximum charge duration in seconds (1 to 30, whole seconds). Applies on the next charge."),
                Config.Bind("Gameplay", "WindedSeconds", ChargeState.DefaultRestSeconds,
                "Sprint restriction after a charge in seconds (0.5 to 10, in 0.5 steps). Applies on the next charge."));
            hooks = new Harmony(Id);
            try
            {
                // A partial installation could enable kills without the sprint
                // restriction. Keep every callback dormant until all are bound.
                int installed = 0;
                void Hook(Type type, string method, string before, string after, params Type[] args)
                {
                    var original = AccessTools.Method(type, method, args)
                        ?? throw new MissingMethodException(type.Name, method);
                    HarmonyMethod Bind(string name) => name == null ? null :
                        new HarmonyMethod(AccessTools.Method(typeof(Charge), name)
                            ?? throw new MissingMethodException(nameof(Charge), name));
                    hooks.Patch(original, prefix: Bind(before), postfix: Bind(after));
                    ++installed;
                }

                Hook(typeof(PlayerController), "Update", nameof(Charge.Before), nameof(Charge.After));
                Hook(typeof(PlayerController), "OnDisable", nameof(Charge.ControllerOff), null);
                Hook(typeof(PlayerController), "GetCameraRotationInput", null, nameof(Charge.Steer));
                Hook(typeof(Soldier), "SlowDownMultiplier", null, nameof(Charge.Boost));
                Hook(typeof(Soldier), "DecreaseStamina", nameof(Charge.AllowStaminaCost), null, typeof(int));
                Hook(typeof(Soldier), "MoveFPS", nameof(Charge.Move), null,
                    typeof(Vector3), typeof(SoldierPose), typeof(bool), typeof(float));
                Hook(typeof(Soldier), "Move", nameof(Charge.Move), null,
                    typeof(Vector3), typeof(SoldierPose), typeof(bool), typeof(float));
                Hook(typeof(Soldier), "SetGunTriggerPressed", nameof(Charge.Trigger), null, typeof(bool));
                Hook(typeof(Soldier), "Melee", nameof(Charge.Melee), null);
                Hook(typeof(VirtualGamepad), "GetAxis", null, nameof(Charge.Forward), typeof(ControllerAxis));
                foreach (string action in new[] { "GetButtonDown", "GetButton", "GetButtonUpNotHeld" })
                    Hook(typeof(VirtualGamepad), action, null, nameof(Charge.Button),
                        typeof(GameInput), typeof(StickPressCondition));
                // A missing visual hook should leave the existing charge playable.
                try
                {
                    Hook(typeof(FPSGunManager), "CalculateKeyframes", nameof(Charge.FirstPersonPose), null,
                        typeof(BakedAnimationData), typeof(float), typeof(float));
                }
                catch (Exception e) { Info("First-person sprint pose hook unavailable. " + e.Message); }
                // Intercept actual playback, including requests already queued
                // before launch. Leave the native dialogue callbacks intact.
                try
                {
                    Hook(typeof(Soldier), "SayClip", nameof(Charge.AllowVoiceChange), null,
                        typeof(AudioClip), typeof(bool));
                    Hook(typeof(Soldier), "StopTalking", nameof(Charge.AllowVoiceChange), null);
                }
                catch (Exception e) { Info("Charge shout priority hook unavailable. " + e.Message); }
                try
                {
                    Hook(typeof(SettingsGUI_V2), "ClearContentPage", nameof(Charge.ClearSettings), null);
                    Hook(typeof(SettingsGUI_V2), "Update", null, nameof(Charge.GameplaySettings));
                }
                catch (Exception e) { Info("Gameplay sliders unavailable. Saved timings still apply. " + e.Message); }
                try
                {
                    if (Config.Bind("Experimental", "ScriptedCorpse", true,
                        "Synchronize the attacker's thrust and pull with the defeated soldier's stance and turn.").Value)
                    {
                        Charge.CorpseHost = AddComponent<CorpseDriver>();
                        try { Hook(typeof(FPSGunManager), "LateUpdate", null, nameof(Charge.AimFirstPerson)); }
                        catch (Exception e) { Info("FPS finisher alignment unavailable. " + e.Message); }
                        try { Hook(typeof(Soldier), "LateUpdate", null, nameof(Charge.AimThirdPerson)); }
                        catch (Exception e) { Info("TPS finisher alignment unavailable. " + e.Message); }
                    }
                }
                catch (Exception e) { Info("Corpse test unavailable. " + e.Message); }
                Ready = true;
                Info($"0.6.10 ready. {installed} hooks installed. Solo only. Paired finisher={(Charge.CorpseHost ? "on" : "off")}. Accelerated standing thrust, impact transfer, lowered FPS thrust and dip. Timings in Settings > Gameplay. Hit sound {HitAudio.SelectedSound}. Ctrl+F9 previews, Ctrl+F10 saves.");
            }
            catch (Exception ex)
            {
                Disable(ex);
                try { hooks.UnpatchSelf(); } catch (Exception e) { logger.LogWarning(e); }
            }
        }

        internal static void Info(string message) => logger.LogInfo(message);
        internal static void Notify(string message)
        {
            if (!messages) return;
            try { if (PlayerGUI.instance) PlayerGUI.ShowShortText(message, false); }
            catch (Exception e) { messages = false; logger.LogWarning("Notifications disabled. " + e); }
        }
        internal static void Disable(Exception e)
        {
            Ready = false;
            Charge.RemoveSettings();
            Charge.Reset("plugin disabled");
            logger.LogError("Charge disabled for this session. " + e);
        }
        public override bool Unload()
        {
            Ready = false;
            Charge.RemoveSettings();
            Charge.Reset("plugin unloaded");
            Charge.CorpseHost = null;
            hooks?.UnpatchSelf();
            return true;
        }
    }
}
