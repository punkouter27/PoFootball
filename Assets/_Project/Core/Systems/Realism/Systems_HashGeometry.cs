using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_HashSide
    {
        LeftHash = -1,
        Middle = 0,
        RightHash = 1,
    }

    /// <summary>
    /// NFL hash mark spotting, field-vs.-boundary geometry, strength flipping,
    /// and angled field-goal geometry (#2).
    /// NFL hashes are 18 ft 6 in apart (9.25 ft = 2.8194 m from field center).
    /// </summary>
    public static class Systems_HashGeometry
    {
        /// <summary>Half the distance between NFL hash marks, in metres (9.25 ft).</summary>
        public const float NFL_HASH_HALF_WIDTH_METRES = 2.8194f;

        /// <summary>Clamps any dead-ball X coordinate onto the legal NFL hash band.</summary>
        public static float ClampSpotToHashes(float deadBallX)
        {
            return Mathf.Clamp(deadBallX, -NFL_HASH_HALF_WIDTH_METRES, NFL_HASH_HALF_WIDTH_METRES);
        }

        /// <summary>Classifies a ball spot into LeftHash, Middle, or RightHash.</summary>
        public static Systems_HashSide ClassifyHash(float spotX)
        {
            if (spotX < -0.5f)
            {
                return Systems_HashSide.LeftHash;
            }

            if (spotX > 0.5f)
            {
                return Systems_HashSide.RightHash;
            }

            return Systems_HashSide.Middle;
        }

        /// <summary>
        /// Direction (+1 = right, -1 = left) toward the WIDE ("field") side of the field.
        /// From the left hash, the wide side is +1 (right); from the right hash, -1 (left).
        /// </summary>
        public static float FieldSideSign(float spotX)
        {
            return spotX <= 0f ? 1f : -1f;
        }

        /// <summary>Direction toward the SHORT ("boundary") side of the field.</summary>
        public static float BoundarySideSign(float spotX)
        {
            return -FieldSideSign(spotX);
        }

        /// <summary>Metres from the spotted ball to the wide ("field") sideline.</summary>
        public static float FieldWidthMetres(float spotX)
        {
            return Systems_FieldModel.HALF_WIDTH + Mathf.Abs(ClampSpotToHashes(spotX));
        }

        /// <summary>Metres from the spotted ball to the short ("boundary") sideline.</summary>
        public static float BoundaryWidthMetres(float spotX)
        {
            return Systems_FieldModel.HALF_WIDTH - Mathf.Abs(ClampSpotToHashes(spotX));
        }

        /// <summary>
        /// Computes a formation slot's world X given the ball's hash spot and whether
        /// offensive strength is flipped (-1 mirrors strong-side right to strong-side left),
        /// clamped safely inside the sidelines.
        /// </summary>
        public static float ResolveSlotX(float slotOffsetX, float spotX, bool flipStrengthToLeft)
        {
            float oriented = flipStrengthToLeft ? -slotOffsetX : slotOffsetX;
            float margin = Systems_SimConstants.PLAYER_RADIUS + 0.5f;
            return Mathf.Clamp(
                spotX + oriented,
                -Systems_FieldModel.HALF_WIDTH + margin,
                Systems_FieldModel.HALF_WIDTH - margin);
        }

        /// <summary>
        /// Computes actual angled field-goal kick distance (yards) and angle (degrees)
        /// from a hash-spotted hold to the center of the uprights.
        /// </summary>
        public static void ComputeFieldGoalGeometry(
            float spotX,
            float lineOfScrimmageY,
            out float effectiveDistanceYards,
            out float angleDegrees)
        {
            float clampedX = ClampSpotToHashes(spotX);
            float holdY = lineOfScrimmageY - (Systems_SimConstants.PLACEKICK_DEPTH_YARDS * Systems_FieldModel.YARD);
            float forwardMetres = Mathf.Max(1f, Systems_FieldModel.ATTACKING_BACK_LINE_Y - holdY);
            float hypotenuseMetres = Mathf.Sqrt((clampedX * clampedX) + (forwardMetres * forwardMetres));

            effectiveDistanceYards = hypotenuseMetres / Systems_FieldModel.YARD;
            angleDegrees = Mathf.Atan2(-clampedX, forwardMetres) * Mathf.Rad2Deg;
        }
    }
}
