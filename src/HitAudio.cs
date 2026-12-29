using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ER2BayonetCharge
{
    // Local hit feedback only. ER2 owns the clip, this mod owns the emitter.
    internal static class HitAudio
    {
        private static readonly string[] Assets = {
            "melee_sound_hit1", "impact_body_1", "impact_body_2", "impact_body_3", "foley_bodyimpact2"
        };
        private static readonly string[] Labels = {
            "Melee hit", "Body impact 1", "Body impact 2", "Body impact 3", "Body thud"
        };
        // Settings use one-based choice numbers. Apply gain once, relative
        // to the unmodified game clip, for both the preview and actual hit.
        internal const int DefaultChoice = 3;
        private static float GainFor(int index) => Assets[index] == "impact_body_2" ? 1.2f : 1.5f;
        internal static string SelectedSound => $"{Assets[selection]}, gain {GainFor(selection):F1}x";
        private const float MaxWait = .20f;
        private static readonly AudioClip[] clips = new AudioClip[Assets.Length];
        private static readonly int[] loads = new int[Assets.Length];
        private static readonly float[] requestedAt = new float[Assets.Length];
        private static int selection => Plugin.ImpactChoice.Value is >= 1 and <= 5
            ? Plugin.ImpactChoice.Value - 1 : DefaultChoice - 1;
        private static int preview = -1, heard = -1, strike;
        private static bool previewPending;
        private static float previewAt;
        private static GameObject root;
        private static AudioSource source;
        private static Il2CppStructArray<float> samples;
        private static int generation, hit;
        private static float contactedAt, startedAt;
        private static bool pending, observing, played, virtualized;

        // Preload outside the contact frame. A callback from a previous owner
        // or battle must never play a hit or repopulate the current cache.
        internal static void Prepare() => Prepare(selection);

        private static void Prepare(int index)
        {
            try
            {
                var clip = clips[index];
                string assetName = Assets[index];
                if (clip && clip.loadState is AudioDataLoadState.Loaded or AudioDataLoadState.Loading) return;
                if (loads[index] != 0 && Time.unscaledTime - requestedAt[index] < 4f) return;
                var battle = BattleManager.instance;
                if (!battle) return;
                requestedAt[index] = Time.unscaledTime;
                int token = loads[index] = ++generation;
                Il2CppSystem.Action<Object> complete = (Action<Object>)(asset =>
                {
                    if (loads[index] != token) return;
                    loads[index] = 0;
                    try
                    {
                        if (!Plugin.Ready || !battle || battle != BattleManager.instance) return;
                        var loaded = asset ? asset.TryCast<AudioClip>() : null;
                        if (!loaded || !string.Equals(loaded.name, assetName, StringComparison.OrdinalIgnoreCase))
                        {
                            Plugin.Info($"Hit audio preload failed. Expected {assetName} from er2sounds.");
                            return;
                        }
                        if (loaded.loadState == AudioDataLoadState.Unloaded) loaded.LoadAudioData();
                        clips[index] = loaded;
                        Plugin.Info($"Hit audio clip={loaded.name}, state={loaded.loadState}, duration={loaded.length:F3}s.");
                    }
                    catch (Exception e) { Plugin.Info("Hit audio clip unavailable. " + e.Message); }
                });
                battle.StartCoroutine(ItemsDatabase.LoadAsync(assetName, "er2sounds", false, complete, null));
            }
            catch (Exception e)
            {
                loads[index] = 0;
                Plugin.Info("Hit audio preload unavailable. " + e.Message);
            }
        }

        // Only called for a ready local soldier, outside UI, pause and recovery.
        // Browsing never changes the active clip. Commit only a successful preview.
        internal static void PreviewControls()
        {
            try
            {
                if (pending || observing) return;
                if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                {
                    if (Input.GetKeyDown(KeyCode.F9))
                    {
                        preview = (preview + 1) % Assets.Length;
                        heard = -1;
                        previewAt = Time.unscaledTime;
                        previewPending = true;
                        Prepare(preview);
                    }
                    else if (Input.GetKeyDown(KeyCode.F10) && heard >= 0)
                    {
                        Plugin.ImpactChoice.Value = heard + 1;
                        Plugin.Notify($"Saved hit {heard + 1} - {Labels[heard]}");
                        Plugin.Info($"Saved hit sound {heard + 1} ({Assets[heard]}).");
                        heard = -1;
                    }
                }
                if (!previewPending) return;
                if (Time.unscaledTime - previewAt > 2f)
                {
                    previewPending = false;
                    Plugin.Notify("Hit sound preview unavailable");
                    return;
                }
                var candidate = clips[preview];
                if (!candidate || candidate.loadState != AudioDataLoadState.Loaded) return;
                previewPending = false;
                Play(candidate, true);
                heard = preview;
                Plugin.Notify($"Hit {heard + 1}/5 - {Labels[heard]}   Ctrl+F10 to save");
            }
            catch (Exception e)
            {
                previewPending = false;
                heard = -1;
                Plugin.Info("Hit audio preview unavailable. " + e.Message);
            }
        }

        internal static void Contact()
        {
            previewPending = false;
            strike = selection;
            ++hit;
            pending = true;
            contactedAt = Time.unscaledTime;
            Prepare();
            Tick();
        }

        private static void Play(AudioClip clip, bool audition)
        {
            pending = false;
            // A fresh emitter and sample window keep history from a previous
            // hit out of the measurement. Only one is retained per soldier.
            if (root) Object.Destroy(root);
            samples = null;
            root = new GameObject("ER2BayonetCharge.Hit");
            source = root.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.priority = 32;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;

            // ER2 scales effects per emitter; the listener applies master gain.
            // PlayOneShot supports gain above the 0..1 source volume range.
            float fx = SavableData.Settings?.system?.fxsVolume ?? 1f;
            source.volume = float.IsFinite(fx) ? Math.Clamp(fx, 0f, 1f) : 0f;
            startedAt = Time.unscaledTime;
            played = virtualized = false;
            float gain = GainFor(audition ? preview : strike);
            source.PlayOneShot(clip, gain);
            if (audition)
            {
                Plugin.Info($"Hit preview {preview + 1}/5 - {clip.name}, gain={gain:F1}x.");
                return;
            }
            observing = true;
            Plugin.Info($"Hit audio #{hit} submitted {clip.name}, state={clip.loadState}, gain={gain:F1}x, " +
                $"FX={source.volume:F2}, master={AudioListener.volume:F2}, muted={source.mute}, " +
                $"listenerPaused={AudioListener.pause}, delay={(startedAt - contactedAt) * 1000:F0}ms.");
        }

        // PlayOneShot has no reliable timeSamples cursor. On later controller
        // updates, check only this emitter, never the mixed battlefield audio.
        internal static void Tick()
        {
            if (!pending && !observing) return;
            try
            {
                if (pending)
                {
                    var clip = clips[strike];
                    if (Time.unscaledTime - contactedAt > MaxWait)
                    {
                        pending = false;
                        string state = clip ? clip.loadState.ToString() : loads[strike] != 0 ? "loading" : "missing";
                        Plugin.Info($"Hit audio #{hit} skipped. Clip not ready in time ({state}).");
                        return;
                    }
                    if (clip && clip.loadState == AudioDataLoadState.Loaded) Play(clip, false);
                    return;
                }

                if (!source)
                {
                    observing = false;
                    Plugin.Info($"Hit audio #{hit} source lost before playback confirmation.");
                    return;
                }
                bool active = source.isPlaying;
                played |= active;
                virtualized |= source.isVirtual;
                samples ??= new Il2CppStructArray<float>(1024);
                source.GetOutputData(samples, 0);
                float peak = 0f;
                for (int i = 0, count = samples.Length; i < count; ++i)
                    peak = Math.Max(peak, Math.Abs(samples[i]));
                float elapsed = Time.unscaledTime - startedAt;
                if (peak > 0f && float.IsFinite(peak))
                {
                    observing = false;
                    Plugin.Info($"Hit audio #{hit} signal confirmed. Peak={peak:G4}, " +
                        $"playing={active}, virtual={source.isVirtual}, after={elapsed * 1000:F0}ms.");
                }
                else if ((played && !active) || elapsed >= 1f)
                {
                    observing = false;
                    Plugin.Info($"Hit audio #{hit} no signal detected. Playing observed={played}, " +
                        $"virtual observed={virtualized}, muted={source.mute}, FX={source.volume:F2}, " +
                        $"master={AudioListener.volume:F2}, listenerPaused={AudioListener.pause}.");
                }
            }
            catch (Exception e)
            {
                Plugin.Info($"Hit audio #{hit} {(observing ? "diagnostic" : "playback")} failed. " + e.Message);
                pending = observing = false;
            }
        }

        internal static void Reset()
        {
            ++generation;
            if (pending || observing)
                Plugin.Info($"Hit audio #{hit} reset before confirmation.");
            pending = observing = previewPending = false;
            preview = heard = -1;
            Array.Clear(loads, 0, loads.Length);
            Array.Clear(clips, 0, clips.Length);
            samples = null;
            try { if (root) Object.Destroy(root); }
            catch (Exception e) { Plugin.Info("Hit audio cleanup failed. " + e.Message); }
            root = null;
            source = null;
        }
    }
}
