using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>Standard NFL two-digit offensive personnel groupings (RBs, TEs).</summary>
    public enum Systems_OffensivePersonnel
    {
        P21_Base = 0,     // 2 RB (HB+FB), 1 TE, 2 WR
        P11_Spread = 1,   // 1 RB, 1 TE, 3 WR (FB flexes to Slot WR)
        P12_TwoTight = 2, // 1 RB, 2 TE, 2 WR (FB flexes to inline/wing TE)
        P10_FourWide = 3, // 1 RB, 0 TE, 4 WR (FB + TE flex wide)
        P22_Heavy = 4,    // 2 RB, 2 TE, 1 WR (Goal-line/short-yardage)
        P00_Empty = 5,    // 0 RB, 1 TE, 4 WR (Both backs split wide)
    }

    public enum Systems_DefensivePackage
    {
        Base43 = 0,    // 4 DL, 3 LB, 2 CB, 2 S
        Nickel = 1,    // 4 DL, 2 LB, 3 CB (Sam walks out as Nickel CB), 2 S
        Dime = 2,      // 4 DL, 1 LB, 4 CB (Sam+Will as DBs), 2 S
        GoalLine = 3,  // 5 DL / Heavy box
    }

    public enum Systems_AlignmentVariation
    {
        Balanced = 0,
        TripsRight = 1,
        BunchRight = 2,
        EmptySpread = 3,
        HeavyJumbo = 4,
    }

    /// <summary>
    /// Modern offensive personnel packages (11, 12, 21, 10, 22, Empty), defensive sub-packages
    /// (Base, Nickel, Dime, GoalLine), alignment variations (Trips, Bunch, Empty), and
    /// handoff-legality gating so flexed-out backs are never called on broken handoffs (#3).
    /// Preserves fixed 11-slot brain indexing while dynamically positioning skill slots.
    /// </summary>
    public static class Systems_PersonnelPackage
    {
        /// <summary>Recommends an offensive personnel grouping from down, distance, and field position.</summary>
        public static Systems_OffensivePersonnel SelectOffense(
            int down, float yardsToGo, float yardsToGoal, bool trailingLate)
        {
            if (yardsToGoal <= 4f || (down >= 3 && yardsToGo <= 1.5f))
            {
                return Systems_OffensivePersonnel.P22_Heavy;
            }

            if (trailingLate && yardsToGo >= 7f)
            {
                return Systems_OffensivePersonnel.P00_Empty;
            }

            if (down == 3 && yardsToGo >= 8f)
            {
                return Systems_OffensivePersonnel.P10_FourWide;
            }

            if (down == 1 && yardsToGo >= 9.5f)
            {
                return Systems_OffensivePersonnel.P12_TwoTight;
            }

            return Systems_OffensivePersonnel.P11_Spread;
        }

        /// <summary>Matches the defense's personnel sub-package to the offense's grouping.</summary>
        public static Systems_DefensivePackage MatchDefense(Systems_OffensivePersonnel offense)
        {
            switch (offense)
            {
                case Systems_OffensivePersonnel.P10_FourWide:
                case Systems_OffensivePersonnel.P00_Empty:
                    return Systems_DefensivePackage.Dime;
                case Systems_OffensivePersonnel.P11_Spread:
                    return Systems_DefensivePackage.Nickel;
                case Systems_OffensivePersonnel.P22_Heavy:
                    return Systems_DefensivePackage.GoalLine;
                default:
                    return Systems_DefensivePackage.Base43;
            }
        }

        /// <summary>Number of wide receivers on the field in this offensive grouping.</summary>
        public static int ReceiverCount(Systems_OffensivePersonnel personnel)
        {
            switch (personnel)
            {
                case Systems_OffensivePersonnel.P11_Spread:
                    return 3;
                case Systems_OffensivePersonnel.P10_FourWide:
                case Systems_OffensivePersonnel.P00_Empty:
                    return 4;
                case Systems_OffensivePersonnel.P22_Heavy:
                    return 1;
                default:
                    return 2;
            }
        }

        /// <summary>
        /// Computes alignment offset (relative to LOS and spot X) for an offensive slot (0..10)
        /// under a specific personnel package and alignment variation.
        /// </summary>
        public static Vector2 ResolveOffenseOffset(
            Systems_OffensiveFormation baseFormation,
            Systems_OffensivePersonnel personnel,
            Systems_AlignmentVariation variation,
            int slotIndex)
        {
            Systems_FormationSlot baseSlot = Systems_FormationBook.OffenseSlot(baseFormation, slotIndex);
            Vector2 offset = new Vector2(baseSlot.OffsetX, baseSlot.OffsetY);

            // Flex fullback (slot 9) into slot WR or second TE when not in 2-back sets.
            if (slotIndex == Systems_FormationBook.FULLBACK_SLOT_INDEX)
            {
                switch (personnel)
                {
                    case Systems_OffensivePersonnel.P11_Spread:
                        offset = variation == Systems_AlignmentVariation.BunchRight
                            ? new Vector2(9.2f, -1.7f)
                            : new Vector2(7.5f, -1.6f);
                        break;
                    case Systems_OffensivePersonnel.P10_FourWide:
                    case Systems_OffensivePersonnel.P00_Empty:
                        offset = new Vector2(-7.8f, -1.6f);
                        break;
                    case Systems_OffensivePersonnel.P12_TwoTight:
                    case Systems_OffensivePersonnel.P22_Heavy:
                        offset = new Vector2(-4.5f, -1.2f);
                        break;
                }
            }

            // In Empty, split the halfback (slot 10) out to the wide slot.
            if (slotIndex == Systems_FormationBook.HALFBACK_SLOT_INDEX
                && (personnel == Systems_OffensivePersonnel.P00_Empty
                    || variation == Systems_AlignmentVariation.EmptySpread))
            {
                offset = new Vector2(8.0f, -1.6f);
            }

            // Trips or Bunch right pulls WR-left / TE into compressed passing clusters.
            if (variation == Systems_AlignmentVariation.TripsRight
                && slotIndex == Systems_FormationBook.TIGHT_END_SLOT_INDEX)
            {
                offset = new Vector2(5.5f, -0.8f);
            }
            else if (variation == Systems_AlignmentVariation.BunchRight)
            {
                if (slotIndex == Systems_FormationBook.WIDE_RECEIVER_RIGHT_SLOT_INDEX)
                {
                    offset = new Vector2(11.0f, -0.8f);
                }
                else if (slotIndex == Systems_FormationBook.TIGHT_END_SLOT_INDEX)
                {
                    offset = new Vector2(8.5f, -2.1f);
                }
            }
            else if (personnel == Systems_OffensivePersonnel.P10_FourWide
                && slotIndex == Systems_FormationBook.TIGHT_END_SLOT_INDEX)
            {
                offset = new Vector2(7.8f, -1.6f);
            }

            return offset;
        }

        /// <summary>
        /// True only if the designated back is actually aligned within handoff reach of the QB.
        /// Prevents broken handoff calls when the FB or HB is flexed out in 11/10/Empty packages.
        /// </summary>
        public static bool CanHandoffToSlot(
            Systems_OffensiveFormation baseFormation,
            Systems_OffensivePersonnel personnel,
            Systems_AlignmentVariation variation,
            int targetSlot)
        {
            if (targetSlot != Systems_FormationBook.FULLBACK_SLOT_INDEX
                && targetSlot != Systems_FormationBook.HALFBACK_SLOT_INDEX)
            {
                return false;
            }

            Vector2 qb = ResolveOffenseOffset(
                baseFormation, personnel, variation, Systems_FormationBook.QUARTERBACK_SLOT_INDEX);
            Vector2 back = ResolveOffenseOffset(baseFormation, personnel, variation, targetSlot);

            return Vector2.Distance(qb, back) <= Systems_FormationBook.MAX_HANDOFF_ALIGNMENT_DISTANCE;
        }

        /// <summary>Speed boost when a linebacker slot is replaced by a Nickel/Dime defensive back.</summary>
        public static float DefensiveSubSpeedBonus(Systems_DefensivePackage package, int defenderSlot)
        {
            if (package == Systems_DefensivePackage.Nickel
                && defenderSlot == Systems_FormationBook.LINEBACKER_STRONG_SLOT_INDEX)
            {
                return 1.1f; // Slot corner speed upgrade over base LB
            }

            if (package == Systems_DefensivePackage.Dime
                && (defenderSlot == Systems_FormationBook.LINEBACKER_STRONG_SLOT_INDEX
                    || defenderSlot == Systems_FormationBook.SLOTS_PER_SIDE + 4))
            {
                return 1.15f; // Dime DB speed upgrade
            }

            return 0f;
        }
    }
}
