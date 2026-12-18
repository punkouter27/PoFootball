using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_RpoDecision
    {
        HandOff = 0,
        QuarterbackKeep = 1,
        ThrowQuickRpo = 2,
    }

    /// <summary>
    /// Authentic Play-Action run-key bite and RPO / Read-Option conflict-defender reads (#14).
    /// Linebackers and safeties step up when reading OL run-hat + RB fake mesh (opening
    /// intermediate windows behind them), while QBs read a single conflict defender (EMOL or
    /// apex LB) to choose HandOff vs. Keep vs. Quick RPO throw.
    /// </summary>
    public static class Systems_RunPassConflictSystem
    {
        public const int PLAY_ACTION_BITE_MAX_TICKS = 40;
        public const float PLAY_ACTION_STEP_UP_METRES = 2.8f;

        /// <summary>
        /// Computes how strongly a linebacker or safety bites forward on a play-action fake.
        /// Disciplined defenders bite less; aggressive run-fit defenders step forward toward the mesh,
        /// vacating intermediate crossing/post lanes behind them.
        /// </summary>
        public static Vector2 ApplyPlayActionBite(
            Vector2 trueCoverageSpot,
            Vector2 defenderPosition,
            Vector2 meshPosition,
            int liveTick,
            bool isPlayActionFakeActive,
            Systems_PlayerRole defenderRole,
            Systems_PlayerTraits defenderTraits)
        {
            if (!isPlayActionFakeActive || liveTick > PLAY_ACTION_BITE_MAX_TICKS)
            {
                return trueCoverageSpot;
            }

            if (defenderRole != Systems_PlayerRole.Linebacker
                && defenderRole != Systems_PlayerRole.Safety)
            {
                return trueCoverageSpot;
            }

            float biteStrength = defenderRole == Systems_PlayerRole.Linebacker ? 0.85f : 0.45f;
            float disciplineResist = 1f - (Mathf.Clamp(defenderTraits.Discipline, -1f, 1f) * 0.35f);
            float decay = 1f - Mathf.Clamp01((float)liveTick / PLAY_ACTION_BITE_MAX_TICKS);
            float stepMetres = PLAY_ACTION_STEP_UP_METRES * biteStrength * disciplineResist * decay;

            Vector2 toMesh = meshPosition - defenderPosition;
            Vector2 stepDir = toMesh.sqrMagnitude > 1e-4f ? toMesh.normalized : Vector2.down;
            return defenderPosition + (stepDir * stepMetres);
        }

        /// <summary>
        /// Read-Option decision reading the unblocked edge defender (EMOL):
        /// if the edge crashes hard inside toward the RB mesh, the QB pulls and keeps around the edge;
        /// if the edge stays wide/square on the QB, the QB gives to the RB inside.
        /// </summary>
        public static Systems_RpoDecision ReadEdgeDefender(
            Vector2 qbPosition,
            Vector2 meshPosition,
            Vector2 edgeDefenderPosition,
            Vector2 edgeDefenderVelocity)
        {
            Vector2 toMesh = (meshPosition - edgeDefenderPosition).normalized;
            float crashSpeed = Vector2.Dot(edgeDefenderVelocity, toMesh);
            float distToMesh = Vector2.Distance(edgeDefenderPosition, meshPosition);
            float distToQb = Vector2.Distance(edgeDefenderPosition, qbPosition);

            // Edge crashed inward toward the RB mesh -> pull and keep!
            if (crashSpeed > 2.2f || (distToMesh + 1.0f < distToQb && crashSpeed > 0.8f))
            {
                return Systems_RpoDecision.QuarterbackKeep;
            }

            return Systems_RpoDecision.HandOff;
        }

        /// <summary>
        /// RPO (Run-Pass Option) decision reading the apex overhang linebacker:
        /// if the overhang steps down toward the box/run fit, throw the quick slant/bubble behind him;
        /// if he widens out over the slot receiver, hand the ball off into a light box.
        /// </summary>
        public static Systems_RpoDecision ReadApexRpoDefender(
            Vector2 boxCenter,
            Vector2 rpoReceiverPosition,
            Vector2 apexDefenderPosition,
            Vector2 apexDefenderVelocity,
            int defendersInBox)
        {
            Vector2 toBox = (boxCenter - apexDefenderPosition).normalized;
            float stepIntoBox = Vector2.Dot(apexDefenderVelocity, toBox);
            float receiverCushion = Vector2.Distance(apexDefenderPosition, rpoReceiverPosition);

            if (defendersInBox >= 7 || (stepIntoBox > 1.8f && receiverCushion >= 3.2f))
            {
                return Systems_RpoDecision.ThrowQuickRpo;
            }

            return Systems_RpoDecision.HandOff;
        }
    }
}
