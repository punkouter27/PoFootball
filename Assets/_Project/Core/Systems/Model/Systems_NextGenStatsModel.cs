using UnityEngine;

namespace PoFootball.Models
{
    /// <summary>
    /// Real-time Next-Gen Stats analytics state populated by Burst kernels.
    /// Tracks receiver Expected Completion % (xComp), Expected Yards After Catch (xYAC),
    /// optimal rushing lane, and cumulative game CPOE / RYOE grades.
    /// </summary>
    public sealed class Systems_NextGenStatsModel
    {
        public const int MAX_RECEIVERS = 6;

        private readonly int[] _receiverIds = new int[MAX_RECEIVERS];
        private readonly Vector2[] _receiverPositions = new Vector2[MAX_RECEIVERS];
        private readonly float[] _expectedCompletion = new float[MAX_RECEIVERS];
        private readonly float[] _expectedYac = new float[MAX_RECEIVERS];
        private readonly float[] _separationMetres = new float[MAX_RECEIVERS];

        public int ReceiverCount { get; private set; }
        public Vector2 OptimalRushLanePoint { get; private set; }
        public float OptimalRushLaneScore { get; private set; }

        public int PassAttempts { get; private set; }
        public int Completions { get; private set; }
        public float ExpectedCompletionsSum { get; private set; }
        public int RushAttempts { get; private set; }
        public float ActualRushYards { get; private set; }
        public float ExpectedRushYards { get; private set; }
        public float LastPlayExpectedCompletion { get; private set; }

        /// <summary>Completion Percentage Over Expected, in percentage points.</summary>
        public float Cpoe => PassAttempts == 0
            ? 0f
            : ((Completions - ExpectedCompletionsSum) / PassAttempts) * 100f;

        /// <summary>Rush Yards Over Expected, total yards over the game.</summary>
        public float Ryoe => ActualRushYards - ExpectedRushYards;

        public int GetReceiverId(int slot) => _receiverIds[slot];
        public Vector2 GetReceiverPosition(int slot) => _receiverPositions[slot];
        public float GetExpectedCompletion(int slot) => _expectedCompletion[slot];
        public float GetExpectedYac(int slot) => _expectedYac[slot];
        public float GetSeparation(int slot) => _separationMetres[slot];

        public void BeginFrame()
        {
            ReceiverCount = 0;
            OptimalRushLaneScore = 0f;
        }

        public void SetReceiver(
            int slot,
            int playerId,
            Vector2 position,
            float expectedCompletion,
            float expectedYac,
            float separationMetres)
        {
            if (slot < 0 || slot >= MAX_RECEIVERS)
            {
                return;
            }

            _receiverIds[slot] = playerId;
            _receiverPositions[slot] = position;
            _expectedCompletion[slot] = Mathf.Clamp01(expectedCompletion);
            _expectedYac[slot] = Mathf.Max(0f, expectedYac);
            _separationMetres[slot] = Mathf.Max(0f, separationMetres);

            if (slot + 1 > ReceiverCount)
            {
                ReceiverCount = slot + 1;
            }
        }

        public void SetOptimalRushLane(Vector2 worldPoint, float laneScore)
        {
            OptimalRushLanePoint = worldPoint;
            OptimalRushLaneScore = Mathf.Clamp01(laneScore);
        }

        public void RecordPassOutcome(bool completed, float expectedCompletionProbability)
        {
            PassAttempts++;
            if (completed)
            {
                Completions++;
            }

            float clamped = Mathf.Clamp01(expectedCompletionProbability);
            ExpectedCompletionsSum += clamped;
            LastPlayExpectedCompletion = clamped;
        }

        public void RecordRushOutcome(float actualYards, float expectedYards)
        {
            RushAttempts++;
            ActualRushYards += actualYards;
            ExpectedRushYards += expectedYards;
        }

        public float FindExpectedCompletionFor(int playerId, float fallback)
        {
            for (int index = 0; index < ReceiverCount; index++)
            {
                if (_receiverIds[index] == playerId)
                {
                    return _expectedCompletion[index];
                }
            }

            return Mathf.Clamp01(fallback);
        }
    }
}
