using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_RushMoveKind
    {
        None = 0,
        BullRush = 1,
        Rip = 2,
        Swim = 3,
        Spin = 4,
        EdgeContain = 5,
    }

    public enum Systems_EngagementOutcome
    {
        Neutral = 0,
        BlockerAnchored = 1,
        RusherPushedPocket = 2,
        RusherShedClean = 3,
        ContainHeld = 4,
    }

    /// <summary>
    /// Stateful offensive-vs.-defensive line engagement and pass-rush move resolver (#7).
    /// Tracks active trench battles (hand-fighting, bull-rush leverage, rip/swim/spin shed,
    /// and DE outside-contain discipline) with zero per-tick allocations.
    /// </summary>
    public sealed class Systems_TrenchEngagementSystem
    {
        private const int MAX_LINEMEN = 6;
        private const int SHED_PROGRESS_THRESHOLD = 28;

        private readonly int[] _engagedRusher = new int[MAX_LINEMEN];
        private readonly int[] _engagementTicks = new int[MAX_LINEMEN];
        private readonly float[] _rushProgress = new float[MAX_LINEMEN];
        private readonly Systems_RushMoveKind[] _activeMove = new Systems_RushMoveKind[MAX_LINEMEN];

        public Systems_TrenchEngagementSystem()
        {
            ResetPlay();
        }

        public void ResetPlay()
        {
            for (int i = 0; i < MAX_LINEMEN; i++)
            {
                _engagedRusher[i] = -1;
                _engagementTicks[i] = 0;
                _rushProgress[i] = 0f;
                _activeMove[i] = Systems_RushMoveKind.None;
            }
        }

        /// <summary>Selects a pass-rush move suited to the rusher's traits and alignment (edge vs interior).</summary>
        public static Systems_RushMoveKind ChooseRushMove(
            Systems_PlayerTraits rusherTraits, bool isEdgeRusher, bool mustHoldContain)
        {
            if (isEdgeRusher && mustHoldContain)
            {
                return Systems_RushMoveKind.EdgeContain;
            }

            if (rusherTraits.Strength >= rusherTraits.Agility + 0.25f)
            {
                return Systems_RushMoveKind.BullRush;
            }

            if (isEdgeRusher)
            {
                return rusherTraits.Speed >= 0.2f ? Systems_RushMoveKind.Rip : Systems_RushMoveKind.Spin;
            }

            return Systems_RushMoveKind.Swim;
        }

        /// <summary>
        /// Advances one physics tick of an OL-vs-DL engagement and returns its resolved state
        /// plus a lateral/vertical leverage force modifier for the rusher.
        /// </summary>
        public Systems_EngagementOutcome TickEngagement(
            int blockerIndex,
            int rusherSlot,
            Systems_RushMoveKind move,
            Systems_PlayerTraits blockerTraits,
            float blockerFatigue,
            Systems_PlayerTraits rusherTraits,
            float rusherFatigue,
            out Vector2 rusherShedImpulse)
        {
            rusherShedImpulse = Vector2.zero;

            if (blockerIndex < 0 || blockerIndex >= MAX_LINEMEN)
            {
                return Systems_EngagementOutcome.Neutral;
            }

            if (_engagedRusher[blockerIndex] != rusherSlot)
            {
                _engagedRusher[blockerIndex] = rusherSlot;
                _engagementTicks[blockerIndex] = 0;
                _rushProgress[blockerIndex] = 0f;
                _activeMove[blockerIndex] = move;
            }

            _engagementTicks[blockerIndex]++;

            if (move == Systems_RushMoveKind.EdgeContain)
            {
                return Systems_EngagementOutcome.ContainHeld;
            }

            float blockerPower = (1f + (blockerTraits.Strength * 0.35f) + (blockerTraits.Agility * 0.15f))
                * (1f - (blockerFatigue * 0.35f));

            float rusherScore;
            switch (move)
            {
                case Systems_RushMoveKind.BullRush:
                    rusherScore = (1f + (rusherTraits.Strength * 0.45f)) * (1f - (rusherFatigue * 0.3f));
                    break;
                case Systems_RushMoveKind.Rip:
                case Systems_RushMoveKind.Swim:
                    rusherScore = (1f + (rusherTraits.Agility * 0.38f) + (rusherTraits.Speed * 0.15f))
                        * (1f - (rusherFatigue * 0.3f));
                    break;
                case Systems_RushMoveKind.Spin:
                    rusherScore = (1f + (rusherTraits.Agility * 0.45f)) * (1f - (rusherFatigue * 0.35f));
                    break;
                default:
                    rusherScore = 1f;
                    break;
            }

            float delta = (rusherScore - blockerPower) * 2.2f + 0.45f;
            _rushProgress[blockerIndex] = Mathf.Max(0f, _rushProgress[blockerIndex] + delta);

            if (_rushProgress[blockerIndex] >= SHED_PROGRESS_THRESHOLD)
            {
                float side = (blockerIndex % 2 == 0) ? -1f : 1f;
                rusherShedImpulse = move == Systems_RushMoveKind.BullRush
                    ? new Vector2(0f, -2.5f)
                    : new Vector2(side * 2.2f, -1.8f);
                return Systems_EngagementOutcome.RusherShedClean;
            }

            if (move == Systems_RushMoveKind.BullRush && _rushProgress[blockerIndex] >= SHED_PROGRESS_THRESHOLD * 0.5f)
            {
                rusherShedImpulse = new Vector2(0f, -1.1f);
                return Systems_EngagementOutcome.RusherPushedPocket;
            }

            return Systems_EngagementOutcome.BlockerAnchored;
        }

        /// <summary>
        /// Computes an edge defender's contain-disciplined rush target so he keeps his outside
        /// shoulder free against QB scrambles and outside runs.
        /// </summary>
        public static Vector2 ComputeEdgeContainTarget(
            Vector2 defenderPos, Vector2 qbPos, bool isLeftEdgeDefender)
        {
            float outsideSign = isLeftEdgeDefender ? -1f : 1f;
            float containX = qbPos.x + (outsideSign * 2.4f);
            float containY = Mathf.Max(qbPos.y + 0.8f, defenderPos.y - 2.5f);
            return new Vector2(
                Mathf.Clamp(containX, -Systems_FieldModel.HALF_WIDTH + 1f, Systems_FieldModel.HALF_WIDTH - 1f),
                containY);
        }
    }
}
