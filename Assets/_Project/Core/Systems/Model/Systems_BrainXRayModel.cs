using UnityEngine;

namespace PoFootball.Models
{
    /// <summary>
    /// Live snapshot for the interactive "Brain X-Ray" RL explainability inspector.
    /// Populated by PoFootball.Agents when presentation effects and Brain X-Ray are enabled;
    /// read purely by PoFootball.Views. Keeps PoFootball.Systems free of ML-Agents.
    /// </summary>
    public sealed class Systems_BrainXRayModel
    {
        public const int MAX_ACTION_BARS = 5;
        public const int MAX_RAYS = 7;

        private readonly string[] _actionLabels = new string[MAX_ACTION_BARS];
        private readonly float[] _actionProbabilities = new float[MAX_ACTION_BARS];
        private readonly Vector2[] _rayDirections = new Vector2[MAX_RAYS];
        private readonly float[] _rayHitDistances = new float[MAX_RAYS];

        public int InspectedSlot { get; private set; } = -1;
        public bool HasSnapshot { get; private set; }
        public Systems_PlayerRole Role { get; private set; }
        public Systems_TeamSide Side { get; private set; }
        public string BrainLabel { get; private set; } = "HEURISTIC";
        public bool IsNeuralPolicy { get; private set; }
        public Vector2 PlayerPosition { get; private set; }
        public Vector2 DesiredMove { get; private set; }
        public float Fatigue { get; private set; }
        public int ActionCount { get; private set; }
        public int RayCount { get; private set; }
        public int Revision { get; private set; }

        public string GetActionLabel(int index) => _actionLabels[index];
        public float GetActionProbability(int index) => _actionProbabilities[index];
        public Vector2 GetRayDirection(int index) => _rayDirections[index];
        public float GetRayHitDistance(int index) => _rayHitDistances[index];

        public void SelectSlot(int slot)
        {
            InspectedSlot = slot;
            if (slot < 0)
            {
                HasSnapshot = false;
            }

            Revision++;
        }

        public void WriteSnapshot(
            int slot,
            Systems_PlayerRole role,
            Systems_TeamSide side,
            string brainLabel,
            bool isNeuralPolicy,
            Vector2 playerPosition,
            Vector2 desiredMove,
            float fatigue)
        {
            InspectedSlot = slot;
            Role = role;
            Side = side;
            BrainLabel = string.IsNullOrEmpty(brainLabel) ? "HEURISTIC" : brainLabel;
            IsNeuralPolicy = isNeuralPolicy;
            PlayerPosition = playerPosition;
            DesiredMove = desiredMove;
            Fatigue = Mathf.Clamp01(fatigue);
            HasSnapshot = true;
            Revision++;
        }

        public void SetActionBar(int index, string label, float probability)
        {
            if (index < 0 || index >= MAX_ACTION_BARS)
            {
                return;
            }

            _actionLabels[index] = label ?? string.Empty;
            _actionProbabilities[index] = Mathf.Clamp01(probability);
            if (index + 1 > ActionCount)
            {
                ActionCount = index + 1;
            }
        }

        public void ResetBarsAndRays()
        {
            ActionCount = 0;
            RayCount = 0;
        }

        public void SetRay(int index, Vector2 direction, float hitDistance)
        {
            if (index < 0 || index >= MAX_RAYS)
            {
                return;
            }

            _rayDirections[index] = direction;
            _rayHitDistances[index] = Mathf.Max(0f, hitDistance);
            if (index + 1 > RayCount)
            {
                RayCount = index + 1;
            }
        }
    }
}
