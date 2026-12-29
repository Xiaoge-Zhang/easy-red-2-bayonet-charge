using System;
using UnityEngine;
using BepInEx.Logging;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace UnityEngine
{
    public enum KeyCode { None, LeftControl, RightControl, F9, F10 }
    public static class Input
    {
        public static bool ctrl;
        public static KeyCode key;
        public static bool GetKey(KeyCode code) => code == KeyCode.LeftControl && ctrl;
        public static bool GetKeyDown(KeyCode code) => code == key;
    }
    public enum AudioDataLoadState { Unloaded, Loading, Loaded, Failed }
    public static class AudioListener { public static float volume = 1f; public static bool pause; }
    public partial class AudioClip
    {
        public string name = "impact_body_2";
        public AudioDataLoadState loadState = AudioDataLoadState.Loaded;
        public bool LoadAudioData() { loadState = AudioDataLoadState.Loading; return true; }
    }
    public partial class GameObject : Object
    {
        public static GameObject latest;
        public AudioSource emitter;
        public GameObject(string name)
        {
            this.name = name;
            transform = new RectTransform { gameObject = this };
        }
        public T AddComponent<T>() where T : Object, new()
        {
            if (transform is T existing) return existing;
            var result = new T();
            if (result is Component component) component.transform = transform;
            components.Add(result);
            if (result is AudioSource audio)
            {
                latest = this;
                emitter = audio;
                emitter.failOneShot = ItemsDatabase.mode == "exception";
            }
            return result;
        }
    }
    public partial class AudioSource
    {
        public bool playOnAwake = true, loop = true, isVirtual;
        public float dopplerLevel = 1f;
        public int priority = 128;
        public void GetOutputData(Il2CppStructArray<float> samples, int channel)
        {
            if (ItemsDatabase.mode == "probe") throw new InvalidOperationException("No output data");
            if (ItemsDatabase.mode == "no-data") { isVirtual = true; return; }
            samples[0] = isPlaying && !isVirtual && volume > 0 && !mute &&
                ItemsDatabase.mode != "silent" ? -.125f : 0f;
        }
    }
}

public static class SavableData
{
    public class AudioPreferences { public float fxsVolume = 1f; }
    public class Preferences { public AudioPreferences system = new(); }
    public static Preferences Settings = new();
}

public static class ItemsDatabase
{
    public static string mode;
    public static int requests;
    public static AudioClip asset;
    public static Il2CppSystem.Action<UnityEngine.Object> waiting;
    public static void Reset()
    {
        mode = "";
        Input.ctrl = false;
        Input.key = KeyCode.None;
        requests = 0;
        asset = new AudioClip();
        waiting = null;
        GameObject.latest = null;
        SavableData.Settings = new();
        ManualLogSource.Entries.Clear();
    }
    public static Action LoadAsync(string key, string bundle, bool pool,
        Il2CppSystem.Action<UnityEngine.Object> callback, string folder)
    {
        ++requests;
        if (key is not ("melee_sound_hit1" or "impact_body_1" or "impact_body_2" or "impact_body_3" or "foley_bodyimpact2")
            || bundle != "er2sounds" || pool || folder != null)
            throw new InvalidOperationException("Incorrect impact asset");
        if (mode == "defer") return () => waiting = callback;
        var sound = key == "impact_body_2" ? asset : new AudioClip { name = key };
        return () => callback.Invoke(mode == "missing" ? null : sound);
    }
}

public partial class BattleManager
{
    public void StartCoroutine(Action action) => action();
}

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static bool Logged(string message) => ManualLogSource.Entries.Exists(s => s.Contains(message));

        private static void PreviewHits()
        {
            void Press(KeyCode key, bool ctrl = true)
            {
                Input.ctrl = ctrl;
                Input.key = key;
                Frame();
                Input.ctrl = false;
                Input.key = KeyCode.None;
            }
            string[] keys = { "melee_sound_hit1", "impact_body_1", "impact_body_2", "impact_body_3", "foley_bodyimpact2" };
            Plugin.ImpactChoice.Value = 1;
            Init();
            Press(KeyCode.F9, false);
            InventoryPanel.isOpen = true;
            Press(KeyCode.F9);
            InventoryPanel.isOpen = false;
            Check(!GameObject.latest, "No preview without modifier or inside inventory");
            for (int i = 0; i < keys.Length + 1; ++i)
            {
                Press(KeyCode.F9);
                var audio = GameObject.latest.emitter;
                Check(audio.gain == (i % keys.Length == 2 ? 1.2f : 1.5f) && audio.boostedClip.name == keys[i % keys.Length] &&
                    Plugin.ImpactChoice.Value == 1 && DamageFeedback.count == 0 &&
                    !Logged("signal confirmed"), "Cycle previews without committing or faking a hit");
            }
            Press(KeyCode.F9); Press(KeyCode.F9); Press(KeyCode.F10);
            Check(Plugin.ImpactChoice.Value == 3, "Save last preview only");
            Init(); Begin(); Press(KeyCode.F9);
            Check(!GameObject.latest, "No previews during charge");
            Contact();
            Check(GameObject.latest.emitter.boostedClip.name == keys[2] && GameObject.latest.emitter.gain == 1.2f &&
                Logged("signal confirmed"), "Use saved impact after soldier change");
            Init(); ItemsDatabase.mode = "missing"; Press(KeyCode.F9); Press(KeyCode.F10);
            Check(!GameObject.latest && Plugin.ImpactChoice.Value == 3, "Do not save a missing preview");
            Plugin.ImpactChoice.Value = 1;
            Init(); ItemsDatabase.mode = "defer"; Press(KeyCode.F9);
            var old = ItemsDatabase.waiting;
            ItemsDatabase.mode = ""; Press(KeyCode.F9);
            old.Invoke(ItemsDatabase.asset); Frame();
            Check(GameObject.latest.emitter.boostedClip.name == keys[1], "Delayed callback cannot replace latest preview");
            Plugin.ImpactChoice.Value = 3;
        }

        private static void HitSound()
        {
            Check(Plugin.ImpactChoice.Value == 3, "Body impact 2 is the default");
            foreach (bool fps in new[] { true, false })
            {
                Init(); player.fps = fps; SavableData.Settings.system.fxsVolume = .65f;
                Begin(); Frame();
                Check(!GameObject.latest && ItemsDatabase.requests == 1, "Preload without playing");
                Contact();
                var root = GameObject.latest;
                var hit = root.emitter;
                Check(hit.shots == 1 && hit.boostedClip == ItemsDatabase.asset &&
                    hit.boostedClip.name == "impact_body_2" && hit.gain == 1.2f &&
                    hit.volume == .65f && !hit.loop && !hit.playOnAwake && hit.spatialBlend == 0f &&
                    hit.dopplerLevel == 0 && hit.priority == 32, "Dedicated effects volume and 1.2x one-shot");
                Check(!Charge.AllowVoiceChange(player) && player.voiceSoundEmitter != hit &&
                    player.voiceSoundEmitter.shots == 1 && player.voiceSoundEmitter.gain == 1.35f,
                    "Impact and charge shout are independent");
                Check(Logged("signal confirmed") && Logged("Peak=0.125") &&
                    ManualLogSource.Entries.FindAll(s => s.Contains("signal confirmed")).Count == 1,
                    "One confirmation only after a nonzero sample");
                Charge.Reset();
                Check(root.destroyed && !ItemsDatabase.asset.destroyed, "Destroy private source only");
            }
            foreach (string mode in new[] { "missing", "wrong", "exception", "feedback", "probe", "silent", "zero" })
            {
                Init(); ItemsDatabase.mode = mode;
                if (mode == "wrong") ItemsDatabase.asset.name = "other_clip";
                if (mode == "zero") SavableData.Settings.system.fxsVolume = 0f;
                DamageFeedback.throwOnFeedback = mode == "feedback";
                Begin(); Contact(); Frame(dt:1.1f);
                Check(Plugin.Ready && DamageFeedback.count == 1 && Charge.Mode == Phase.Recovering &&
                    (GameObject.latest?.emitter?.shots ?? 0) <= 1, "Isolate audio failure " + mode);
                Check(Logged("signal confirmed") == (mode == "feedback"), "No false signal " + mode);
                if (mode == "zero" || mode == "silent")
                    Check(Logged("no signal detected") && Logged("Playing observed=True"),
                        "Distinguish silent playback from an audible sample");
                if (mode == "missing" || mode == "wrong")
                    Check(!GameObject.latest && Logged("skipped"), "Missing clip never starts");
            }
            Init(); ItemsDatabase.mode = "defer"; Begin(); Contact();
            Check(!GameObject.latest, "Await clip on immediate contact");
            ItemsDatabase.waiting.Invoke(ItemsDatabase.asset); Frame(); Frame();
            Check(GameObject.latest.emitter.shots == 1 && Logged("signal confirmed"), "Short load delay accepted");
            Init(); ItemsDatabase.mode = "defer"; Begin(); Contact(); Frame(dt:.25f);
            ItemsDatabase.waiting.Invoke(ItemsDatabase.asset); Frame();
            Check(!GameObject.latest && Logged("skipped"), "No late strike after missed deadline");
            Init(); ItemsDatabase.mode = "defer"; Begin(); Contact();
            var stale = ItemsDatabase.waiting;
            Charge.Reset(); stale.Invoke(ItemsDatabase.asset); HitAudio.Tick();
            Check(!GameObject.latest && !Logged("clip=impact_body_2"), "Reject callback after reset");
            Init(); ItemsDatabase.asset.loadState = AudioDataLoadState.Unloaded;
            Begin(); Contact(); Check(!GameObject.latest, "No playback before audio has loaded");
            ItemsDatabase.asset.loadState = AudioDataLoadState.Loaded; Frame(); Frame();
            Check(Logged("signal confirmed"), "Play after clip data becomes available");
            var previous = GameObject.latest;
            Frame(dt: 2.5f);
            Physics.world = Array.Empty<Collider>();
            DamageFeedback.count = 0;
            ItemsDatabase.mode = "no-data";
            Begin(); Contact(); Frame(dt: 1.1f);
            Check(previous.destroyed && GameObject.latest != previous && GameObject.latest.emitter.shots == 1 &&
                ItemsDatabase.requests == 1, "Reuse clip but isolate the second strike");
            Check(ManualLogSource.Entries.FindAll(s => s.Contains("signal confirmed")).Count == 1 &&
                Logged("no signal detected") && Logged("virtual observed=True"),
                "A virtualized strike cannot inherit the previous signal");
            foreach (string mode in new[] { "friend", "wall", "cancel", "unconfirmed" })
            {
                Init(); Begin();
                var victim = new Soldier { faction = mode == "friend" ? "A" : "B" };
                if (mode == "unconfirmed") victim.deathAction = () => victim.IsDead = false;
                var wall = new Collider
                {
                    radius = .12f, transform = { position = player.transform.position + new Vector3(0, 1.16f, 1.3f) }
                };
                Physics.world = mode == "wall" ? new[] { wall, Body(victim, 1.8f) } :
                    new[] { Body(victim, 1.8f) };
                Frame(dt: .12f, action: mode == "cancel" ? GameInput.MoveBack : null);
                Check(!GameObject.latest && DamageFeedback.count == 0 &&
                    victim.deathCount == (mode == "unconfirmed" ? 1 : 0), "Silent on " + mode);
            }
        }
    }
}
