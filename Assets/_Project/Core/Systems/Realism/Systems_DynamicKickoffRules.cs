using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_DynamicKickoffOutcome
    {
        LiveReturn = 0,
        TouchbackAt35 = 1, // Landed in or flew through end zone on the fly
        TouchbackAt20 = 2, // Hit landing zone (20-to-goal), then bounced into end zone
        ShortOfLandingZonePenaltyAt40 = 3, // Landed short of opponent's 20
        OutOfBoundsPenaltyAt40 = 4, // Went out of bounds untouched
    }

    /// <summary>
    /// Authentic 2025 NFL Dynamic Kickoff alignment, movement-freeze rules,
    /// landing-zone spotting (own 20 / 35 / 40), and declared-onside eligibility (#16).
    /// </summary>
    public static class Systems_DynamicKickoffRules
    {
        public const float KICK_RESTRAINING_OFFSET_YARDS = 25f;   // Kicking coverage at receiver's 40
        public const float SETUP_ZONE_FRONT_OFFSET_YARDS = 30f;   // Return blockers front at receiver's 35
        public const float SETUP_ZONE_BACK_OFFSET_YARDS = 35f;    // Return blockers back at receiver's 30
        public const float LANDING_ZONE_START_FROM_GOAL_YARDS = 20f;
        public const float SHORT_KICK_SPOT_YARD_LINE = 40f;
        public const float BOUNCE_TOUCHBACK_YARD_LINE = 20f;

        /// <summary>
        /// Dynamic Kickoff rule: all coverage and setup-zone players are frozen until the
        /// ball hits the ground in the landing zone or is touched by a returner.
        /// </summary>
        public static bool CanCoverageAndBlockersMove(
            bool isOnsideKick, bool ballHitLandingZone, bool ballTouchedByReturner)
        {
            return isOnsideKick || ballHitLandingZone || ballTouchedByReturner;
        }

        /// <summary>
        /// Under Dynamic Kickoff rules, an onside kick must be declared and is only legal
        /// in the 4th quarter by the trailing team.
        /// </summary>
        public static bool IsDeclaredOnsideLegal(int quarter, int kickingTeamScoreMargin)
        {
            return quarter >= 4 && kickingTeamScoreMargin < 0;
        }

        /// <summary>Returns whether a landing Y coordinate is inside the 20-to-goal landing zone.</summary>
        public static bool IsInLandingZone(float landingY)
        {
            float landingZoneStartY = Systems_FieldModel.ATTACKING_GOAL_LINE_Y
                - (LANDING_ZONE_START_FROM_GOAL_YARDS * Systems_FieldModel.YARD);
            return landingY >= landingZoneStartY && landingY < Systems_FieldModel.ATTACKING_GOAL_LINE_Y;
        }

        /// <summary>
        /// Resolves Dynamic Kickoff dead-ball spotting and outcome according to landing zone rules.
        /// </summary>
        public static Systems_DynamicKickoffOutcome ResolveKickoffLanding(
            Vector2 firstLandingSpot,
            bool wentOutOfBoundsUntouched,
            bool bouncedIntoEndZone,
            bool fieldedLiveInLandingZone,
            out float receivingTeamSpotYardLine)
        {
            if (wentOutOfBoundsUntouched)
            {
                receivingTeamSpotYardLine = Systems_GameRules.KICKOFF_OUT_OF_BOUNDS_YARD_LINE;
                return Systems_DynamicKickoffOutcome.OutOfBoundsPenaltyAt40;
            }

            if (firstLandingSpot.y >= Systems_FieldModel.ATTACKING_GOAL_LINE_Y)
            {
                receivingTeamSpotYardLine = Systems_GameRules.KICKOFF_TOUCHBACK_YARD_LINE;
                return Systems_DynamicKickoffOutcome.TouchbackAt35;
            }

            if (!IsInLandingZone(firstLandingSpot.y))
            {
                receivingTeamSpotYardLine = SHORT_KICK_SPOT_YARD_LINE;
                return Systems_DynamicKickoffOutcome.ShortOfLandingZonePenaltyAt40;
            }

            if (bouncedIntoEndZone && !fieldedLiveInLandingZone)
            {
                receivingTeamSpotYardLine = BOUNCE_TOUCHBACK_YARD_LINE;
                return Systems_DynamicKickoffOutcome.TouchbackAt20;
            }

            float yardsFromGoal = Systems_FieldModel.YardsToAttackingGoal(firstLandingSpot.y);
            receivingTeamSpotYardLine = Mathf.Clamp(yardsFromGoal, 1f, 99f);
            return Systems_DynamicKickoffOutcome.LiveReturn;
        }

        /// <summary>
        /// Computes a player's 2025 Dynamic Kickoff alignment offset (relative to kickoff LOS at own 35)
        /// for both kicking coverage (at opponent 40) and return setup zone (at opponent 35..30).
        /// </summary>
        public static Vector2 DynamicKickoffSlotOffset(int absoluteSlot)
        {
            float yard = Systems_FieldModel.YARD;

            // Kicker stays at the tee (own 35).
            if (absoluteSlot == Systems_FormationBook.QUARTERBACK_SLOT_INDEX)
            {
                return new Vector2(0f, -0.3f);
            }

            // Kicking team coverage (slots 0..10 except QB): 10 players spread along opponent's 40.
            if (absoluteSlot < Systems_FormationBook.SLOTS_PER_SIDE)
            {
                int lane = absoluteSlot < Systems_FormationBook.QUARTERBACK_SLOT_INDEX
                    ? absoluteSlot
                    : absoluteSlot - 1;
                float x = Mathf.Lerp(-20f, 20f, lane / 9f);
                return new Vector2(x, KICK_RESTRAINING_OFFSET_YARDS * yard);
            }

            // Returners (two safeties): deep inside the landing zone (near 5-yard line).
            if (absoluteSlot == Systems_FormationBook.FREE_SAFETY_SLOT_INDEX)
            {
                return new Vector2(-5.5f, 60f * yard);
            }

            if (absoluteSlot == Systems_FormationBook.STRONG_SAFETY_SLOT_INDEX)
            {
                return new Vector2(5.5f, 60f * yard);
            }

            // Setup zone blockers (9 men across opponent's 35 and 30).
            int idx = absoluteSlot - Systems_FormationBook.SLOTS_PER_SIDE;
            bool frontRow = idx < 7;
            float setupY = (frontRow ? SETUP_ZONE_FRONT_OFFSET_YARDS : SETUP_ZONE_BACK_OFFSET_YARDS) * yard;
            float setupX = frontRow
                ? Mathf.Lerp(-18f, 18f, idx / 6f)
                : (idx == 7 ? -8f : 8f);
            return new Vector2(setupX, setupY);
        }
    }
}
