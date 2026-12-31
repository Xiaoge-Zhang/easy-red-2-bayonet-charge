using System;

namespace ER2BayonetCharge
{
    // No game flags or timers are borrowed for the rest period. Time advances
    // only on simulated player frames. A pending tap never speeds up movement.
    internal enum Phase { Ready, Pressed, Charging, Recovering }

    internal sealed class ChargeState
    {
        internal const float DefaultMaxSeconds = 10f;
        internal const float DefaultRestSeconds = 2.5f;
        internal float MaxSeconds { get; private set; } = DefaultMaxSeconds;
        internal float RestSeconds { get; private set; } = DefaultRestSeconds;
        internal const float RampSeconds = .4f;
        internal const float MaxSpeed = 1.35f;
        internal const float TipRadius = .20f;
        internal const float TipHeight = 1.16f;
        internal const float GroundClearance = .04f;
        internal const float Reach = 1.30f;
        internal Phase Mode { get; private set; }
        internal bool Active => Mode == Phase.Charging;
        internal bool Weak => Mode == Phase.Recovering;
        internal bool Pending => Mode == Phase.Pressed;
        private double elapsed;
        private float pressedAt;
        internal float Seconds => (float)elapsed;
        private float Ramp => Active ? Math.Clamp(Seconds / RampSeconds, 0f, 1f) : 0f;
        internal float Speed => 1f + (MaxSpeed - 1f) * Ramp;
        internal float Steering => 1f - .20f * Ramp;

        internal void Reset()
        {
            Mode = Phase.Ready;
            elapsed = 0;
        }

        internal void Press(float now)
        {
            if (Mode != Phase.Ready) return;
            Mode = Phase.Pressed;
            pressedAt = now;
        }

        internal bool ResolvePress(float now, float holdTime, bool released, bool held, bool eligible)
        {
            if (!Pending) return false;
            if (!eligible || now < pressedAt || now - pressedAt >= holdTime || (!held && !released))
            {
                Reset();
                return false;
            }
            return released;
        }

        // A valid tap only authorizes a launch. ER2 may refuse the required
        // stance change under cover, in which case the caller resets the tap.
        internal void Start(float maximum, float winded)
        {
            if (!Pending) return;
            // Both durations belong to this charge, even if the settings
            // menu is opened during the run or the subsequent recovery.
            MaxSeconds = maximum;
            RestSeconds = winded;
            Mode = Phase.Charging;
        }

        // Report the deadline before resetting, so the caller can record
        // the actual elapsed time including the last simulated frame.
        internal bool Advance(float dt)
        {
            if ((!Weak && !Active) || !float.IsFinite(dt) || dt <= 0) return false;
            elapsed += dt;
            return elapsed >= (Weak ? RestSeconds : MaxSeconds) - 1e-6;
        }

        internal bool Finish()
        {
            if (!Active) return false;
            Mode = Phase.Recovering;
            elapsed = 0;
            return true;
        }
    }
}
