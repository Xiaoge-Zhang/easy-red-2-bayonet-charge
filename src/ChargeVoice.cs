using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        private const float ShoutGain = 1.35f;
        private static int voiceRequest, shoutBattle;
        private static Soldier speaker;
        private static AudioSource shoutSource;
        private static AudioClip shoutClip;
        private static double shoutDeadline, shoutPausedAt;
        private static bool notedInterruption;

        private static void PlayChargeVoice(Soldier soldier)
        {
            // SayCR invokes this callback immediately after the game tries to
            // play the chosen line. Voice data can load asynchronously.
            int request = ++voiceRequest;
            Il2CppSystem.Action<AudioClip> onClip = null;
            try
            {
                onClip = (Action<AudioClip>)(clip => BoostShout(soldier, clip, request));
            }
            catch (Exception error) { Plugin.Info("Using native shout volume. " + error.Message); }
            try
            {
                soldier.Say(VoiceManager.VoiceClip.charge, 0f, -1, onClip);
                Plugin.Info($"Charge voice requested. Faction={soldier.faction}.");
            }
            catch (Exception error)
            {
                Plugin.Info("Charge voice unavailable. " + error.Message);
            }
        }

        private static void BoostShout(Soldier soldier, AudioClip clip, int request)
        {
            if (request != voiceRequest) return;
            ++voiceRequest;
            try
            {
                if (!Plugin.Ready || !state.Active || suspended || !clip || !soldier || soldier != owner ||
                    soldier != Soldier.CurrentControlledSoldierOrNull() || !OnFoot(soldier) ||
                    soldier.IsVoiceLocked || !Solo(out int id) || id != battleId) return;
                var source = soldier.voiceSoundEmitter;
                // SayCR also reports rejected lines. Never start a suppressed
                // shout, interrupt other dialogue, or restart an audible line.
                if (!source || source.clip != clip || !source.isPlaying || source.mute ||
                    source.volume <= 0f || source.time > .035f) return;

                // Protect only a confirmed, audible launch. A failed gain
                // adjustment falls back to this same native line.
                double duration = clip.length / Math.Max(.1f, Math.Abs(source.pitch));
                if (double.IsFinite(duration) && duration > 0)
                {
                    shoutDeadline = AudioSettings.dspTime + duration + .25;
                    shoutPausedAt = -1;
                    speaker = soldier;
                    shoutBattle = id;
                    shoutSource = source;
                    shoutClip = clip;
                    notedInterruption = false;
                }

                // Unity caps AudioSource.volume at 1. Apply gain to just this
                // playback on the same spatialized emitter, with no overlap.
                source.Stop();
                try { source.PlayOneShot(clip, ShoutGain); }
                catch
                {
                    if (!source.isPlaying && source.clip == clip) source.Play();
                    throw;
                }
                Plugin.Info($"Charge shout gain applied: {ShoutGain:F2}x.");
            }
            catch (Exception error) { Plugin.Info("Charge voice boost unavailable. " + error.Message); }
        }

        // Both SayClip (including delayed pain, suppression and enemy-down
        // reports) and StopTalking can stop the speaker's one-shot. Do not
        // suppress the Say coroutine, touch other speakers, or lock squad AI.
        internal static bool AllowVoiceChange(Soldier __instance)
        {
            if (!Plugin.Ready || ReferenceEquals(speaker, null) || __instance != speaker) return true;
            if (!ShoutPlaying()) return true;
            if (!notedInterruption)
            {
                notedInterruption = true;
                Plugin.Info("Charge shout kept priority over a competing voice or stop request.");
            }
            return false;
        }

        // Independent of the movement state: an early hit, bleeding, or
        // recovery must not open the voice channel while the line is playing.
        private static bool ShoutPlaying()
        {
            if (ReferenceEquals(speaker, null)) return false;
            try
            {
                if (Plugin.Ready && speaker && shoutSource && shoutClip &&
                    speaker.voiceSoundEmitter == shoutSource && shoutSource.clip == shoutClip)
                {
                    // Native death marks the actor dead before playing its cry.
                    // Only stop our own remaining audio, never the replacement.
                    if (speaker.IsDead)
                    {
                        if (shoutSource.isPlaying) shoutSource.Stop();
                        Plugin.Info("Charge shout released on speaker death.");
                    }
                    else if (Solo(out int id) && id == shoutBattle &&
                        speaker == Soldier.CurrentControlledSoldierOrNull() &&
                        !shoutSource.mute && shoutSource.volume > 0f)
                    {
                        // PlayOneShot does not advance source.time. Actual source
                        // playback is authoritative, with an audio-clock failsafe.
                        double now = AudioSettings.dspTime;
                        if (Pause.IsPaused() || Time.timeScale <= 0f)
                        {
                            // Some pauses suspend the emitter but keep the
                            // audio clock running for menu sounds.
                            if (shoutPausedAt < 0) shoutPausedAt = now;
                            return true;
                        }
                        if (shoutPausedAt >= 0)
                        {
                            shoutDeadline += now - shoutPausedAt;
                            shoutPausedAt = -1;
                        }
                        if (shoutSource.isPlaying && now < shoutDeadline) return true;
                    }
                }
            }
            catch (Exception error) { Plugin.Info("Releasing charge voice priority. " + error.Message); }
            speaker = null;
            shoutSource = null;
            shoutClip = null;
            return false;
        }
    }
}
