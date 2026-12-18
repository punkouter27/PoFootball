using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_MotionKind
    {
        None = 0,
        JetAcross = 1,
        OrbitBackfield = 2,
        ZipShort = 3,
        TightEndShift = 4,
    }

    public enum Systems_CoverageDiagnosis
    {
        Unknown = 0,
        ManDetected = 1,
        ZoneDetected = 2,
    }

    /// <summary>
    /// Pre-snap offensive motion (Jet, Orbit, Zip, Shift), man-vs.-zone coverage diagnosis,
    /// and defensive two-high/single-high shell rotation disguise (#4).
    /// </summary>
    public sealed class Systems_PreSnapMotionPlanner
    {
        public const float MOTION_SPEED_MPS = 5.5f;
        public const float MAN_FOLLOW_THRESHOLD_METRES = 2.5f;

        public Systems_MotionKind ActiveMotion { get; private set; }
        public int MotionSlot { get; private set; } = -1;
        public Vector2 StartPosition { get; private set; }
        public Vector2 TargetPosition { get; private set; }
        public bool DisguisedTwoHighToSingleHigh { get; private set; }
        public Systems_CoverageDiagnosis Diagnosis { get; private set; }

        public void BeginSnap(
            Systems_MotionKind motion,
            int motionSlot,
            Vector2 startPosition,
            float lineOfScrimmageY,
            bool disguiseShellRotation)
        {
            ActiveMotion = motion;
            MotionSlot = motion == Systems_MotionKind.None ? -1 : motionSlot;
            StartPosition = startPosition;
            DisguisedTwoHighToSingleHigh = disguiseShellRotation;
            Diagnosis = Systems_CoverageDiagnosis.Unknown;

            float backDepth = Mathf.Min(startPosition.y, lineOfScrimmageY - 1.4f);

            switch (motion)
            {
                case Systems_MotionKind.JetAcross:
                    TargetPosition = new Vector2(-startPosition.x * 0.65f, lineOfScrimmageY - 1.5f);
                    break;
                case Systems_MotionKind.OrbitBackfield:
                    TargetPosition = new Vector2(-startPosition.x * 0.55f, lineOfScrimmageY - 4.2f);
                    break;
                case Systems_MotionKind.ZipShort:
                    TargetPosition = new Vector2(startPosition.x * 0.45f, backDepth);
                    break;
                case Systems_MotionKind.TightEndShift:
                    TargetPosition = new Vector2(-startPosition.x, lineOfScrimmageY - 0.9f);
                    break;
                default:
                    TargetPosition = startPosition;
                    break;
            }
        }

        /// <summary>
        /// Evaluates the motioning player's legal pre-snap position at normalized progress t in [0, 1].
        /// Always kept legally behind the line of scrimmage to avoid illegal motion/false start.
        /// </summary>
        public Vector2 EvaluateMotionPosition(float normalizedProgress, float lineOfScrimmageY)
        {
            if (ActiveMotion == Systems_MotionKind.None)
            {
                return StartPosition;
            }

            float t = Mathf.Clamp01(normalizedProgress);
            Vector2 pos = Vector2.Lerp(StartPosition, TargetPosition, t);
            pos.y = Mathf.Min(pos.y, lineOfScrimmageY - 0.85f);
            pos.x = Mathf.Clamp(pos.x, -Systems_FieldModel.HALF_WIDTH + 1.0f, Systems_FieldModel.HALF_WIDTH - 1.0f);
            return pos;
        }

        /// <summary>
        /// Diagnoses man vs. zone coverage by checking whether the initially aligned defender
        /// travelled laterally with the motioning receiver across the formation.
        /// </summary>
        public Systems_CoverageDiagnosis DiagnoseCoverage(
            float defenderInitialX,
            float defenderCurrentX,
            float motionDeltaX)
        {
            if (ActiveMotion == Systems_MotionKind.None || Mathf.Abs(motionDeltaX) < 3.0f)
            {
                Diagnosis = Systems_CoverageDiagnosis.Unknown;
                return Diagnosis;
            }

            float defenderDeltaX = defenderCurrentX - defenderInitialX;
            bool sameDirection = (defenderDeltaX * motionDeltaX) > 0f;

            Diagnosis = sameDirection && Mathf.Abs(defenderDeltaX) >= MAN_FOLLOW_THRESHOLD_METRES
                ? Systems_CoverageDiagnosis.ManDetected
                : Systems_CoverageDiagnosis.ZoneDetected;

            return Diagnosis;
        }

        /// <summary>
        /// Computes a safety's disguised pre-snap alignment (showing two-high) before rotating
        /// into its true single-high Cover 3 / Cover 1 assignment at the snap.
        /// </summary>
        public Vector2 ComputeDisguisedSafetyPosition(
            int safetySlot, float lineOfScrimmageY, float spotX, Vector2 truePosition)
        {
            if (!DisguisedTwoHighToSingleHigh)
            {
                return truePosition;
            }

            float depth = lineOfScrimmageY + (12.5f * Systems_FieldModel.YARD);
            if (safetySlot == Systems_FormationBook.FREE_SAFETY_SLOT_INDEX)
            {
                return new Vector2(spotX - 6.5f, depth);
            }

            if (safetySlot == Systems_FormationBook.STRONG_SAFETY_SLOT_INDEX)
            {
                return new Vector2(spotX + 6.5f, depth);
            }

            return truePosition;
        }
    }
}
