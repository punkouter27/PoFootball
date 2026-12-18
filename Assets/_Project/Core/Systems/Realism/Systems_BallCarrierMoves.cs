using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_CarrierMoveKind
    {
        None = 0,
        Juke = 1,
        Truck = 2,
        CoverBall = 3,
        QbSlide = 4,
    }

    public readonly struct Systems_CarrierMoveEffect
    {
        public readonly Systems_CarrierMoveKind Move;
        public readonly Vector2 LateralImpulse;
        public readonly float SpeedScale;
        public readonly float TackleBreakBonus;
        public readonly float FumbleRiskMultiplier;
        public readonly float FatigueCost;
        public readonly bool GivesSelfUp;
        public readonly bool SlippedOnTurf;

        public Systems_CarrierMoveEffect(
            Systems_CarrierMoveKind move,
            Vector2 lateralImpulse,
            float speedScale,
            float tackleBreakBonus,
            float fumbleRiskMultiplier,
            float fatigueCost,
            bool givesSelfUp,
            bool slippedOnTurf)
        {
            Move = move;
            LateralImpulse = lateralImpulse;
            SpeedScale = speedScale;
            TackleBreakBonus = tackleBreakBonus;
            FumbleRiskMultiplier = fumbleRiskMultiplier;
            FatigueCost = fatigueCost;
            GivesSelfUp = givesSelfUp;
            SlippedOnTurf = slippedOnTurf;
        }
    }

    /// <summary>
    /// Active ball-carrier moves (Juke, Truck, CoverBall, QB Slide) with stamina/cooldown
    /// gating and wet-turf slip risk (#11).
    /// </summary>
    public static class Systems_BallCarrierMoves
    {
        public const int MOVE_COOLDOWN_TICKS = 35;

        /// <summary>
        /// Resolves a requested ball-carrier move into concrete physics, tackle-break,
        /// fumble-security, fatigue, and give-up effects.
        /// </summary>
        public static Systems_CarrierMoveEffect Execute(
            Systems_CarrierMoveKind requestedMove,
            Systems_PlayerRole role,
            Systems_PlayerTraits traits,
            float fatigue,
            float tractionScale,
            int ticksSinceLastMove,
            float lateralSign,
            float slipRoll01)
        {
            if (requestedMove == Systems_CarrierMoveKind.None)
            {
                return Neutral();
            }

            if (requestedMove == Systems_CarrierMoveKind.QbSlide)
            {
                // A quarterback giving himself up slides cleanly with zero fumble exposure.
                if (role == Systems_PlayerRole.Quarterback)
                {
                    return new Systems_CarrierMoveEffect(
                        Systems_CarrierMoveKind.QbSlide, Vector2.zero, 0f, 0f, 0f, 0.02f, true, false);
                }

                return Neutral();
            }

            if (requestedMove == Systems_CarrierMoveKind.CoverBall)
            {
                // Two hands over the ball in traffic: slashes fumble risk at a small speed cost.
                return new Systems_CarrierMoveEffect(
                    Systems_CarrierMoveKind.CoverBall, Vector2.zero, 0.88f, 0f, 0.35f, 0.01f, false, false);
            }

            if (ticksSinceLastMove < MOVE_COOLDOWN_TICKS || fatigue > 0.88f)
            {
                return Neutral();
            }

            if (requestedMove == Systems_CarrierMoveKind.Juke)
            {
                float wetPenalty = Mathf.Clamp01(1f - tractionScale);
                float slipChance = Mathf.Clamp01(wetPenalty * 0.55f * (1f - (traits.Agility * 0.3f)));
                bool slipped = slipRoll01 < slipChance;
                if (slipped)
                {
                    return new Systems_CarrierMoveEffect(
                        Systems_CarrierMoveKind.Juke, Vector2.zero, 0.45f, -0.2f, 1.15f, 0.08f, false, true);
                }

                float dir = lateralSign >= 0f ? 1f : -1f;
                float burst = (2.8f + (traits.Agility * 0.9f)) * Mathf.Clamp(tractionScale, 0.65f, 1f);
                return new Systems_CarrierMoveEffect(
                    Systems_CarrierMoveKind.Juke,
                    new Vector2(dir * burst, 0.3f),
                    0.96f,
                    0.22f + (traits.Agility * 0.1f),
                    1.1f,
                    0.07f,
                    false,
                    false);
            }

            // Truck / Lower shoulder
            float truckBonus = 0.25f + (traits.Strength * 0.15f);
            return new Systems_CarrierMoveEffect(
                Systems_CarrierMoveKind.Truck,
                Vector2.zero,
                0.92f,
                truckBonus,
                1.25f, // lowering shoulder exposes ball slightly more on big collisions
                0.09f,
                false,
                false);
        }

        private static Systems_CarrierMoveEffect Neutral()
        {
            return new Systems_CarrierMoveEffect(
                Systems_CarrierMoveKind.None, Vector2.zero, 1f, 0f, 1f, 0f, false, false);
        }
    }
}
