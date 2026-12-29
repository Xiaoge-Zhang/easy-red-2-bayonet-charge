using System;
using UnityEngine;

namespace UnityEngine
{
    public static class AudioSettings { public static double dspTime; }
    public partial class AudioClip : Object { public float length = 1.8f; }
    public partial class AudioSource : Component
    {
        public AudioClip clip, boostedClip;
        public bool isPlaying, mute, overlapping, failOneShot;
        public float volume = 1f, time, spatialBlend, gain, pitch = 1f;
        public int stops, shots;
        public void Stop() { stops++; isPlaying = false; }
        public void Play() { isPlaying = true; time = 0; gain = 1f; }
        public void PlayOneShot(AudioClip sound, float scale)
        {
            if (failOneShot) throw new InvalidOperationException("Unavailable audio");
            overlapping |= isPlaying;
            shots++;
            boostedClip = sound;
            isPlaying = true;
            gain = scale;
        }
    }
}

public partial class Soldier
{
    // Simulate the two terminal playback paths without dropping the native
    // coroutine or callbacks for a rejected line.
    public void SayClip(AudioClip clip, bool priority)
    {
        if (!ER2BayonetCharge.Charge.AllowVoiceChange(this)) return;
        if (!priority && IsVoiceLocked) return;
        voiceSoundEmitter.Stop();
        voiceSoundEmitter.clip = clip;
        voiceSoundEmitter.Play();
    }
    public void StopTalking()
    {
        if (ER2BayonetCharge.Charge.AllowVoiceChange(this)) voiceSoundEmitter.Stop();
    }
}

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void ShoutVolume()
        {
            foreach (bool fps in new[] { true, false })
            foreach (float volume in new[] { .25f, .85f, 1f })
            {
                Init(); player.fps = fps;
                var emitter = player.voiceSoundEmitter;
                emitter.volume = volume;
                Begin();
                Check(emitter.boostedClip == player.chosenVoice && emitter.gain == 1.35f &&
                    emitter.stops == 1 && emitter.shots == 1 && !emitter.overlapping, "One boosted Charge line");
                Check(emitter.volume == volume && emitter.spatialBlend == (fps ? 0 : 1),
                    "Keep native voice level and perspective");
                player.speechCallback.Invoke(player.chosenVoice);
                Check(emitter.shots == 1 && emitter.stops == 1, "Ignore duplicate callbacks");
                emitter.clip = new AudioClip(); emitter.Play();
                Frame();
                Check(emitter.gain == 1 && emitter.volume == volume && emitter.stops == 1,
                    "Next ordinary voice retains original level");
            }
            foreach (string reason in new[] { "muted", "zero", "locked", "different line", "late", "stopped",
                "missing", "dead", "other unit", "cancelled", "online", "valid" })
            {
                Init(); player.deferVoice = true; Begin();
                var emitter = player.voiceSoundEmitter;
                emitter.clip = player.chosenVoice;
                emitter.Play();
                switch (reason)
                {
                    case "muted": emitter.mute = true; break;
                    case "zero": emitter.volume = 0; break;
                    case "locked": player.IsVoiceLocked = true; break;
                    case "different line": emitter.clip = new AudioClip(); break;
                    case "late": emitter.time = .25f; break;
                    case "stopped": emitter.isPlaying = false; break;
                    case "missing": player.voiceSoundEmitter = null; break;
                    case "dead": player.Kill(); break;
                    case "other unit": Soldier.local = new Soldier(); break;
                    case "cancelled": Frame(action: GameInput.MoveBack); break;
                    case "online": MatchData.data.isMultiplayer = true; break;
                    case "valid": Frame(); break;
                }
                player.speechCallback.Invoke(player.chosenVoice);
                int expected = reason == "valid" ? 1 : 0;
                Check(emitter.shots == expected && emitter.stops == expected && Plugin.Ready,
                    "Deferred voice callback " + reason);
                Check(Charge.AllowVoiceChange(player) == (expected == 0),
                    "Only an accepted charge line takes priority " + reason);
            }
            Init(); player.voiceSoundEmitter.failOneShot = true; Begin();
            Check(player.voiceSoundEmitter.isPlaying && player.voiceSoundEmitter.gain == 1 && Plugin.Ready,
                "Fall back to native shout on audio failure");
            Check(!Charge.AllowVoiceChange(player), "Native fallback still has priority");
        }

        private static void ShoutPriority()
        {
            foreach (bool fps in new[] { true, false })
            {
                Init(); player.fps = fps; Begin();
                var voice = player.voiceSoundEmitter;
                var other = new Soldier();
                var ordinary = new AudioClip();
                other.SayClip(ordinary, false);
                Check(other.voiceSoundEmitter.clip == ordinary && other.voiceSoundEmitter.isPlaying,
                    "Another soldier still speaks");
                other.Kill();
                player.SayClip(ordinary, false);
                player.StopTalking();
                player.isBleeding = true;
                Frame();
                player.SayClip(ordinary, true);
                Check(voice.isPlaying && voice.clip == player.chosenVoice && voice.stops == 1 &&
                    voice.shots == 1 && player.isBleeding, "Suppression, stop and pain do not cut off the line");
                Contact();
                player.SayClip(ordinary, false);
                Check(voice.clip == player.chosenVoice && voice.stops == 1,
                    "Enemy-down report cannot replace the shout in recovery");
                voice.isPlaying = false;
                player.SayClip(ordinary, false);
                Check(voice.clip == ordinary && voice.isPlaying && voice.gain == 1,
                    "First line after playback is accepted without waiting out recovery");

                Init(); player.fps = fps; Begin();
                voice = player.voiceSoundEmitter;
                player.IsInjured = true;
                Frame();
                Check(Charge.Mode == Phase.Ready && !Charge.AllowVoiceChange(player),
                    "Incapacitation resets movement without stealing a live shout");
                var dying = new AudioClip();
                player.deathAction = () => { Soldier.local = null; player.SayClip(dying, false); };
                player.Kill(); Frame();
                Check(voice.clip == dying && voice.isPlaying && voice.gain == 1 && player.deathCount == 1,
                    "Death voice wins immediately even after control loss");
                Init(); Begin(); player.Kill(); Frame();
                Check(!player.voiceSoundEmitter.isPlaying && Charge.AllowVoiceChange(player),
                    "Death without a voice clip leaves no charging audio");
            }
            Init(); Begin(); Frame(action: GameInput.MoveBack);
            Check(!Charge.AllowVoiceChange(player), "Ending movement does not cancel the audio");
            Pause.paused = true; player.voiceSoundEmitter.isPlaying = false; Frame(dt: 12f);
            AudioSettings.dspTime += 12;
            Pause.paused = false; player.voiceSoundEmitter.isPlaying = true; Frame();
            Check(!Charge.AllowVoiceChange(player), "Paused playback remains protected on resume");
            AudioSettings.dspTime += 4;
            Check(Charge.AllowVoiceChange(player), "Stale emitter cannot suppress later dialogue");
            foreach (var reason in new[] { "switched", "other scene", "online", "emitter", "new line", "destroyed", "mute" })
            {
                Init(); Begin();
                switch (reason)
                {
                    case "switched": Soldier.local = new Soldier(); break;
                    case "other scene": BattleManager.instance = new BattleManager(); break;
                    case "online": MatchData.data.isMultiplayer = true; break;
                    case "emitter": player.voiceSoundEmitter = new AudioSource(); break;
                    case "new line": player.voiceSoundEmitter.clip = new AudioClip(); break;
                    case "destroyed": player.voiceSoundEmitter.destroyed = true; break;
                    case "mute": player.voiceSoundEmitter.mute = true; break;
                }
                Check(Charge.AllowVoiceChange(player), "Release stale voice priority on " + reason);
            }
        }
    }
}
