using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public readonly struct Systems_TacticalAdaptationSnapshot
    {
        public readonly Vector2 NormalizedWind;
        public readonly float Wetness01;
        public readonly float Cold01;
        public readonly float QuarterbackAccuracyEdge;
        public readonly float ReceiverVsCornerEdge;
        public readonly float RecentRunTendency;
        public readonly float PursuitCushionMultiplier;

        public Systems_TacticalAdaptationSnapshot(
            Vector2 normalizedWind,
            float wetness01,
            float cold01,
            float quarterbackAccuracyEdge,
            float receiverVsCornerEdge,
            float recentRunTendency,
            float pursuitCushionMultiplier)
        {
            NormalizedWind = normalizedWind;
            Wetness01 = wetness01;
            Cold01 = cold01;
            QuarterbackAccuracyEdge = quarterbackAccuracyEdge;
            ReceiverVsCornerEdge = receiverVsCornerEdge;
            RecentRunTendency = recentRunTendency;
            PursuitCushionMultiplier = pursuitCushionMultiplier;
        }
    }

    /// <summary>
    /// Exposes Revision 19's previously unobserved weather, player skill traits (Accuracy, Hands,
    /// Tackling), roster matchup edges, and opponent tendency memory to coordinators, play callers,
    /// and future Revision 20 ML-Agents observation extensions (#20).
    /// Keeps Revision 19's 50-float observation contract untouched while enabling live mid-game adaptation.
    /// </summary>
    public static class Systems_TacticalContextAdapter
    {
        /// <summary>Width of the bounded [-1, 1] tactical extension slice for Revision 20 observations.</summary>
        public const int TACTICAL_EXTENSION_SIZE = 8;

        private const float MAX_REFERENCE_WIND_MPS = 12f;

        /// <summary>Builds a live tactical snapshot from weather conditions, active roster matchups, and tendency memory.</summary>
        public static Systems_TacticalAdaptationSnapshot Capture(
            Systems_FieldConditions conditions,
            Systems_Roster roster,
            Systems_PlayTendencyMemory tendencyMemory)
        {
            Vector2 wind = conditions == null ? Vector2.zero : conditions.Wind;
            Vector2 normWind = new Vector2(
                Mathf.Clamp(wind.x / MAX_REFERENCE_WIND_MPS, -1f, 1f),
                Mathf.Clamp(wind.y / MAX_REFERENCE_WIND_MPS, -1f, 1f));

            float wetness = conditions == null ? 0f : Mathf.Clamp01(conditions.Wetness);
            float cold = conditions == null ? 0f : Mathf.Clamp01(conditions.Cold);

            float qbAcc = 0f;
            float wrVsCb = 0f;

            if (roster != null)
            {
                Systems_PlayerTraits qb = roster.TraitsOf(Systems_FormationBook.QUARTERBACK_SLOT_INDEX);
                Systems_PlayerTraits wrL = roster.TraitsOf(Systems_FormationBook.WIDE_RECEIVER_LEFT_SLOT_INDEX);
                Systems_PlayerTraits wrR = roster.TraitsOf(Systems_FormationBook.WIDE_RECEIVER_RIGHT_SLOT_INDEX);
                Systems_PlayerTraits cbL = roster.TraitsOf(Systems_FormationBook.CORNERBACK_LEFT_SLOT_INDEX);
                Systems_PlayerTraits cbR = roster.TraitsOf(Systems_FormationBook.CORNERBACK_RIGHT_SLOT_INDEX);

                qbAcc = Mathf.Clamp(qb.Accuracy, -1f, 1f);
                float leftEdge = (wrL.Speed + wrL.Hands) - (cbL.Speed + cbL.Tackling);
                float rightEdge = (wrR.Speed + wrR.Hands) - (cbR.Speed + cbR.Tackling);
                wrVsCb = Mathf.Clamp(Mathf.Max(leftEdge, rightEdge) * 0.5f, -1f, 1f);
            }

            float recentRunRate = tendencyMemory != null && tendencyMemory.Count > 0
                ? Mathf.Clamp01(tendencyMemory.RecentRunRate(8))
                : 0.5f;

            // On slick/wet turf, defenders widen pursuit angles slightly to avoid slipping past the runner.
            float pursuitCushion = 1f + (wetness * 0.22f);

            return new Systems_TacticalAdaptationSnapshot(
                normWind, wetness, cold, qbAcc, wrVsCb, recentRunRate, pursuitCushion);
        }

        /// <summary>
        /// Adapts a base pass probability for weather (heavy crosswind/headwind/rain shifts toward run)
        /// and personnel matchup edges (elite WR vs backup CB increases pass share).
        /// </summary>
        public static float AdaptPassProbability(
            float basePassShare,
            in Systems_TacticalAdaptationSnapshot snapshot)
        {
            float headwindPenalty = Mathf.Max(0f, -snapshot.NormalizedWind.y) * 0.14f;
            float crosswindPenalty = Mathf.Abs(snapshot.NormalizedWind.x) * 0.10f;
            float rainPenalty = snapshot.Wetness01 * 0.12f;
            float matchupBoost = (snapshot.ReceiverVsCornerEdge * 0.12f)
                + (snapshot.QuarterbackAccuracyEdge * 0.06f);

            return Mathf.Clamp(
                basePassShare - headwindPenalty - crosswindPenalty - rainPenalty + matchupBoost,
                0.15f, 0.88f);
        }

        /// <summary>
        /// Selects which outside WR (left slot 6 vs right slot 7) has the stronger matchup
        /// against his opposing corner (e.g., attacking an injured starter's backup).
        /// </summary>
        public static int PreferredMismatchReceiverSlot(Systems_Roster roster)
        {
            if (roster == null)
            {
                return Systems_FormationBook.WIDE_RECEIVER_LEFT_SLOT_INDEX;
            }

            Systems_PlayerTraits wrL = roster.TraitsOf(Systems_FormationBook.WIDE_RECEIVER_LEFT_SLOT_INDEX);
            Systems_PlayerTraits wrR = roster.TraitsOf(Systems_FormationBook.WIDE_RECEIVER_RIGHT_SLOT_INDEX);
            Systems_PlayerTraits cbL = roster.TraitsOf(Systems_FormationBook.CORNERBACK_LEFT_SLOT_INDEX);
            Systems_PlayerTraits cbR = roster.TraitsOf(Systems_FormationBook.CORNERBACK_RIGHT_SLOT_INDEX);

            float leftEdge = (wrL.Speed + wrL.Hands) - (cbL.Speed + cbL.Tackling);
            float rightEdge = (wrR.Speed + wrR.Hands) - (cbR.Speed + cbR.Tackling);

            return rightEdge > leftEdge
                ? Systems_FormationBook.WIDE_RECEIVER_RIGHT_SLOT_INDEX
                : Systems_FormationBook.WIDE_RECEIVER_LEFT_SLOT_INDEX;
        }

        /// <summary>
        /// Writes all 8 bounded [-1, 1] tactical context features into a caller-owned observation buffer
        /// with zero allocations (ready for Revision 20 ML-Agents sensor expansion).
        /// </summary>
        public static void WriteTacticalExtension(
            float[] buffer,
            int offset,
            in Systems_TacticalAdaptationSnapshot snapshot)
        {
            buffer[offset + 0] = Mathf.Clamp(snapshot.NormalizedWind.x, -1f, 1f);
            buffer[offset + 1] = Mathf.Clamp(snapshot.NormalizedWind.y, -1f, 1f);
            buffer[offset + 2] = Mathf.Clamp(snapshot.Wetness01, 0f, 1f);
            buffer[offset + 3] = Mathf.Clamp(snapshot.Cold01, 0f, 1f);
            buffer[offset + 4] = Mathf.Clamp(snapshot.QuarterbackAccuracyEdge, -1f, 1f);
            buffer[offset + 5] = Mathf.Clamp(snapshot.ReceiverVsCornerEdge, -1f, 1f);
            buffer[offset + 6] = Mathf.Clamp((snapshot.RecentRunTendency * 2f) - 1f, -1f, 1f);
            buffer[offset + 7] = Mathf.Clamp(snapshot.PursuitCushionMultiplier - 1f, -1f, 1f);
        }
    }
}
