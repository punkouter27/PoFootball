using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_CoverageShell
    {
        Cover0Man = 0,
        Cover1Robber = 1,
        Cover2Zone = 2,
        Tampa2 = 3,
        Cover3Sky = 4,
        Cover3Match = 5,
        Cover4Quarters = 6,
    }

    public enum Systems_ZoneAssignment
    {
        Man = 0,
        DeepMiddleThird = 1,
        DeepLeftThird = 2,
        DeepRightThird = 3,
        DeepLeftHalf = 4,
        DeepRightHalf = 5,
        DeepQuarterOutsideLeft = 6,
        DeepQuarterInsideLeft = 7,
        DeepQuarterInsideRight = 8,
        DeepQuarterOutsideRight = 9,
        CurlFlatLeft = 10,
        CurlFlatRight = 11,
        HookCurlLeft = 12,
        MiddleHole = 13,
        HookCurlRight = 14,
        CloudFlatLeft = 15,
        CloudFlatRight = 16,
        RobberHole = 17,
        Blitz = 18,
    }

    /// <summary>
    /// True zone coverage landmarks and pattern-matching carry rules (#1).
    /// Replaces the single deep-middle fallback with Cover 2/Tampa 2, Cover 3/Match,
    /// Cover 4 Quarters, and Cover 1 Robber drop geometry plus vertical-threat matching.
    /// Zero-allocation pure math suitable for both scripted defense and coordinator tools.
    /// </summary>
    public static class Systems_ZoneCoveragePlanner
    {
        public const float PATTERN_MATCH_TRIGGER_DEPTH_YARDS = 8.0f;
        public const float PATTERN_MATCH_LATERAL_WINDOW_METRES = 5.5f;
        public const float ZONE_BALL_LEAN_FACTOR = 0.25f;

        /// <summary>Maps a defensive formation to its authentic coverage shell.</summary>
        public static Systems_CoverageShell ShellFor(Systems_DefensiveFormation formation)
        {
            switch (formation)
            {
                case Systems_DefensiveFormation.Cover2:
                    return Systems_CoverageShell.Cover2Zone;
                case Systems_DefensiveFormation.Cover3:
                    return Systems_CoverageShell.Cover3Match;
                case Systems_DefensiveFormation.Nickel:
                    return Systems_CoverageShell.Cover4Quarters;
                case Systems_DefensiveFormation.ZeroBlitz:
                    return Systems_CoverageShell.Cover0Man;
                case Systems_DefensiveFormation.Bear46:
                    return Systems_CoverageShell.Cover1Robber;
                case Systems_DefensiveFormation.FourThreeOver:
                    return Systems_CoverageShell.Cover3Sky;
                case Systems_DefensiveFormation.FourThreeUnder:
                    return Systems_CoverageShell.Tampa2;
                default:
                    return Systems_CoverageShell.Cover1Robber;
            }
        }

        /// <summary>Returns whether a defensive formation uses zone/pattern-match rules rather than pure man.</summary>
        public static bool UsesZoneRules(Systems_DefensiveFormation formation)
        {
            Systems_CoverageShell shell = ShellFor(formation);
            return shell != Systems_CoverageShell.Cover0Man
                && shell != Systems_CoverageShell.Cover1Robber;
        }

        /// <summary>Returns the defender's zone or man assignment for a given coverage shell and absolute slot (11..21).</summary>
        public static Systems_ZoneAssignment AssignmentFor(Systems_CoverageShell shell, int defenderSlot)
        {
            // Defensive line slots 11..14 rush.
            if (defenderSlot < Systems_FormationBook.SLOTS_PER_SIDE + 4)
            {
                return Systems_ZoneAssignment.Blitz;
            }

            switch (shell)
            {
                case Systems_CoverageShell.Cover2Zone:
                case Systems_CoverageShell.Tampa2:
                    switch (defenderSlot)
                    {
                        case Systems_FormationBook.CORNERBACK_LEFT_SLOT_INDEX:
                            return Systems_ZoneAssignment.CloudFlatLeft;
                        case Systems_FormationBook.CORNERBACK_RIGHT_SLOT_INDEX:
                            return Systems_ZoneAssignment.CloudFlatRight;
                        case Systems_FormationBook.FREE_SAFETY_SLOT_INDEX:
                            return Systems_ZoneAssignment.DeepLeftHalf;
                        case Systems_FormationBook.STRONG_SAFETY_SLOT_INDEX:
                            return Systems_ZoneAssignment.DeepRightHalf;
                        case Systems_FormationBook.LINEBACKER_MIDDLE_SLOT_INDEX:
                            return shell == Systems_CoverageShell.Tampa2
                                ? Systems_ZoneAssignment.DeepMiddleThird
                                : Systems_ZoneAssignment.MiddleHole;
                        case Systems_FormationBook.LINEBACKER_STRONG_SLOT_INDEX:
                            return Systems_ZoneAssignment.HookCurlRight;
                        default:
                            return Systems_ZoneAssignment.HookCurlLeft;
                    }

                case Systems_CoverageShell.Cover3Sky:
                case Systems_CoverageShell.Cover3Match:
                    switch (defenderSlot)
                    {
                        case Systems_FormationBook.CORNERBACK_LEFT_SLOT_INDEX:
                            return Systems_ZoneAssignment.DeepLeftThird;
                        case Systems_FormationBook.CORNERBACK_RIGHT_SLOT_INDEX:
                            return Systems_ZoneAssignment.DeepRightThird;
                        case Systems_FormationBook.FREE_SAFETY_SLOT_INDEX:
                            return Systems_ZoneAssignment.DeepMiddleThird;
                        case Systems_FormationBook.STRONG_SAFETY_SLOT_INDEX:
                            return Systems_ZoneAssignment.CurlFlatRight;
                        case Systems_FormationBook.LINEBACKER_MIDDLE_SLOT_INDEX:
                            return Systems_ZoneAssignment.MiddleHole;
                        case Systems_FormationBook.LINEBACKER_STRONG_SLOT_INDEX:
                            return Systems_ZoneAssignment.HookCurlRight;
                        default:
                            return Systems_ZoneAssignment.CurlFlatLeft;
                    }

                case Systems_CoverageShell.Cover4Quarters:
                    switch (defenderSlot)
                    {
                        case Systems_FormationBook.CORNERBACK_LEFT_SLOT_INDEX:
                            return Systems_ZoneAssignment.DeepQuarterOutsideLeft;
                        case Systems_FormationBook.FREE_SAFETY_SLOT_INDEX:
                            return Systems_ZoneAssignment.DeepQuarterInsideLeft;
                        case Systems_FormationBook.STRONG_SAFETY_SLOT_INDEX:
                            return Systems_ZoneAssignment.DeepQuarterInsideRight;
                        case Systems_FormationBook.CORNERBACK_RIGHT_SLOT_INDEX:
                            return Systems_ZoneAssignment.DeepQuarterOutsideRight;
                        case Systems_FormationBook.LINEBACKER_MIDDLE_SLOT_INDEX:
                            return Systems_ZoneAssignment.MiddleHole;
                        case Systems_FormationBook.LINEBACKER_STRONG_SLOT_INDEX:
                            return Systems_ZoneAssignment.CurlFlatRight;
                        default:
                            return Systems_ZoneAssignment.CurlFlatLeft;
                    }

                case Systems_CoverageShell.Cover1Robber:
                    if (defenderSlot == Systems_FormationBook.FREE_SAFETY_SLOT_INDEX)
                    {
                        return Systems_ZoneAssignment.DeepMiddleThird;
                    }

                    if (defenderSlot == Systems_FormationBook.LINEBACKER_MIDDLE_SLOT_INDEX)
                    {
                        return Systems_ZoneAssignment.RobberHole;
                    }

                    return Systems_ZoneAssignment.Man;

                default:
                    return defenderSlot == Systems_FormationBook.LINEBACKER_MIDDLE_SLOT_INDEX
                        ? Systems_ZoneAssignment.Blitz
                        : Systems_ZoneAssignment.Man;
            }
        }

        /// <summary>
        /// Computes the world-space landmark for a zone assignment relative to LOS and spot X,
        /// incorporating QB-eye/ball lean and clamping cleanly inside playable boundaries.
        /// </summary>
        public static Vector2 ComputeLandmark(
            Systems_ZoneAssignment assignment,
            float lineOfScrimmageY,
            float spotX,
            Vector2 ballPosition)
        {
            float yard = Systems_FieldModel.YARD;
            float halfWidth = Systems_FieldModel.HALF_WIDTH;
            float xOffset;
            float depthYards;

            switch (assignment)
            {
                case Systems_ZoneAssignment.DeepMiddleThird:
                    xOffset = 0f;
                    depthYards = 16.5f;
                    break;
                case Systems_ZoneAssignment.DeepLeftThird:
                    xOffset = -halfWidth * 0.58f;
                    depthYards = 14.5f;
                    break;
                case Systems_ZoneAssignment.DeepRightThird:
                    xOffset = halfWidth * 0.58f;
                    depthYards = 14.5f;
                    break;
                case Systems_ZoneAssignment.DeepLeftHalf:
                    xOffset = -halfWidth * 0.42f;
                    depthYards = 16.0f;
                    break;
                case Systems_ZoneAssignment.DeepRightHalf:
                    xOffset = halfWidth * 0.42f;
                    depthYards = 16.0f;
                    break;
                case Systems_ZoneAssignment.DeepQuarterOutsideLeft:
                    xOffset = -halfWidth * 0.68f;
                    depthYards = 13.5f;
                    break;
                case Systems_ZoneAssignment.DeepQuarterInsideLeft:
                    xOffset = -halfWidth * 0.24f;
                    depthYards = 13.5f;
                    break;
                case Systems_ZoneAssignment.DeepQuarterInsideRight:
                    xOffset = halfWidth * 0.24f;
                    depthYards = 13.5f;
                    break;
                case Systems_ZoneAssignment.DeepQuarterOutsideRight:
                    xOffset = halfWidth * 0.68f;
                    depthYards = 13.5f;
                    break;
                case Systems_ZoneAssignment.CloudFlatLeft:
                    xOffset = -halfWidth * 0.62f;
                    depthYards = 4.5f;
                    break;
                case Systems_ZoneAssignment.CloudFlatRight:
                    xOffset = halfWidth * 0.62f;
                    depthYards = 4.5f;
                    break;
                case Systems_ZoneAssignment.CurlFlatLeft:
                    xOffset = -halfWidth * 0.48f;
                    depthYards = 6.5f;
                    break;
                case Systems_ZoneAssignment.CurlFlatRight:
                    xOffset = halfWidth * 0.48f;
                    depthYards = 6.5f;
                    break;
                case Systems_ZoneAssignment.HookCurlLeft:
                    xOffset = -halfWidth * 0.22f;
                    depthYards = 7.5f;
                    break;
                case Systems_ZoneAssignment.HookCurlRight:
                    xOffset = halfWidth * 0.22f;
                    depthYards = 7.5f;
                    break;
                case Systems_ZoneAssignment.RobberHole:
                    xOffset = 0f;
                    depthYards = 9.0f;
                    break;
                default: // MiddleHole
                    xOffset = 0f;
                    depthYards = 8.0f;
                    break;
            }

            float baseX = Mathf.Clamp(spotX + xOffset, -halfWidth + 1.5f, halfWidth - 1.5f);
            float leanX = Mathf.Lerp(baseX, ballPosition.x, ZONE_BALL_LEAN_FACTOR);
            float y = Mathf.Min(
                lineOfScrimmageY + (depthYards * yard),
                Systems_FieldModel.ATTACKING_BACK_LINE_Y - 1.0f);

            return new Vector2(
                Mathf.Clamp(leanX, -halfWidth + 1.2f, halfWidth - 1.2f),
                y);
        }

        /// <summary>
        /// Pattern-match resolver: checks whether an offensive receiver is threatening vertically
        /// inside this defender's zone landmark. If matched, returns a goalside leverage point
        /// carrying the receiver; otherwise returns the zone landmark.
        /// </summary>
        public static Vector2 ResolveZoneOrPatternMatch(
            Systems_CoverageShell shell,
            int defenderSlot,
            float lineOfScrimmageY,
            float spotX,
            Vector2 ballPosition,
            Systems_PlayerRegistry registry)
        {
            Systems_ZoneAssignment assignment = AssignmentFor(shell, defenderSlot);
            Vector2 landmark = ComputeLandmark(assignment, lineOfScrimmageY, spotX, ballPosition);

            if (registry == null || !SupportsPatternMatch(shell, assignment))
            {
                return landmark;
            }

            bool isDeepZone = IsDeepZone(assignment);
            float triggerY = lineOfScrimmageY + (PATTERN_MATCH_TRIGGER_DEPTH_YARDS * Systems_FieldModel.YARD);

            Systems_IPlayerHandle matched = null;
            float bestDistSq = float.MaxValue;

            for (int slot = 0; slot < Systems_FormationBook.SLOTS_PER_SIDE; slot++)
            {
                Systems_IPlayerHandle receiver = registry.Get(slot);
                if (receiver == null || !receiver.Role.IsEligibleReceiver())
                {
                    continue;
                }

                float dx = Mathf.Abs(receiver.Position.x - landmark.x);
                if (dx > PATTERN_MATCH_LATERAL_WINDOW_METRES)
                {
                    continue;
                }

                bool threatensVertically = receiver.Position.y >= triggerY && receiver.Velocity.y > 2.0f;
                bool insideUnderneathWindow = !isDeepZone
                    && receiver.Position.y >= lineOfScrimmageY + (2f * Systems_FieldModel.YARD)
                    && receiver.Position.y <= landmark.y + 3.0f;

                if ((isDeepZone && threatensVertically) || insideUnderneathWindow)
                {
                    float distSq = (receiver.Position - landmark).sqrMagnitude;
                    if (distSq < bestDistSq)
                    {
                        bestDistSq = distSq;
                        matched = receiver;
                    }
                }
            }

            if (matched == null)
            {
                return landmark;
            }

            // Carry goalside of the matched vertical threat with cushion.
            float carryY = Mathf.Min(
                matched.Position.y + Systems_SimConstants.COVERAGE_CUSHION,
                Systems_FieldModel.ATTACKING_BACK_LINE_Y - 0.8f);
            float carryX = Mathf.Lerp(matched.Position.x, landmark.x, 0.2f);
            return new Vector2(
                Mathf.Clamp(carryX, -Systems_FieldModel.HALF_WIDTH + 1f, Systems_FieldModel.HALF_WIDTH - 1f),
                carryY);
        }

        private static bool SupportsPatternMatch(Systems_CoverageShell shell, Systems_ZoneAssignment assignment)
        {
            if (assignment == Systems_ZoneAssignment.Man || assignment == Systems_ZoneAssignment.Blitz)
            {
                return false;
            }

            return shell == Systems_CoverageShell.Cover3Match
                || shell == Systems_CoverageShell.Cover4Quarters
                || shell == Systems_CoverageShell.Cover2Zone
                || shell == Systems_CoverageShell.Tampa2
                || shell == Systems_CoverageShell.Cover3Sky;
        }

        private static bool IsDeepZone(Systems_ZoneAssignment assignment)
        {
            switch (assignment)
            {
                case Systems_ZoneAssignment.DeepMiddleThird:
                case Systems_ZoneAssignment.DeepLeftThird:
                case Systems_ZoneAssignment.DeepRightThird:
                case Systems_ZoneAssignment.DeepLeftHalf:
                case Systems_ZoneAssignment.DeepRightHalf:
                case Systems_ZoneAssignment.DeepQuarterOutsideLeft:
                case Systems_ZoneAssignment.DeepQuarterInsideLeft:
                case Systems_ZoneAssignment.DeepQuarterInsideRight:
                case Systems_ZoneAssignment.DeepQuarterOutsideRight:
                    return true;
                default:
                    return false;
            }
        }
    }
}
