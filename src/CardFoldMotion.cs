using System;

namespace CapsLockLite
{
    /// <summary>
    /// One damped spring in card-openness units. Value is real time integrated by
    /// the shared Motion scheduler; no UI control is referenced here, so the
    /// response, reversal and settle rules can be exercised deterministically.
    /// </summary>
    internal sealed class CardFoldSpring
    {
        internal const float DefaultOmega = 24f;
        internal const float DefaultDamping = 0.82f;
        internal const float PositionTolerance = 0.00045f;
        internal const float VelocityTolerance = 0.018f;
        private const float MaxStepSeconds = 0.004f;
        private const float MaxSliceSeconds = 0.25f;

        internal float Value;
        internal float Velocity;
        internal float Target;
        internal float Omega;
        internal float DampingRatio;

        internal CardFoldSpring(float from, float target, float initialVelocity, float omega, float dampingRatio)
        {
            Value = from;
            Target = target;
            Velocity = initialVelocity;
            Omega = omega;
            DampingRatio = dampingRatio;
        }

        /// <summary>
        /// Advances by real elapsed time. Small fixed sub-steps make the visible
        /// path independent of timer jitter. Returns true when it has settled on
        /// the exact target (Value is then snapped and Velocity is zero).
        /// </summary>
        internal bool Advance(float elapsedSeconds)
        {
            if (elapsedSeconds <= 0f) return IsWithinTolerance();
            if (elapsedSeconds > MaxSliceSeconds) elapsedSeconds = MaxSliceSeconds;
            float remaining = elapsedSeconds;
            while (remaining > 0.00001f)
            {
                float h = remaining < MaxStepSeconds ? remaining : MaxStepSeconds;
                float accel = Omega * Omega * (Target - Value)
                    - 2f * DampingRatio * Omega * Velocity;
                Velocity += accel * h;
                Value += Velocity * h;
                remaining -= h;
            }
            if (Math.Abs(Target - Value) <= PositionTolerance
                && Math.Abs(Velocity) <= VelocityTolerance)
            {
                Value = Target;
                Velocity = 0f;
                return true;
            }
            return false;
        }

        private bool IsWithinTolerance()
        {
            if (Math.Abs(Target - Value) <= PositionTolerance && Math.Abs(Velocity) <= VelocityTolerance)
            {
                Value = Target;
                Velocity = 0f;
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Shared choreography for the keyboard and mouse cards: "tidal fold".
    /// The frame leads on a gentle spring (about 1% opening overshoot), while
    /// the content follows the same openness curve a little later and tucks
    /// back into the card instead of being squashed. Both surfaces read their
    /// progress from this one place, so their rhythm and edge light cannot drift.
    /// </summary>
    internal static class CardFoldMotion
    {
        internal const float FollowDelay = 0.08f;
        internal const float MaxVisualOvershoot = 1.012f;
        internal const float KeyboardTrailLogical = 12f;
        internal const float KeyboardFadeFrom = 0.88f;
        internal const float MouseRevealStart = 0.84f;
        internal const float MouseRevealEnd = 0.975f;
        internal const float EnergyReferenceVelocity = 10f;

        /// <summary>Openness used for silhouettes: a tiny spring settle, never negative.</summary>
        internal static float Frame(float raw)
        {
            if (raw <= 0f) return 0f;
            if (raw >= MaxVisualOvershoot) return MaxVisualOvershoot;
            return raw;
        }

        /// <summary>Openness kept strictly in the two real layout states.</summary>
        internal static float Clamp01(float raw)
        {
            if (raw <= 0f) return 0f;
            if (raw >= 1f) return 1f;
            return raw;
        }

        /// <summary>Content trails the frame by a small normalized lag and finishes at its final pixel.</summary>
        internal static float Follow(float raw)
        {
            return Clamp01((raw - FollowDelay) / (1f - FollowDelay));
        }

        /// <summary>
        /// The mouse artwork only exists in the last slice of the unfold. Before
        /// that it would be a sliced glyph inside a narrow frame; fading the
        /// whole full-size drawing in behind the leading border keeps the motion
        /// fluid without ever showing a clipped label. Exactly 0 at the dock and
        /// exactly 1 once open (so the resting card is untouched).
        /// </summary>
        internal static float MouseReveal(float raw)
        {
            float t = Clamp01((raw - MouseRevealStart) / (MouseRevealEnd - MouseRevealStart));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Strength of the soft surface veil at the keyboard's moving bottom
        /// edge. The row being unfolded dissolves into the card instead of
        /// exposing a horizontal guillotine line through its glyphs. Full while
        /// the front is still crossing rows, fading to exactly zero as the last
        /// row lands; at/after open there is no veil at all.
        /// </summary>
        internal static float KeyboardVeil(float raw)
        {
            if (raw >= 1f) return 0f;
            if (raw <= KeyboardFadeFrom) return 1f;
            float t = Clamp01((1f - raw) / (1f - KeyboardFadeFrom));
            return t * t * (3f - 2f * t);
        }

        /// <summary>Subtle accent-on-border energy, zero at rest.</summary>
        internal static float Energy(float velocity)
        {
            float normalized = Math.Abs(velocity) / EnergyReferenceVelocity;
            if (normalized <= 0f) return 0f;
            if (normalized >= 1f) return 1f;
            return normalized;
        }

        /// <summary>Keyboard: final-size caps descend from below toward their resting place.</summary>
        internal static float KeyboardTrailDown(float raw, float scrolledPixels)
        {
            return scrolledPixels * (1f - Follow(raw));
        }

        /// <summary>
        /// Mouse: the full-size artwork is tucked by the remaining released width.
        /// It is fully out of the dock when closed and exactly at its final origin
        /// when open; at mid-flight the frame is ahead and the artwork follows.
        /// </summary>
        internal static float MouseTrailRight(float raw, int openWidth, int railWidth, int currentWidth)
        {
            int released = openWidth - currentWidth;
            if (released <= 0) return 0f;
            return released * (1f - Follow(raw));
        }
    }
}