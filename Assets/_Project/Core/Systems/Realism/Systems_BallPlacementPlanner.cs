using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_ThrowPlacementKind
    {
        StandardLead = 0,
        BackShoulder = 1,
        HighPointFade = 2,
        AwayFromLeverage = 3,
    }

    /// <summary>
    /// Leverage-aware ball placement (back-shoulder, high-point fade, away-from-leverage lead)
    /// and red-zone compression helper (#15).
    /// </summary>
    public static class Systems_BallPlacementPlanner
    {
        public const float BACK_SHOULDER_OFFSET_METRES = 1.25f;
        public const float LEVERAGE_AWAY_OFFSET_METRES = 0.85f;
        public const float HIGH_POINT_EXTRA_LOFT_MPS = 2.4f;

        /// <summary>
        /// Adjusts the raw lead point based on the nearest coverage defender's leverage and
        /// proximity to the end-zone back line.
        /// </summary>
        public static Vector2 AdjustTargetSpot(
            Vector2 receiverPos,
            Vector2 receiverVel,
            Vector2 standardLeadSpot,
            Vector2 nearestDefenderPos,
            bool hasDefender,
            out Systems_ThrowPlacementKind placement,
            out float extraVerticalLoft)
        {
            placement = Systems_ThrowPlacementKind.StandardLead;
            extraVerticalLoft = 0f;

            if (!hasDefender)
            {
                return ClampInsideEndZone(standardLeadSpot);
            }

            Vector2 defOffset = nearestDefenderPos - receiverPos;
            float defDist = defOffset.magnitude;

            // Near the back of the end zone or red-zone fade: high-point over trailing/tight corner.
            if (standardLeadSpot.y >= Systems_FieldModel.ATTACKING_GOAL_LINE_Y - 1.0f && defDist < 3.5f)
            {
                placement = Systems_ThrowPlacementKind.HighPointFade;
                extraVerticalLoft = HIGH_POINT_EXTRA_LOFT_MPS;
                float cornerSign = receiverPos.x >= 0f ? 1f : -1f;
                Vector2 fadeSpot = new Vector2(
                    standardLeadSpot.x + (cornerSign * 0.9f),
                    Mathf.Min(standardLeadSpot.y + 0.8f, Systems_FieldModel.ATTACKING_BACK_LINE_Y - 1.1f));
                return ClampInsideEndZone(fadeSpot);
            }

            // Defender over the top (goalside) and close while receiver is running vertically -> back-shoulder!
            if (defOffset.y > 0.6f && defOffset.y < 3.2f && Mathf.Abs(defOffset.x) < 1.8f && receiverVel.y > 4.5f)
            {
                placement = Systems_ThrowPlacementKind.BackShoulder;
                float outsideSign = receiverPos.x >= 0f ? 1f : -1f;
                Vector2 backShoulder = standardLeadSpot + new Vector2(outsideSign * 0.7f, -BACK_SHOULDER_OFFSET_METRES);
                return ClampInsideEndZone(backShoulder);
            }

            // Defender tight to one side -> throw away from defender's leverage shoulder.
            if (defDist < 3.2f && Mathf.Abs(defOffset.x) > 0.25f)
            {
                placement = Systems_ThrowPlacementKind.AwayFromLeverage;
                float awaySign = defOffset.x > 0f ? -1f : 1f;
                Vector2 shifted = standardLeadSpot + new Vector2(awaySign * LEVERAGE_AWAY_OFFSET_METRES, 0f);
                return ClampInsideEndZone(shifted);
            }

            return ClampInsideEndZone(standardLeadSpot);
        }

        private static Vector2 ClampInsideEndZone(Vector2 point)
        {
            return new Vector2(
                Mathf.Clamp(point.x, -Systems_FieldModel.HALF_WIDTH + 0.8f, Systems_FieldModel.HALF_WIDTH - 0.8f),
                Mathf.Min(point.y, Systems_FieldModel.ATTACKING_BACK_LINE_Y - 0.8f));
        }
    }
}
