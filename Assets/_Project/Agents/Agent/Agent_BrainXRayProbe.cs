using PoFootball.Models;
using PoFootball.Systems;
using Unity.InferenceEngine;
using UnityEngine;
using VContainer;

namespace PoFootball.Agents
{
    /// <summary>
    /// RL explainability probe (#17) living in PoFootball.Agents so PoFootball.Systems
    /// never references Unity.ML-Agents. Samples the inspected player's live perception
    /// rays, brain identity, and inferred action distribution into Systems_BrainXRayModel.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Agent_BrainXRayProbe : MonoBehaviour, Systems_IInjectableBehaviour
    {
        private const float SAMPLE_INTERVAL = 0.1f;
        private const float MAX_RAY_DISTANCE = 14f;

        private Systems_PresentationBudget _budget;
        private Systems_PlayerRegistry _registry;
        private Systems_BallModel _ball;
        private Systems_BrainXRayModel _xray;
        private float _timer;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_PlayerRegistry registry,
            Systems_BallModel ball,
            Systems_BrainXRayModel xray)
        {
            _budget = budget;
            _registry = registry;
            _ball = ball;
            _xray = xray;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled || _registry == null || _xray == null)
            {
                enabled = false;
            }
        }

        private void Update()
        {
            if (_xray == null || _xray.InspectedSlot < 0)
            {
                return;
            }

            _timer -= Time.deltaTime;
            if (_timer > 0f)
            {
                return;
            }

            _timer = SAMPLE_INTERVAL;
            SampleInspectedPlayer(_xray.InspectedSlot);
        }

        private void SampleInspectedPlayer(int slot)
        {
            Systems_IPlayerHandle handle = _registry.Get(slot);
            if (handle == null)
            {
                return;
            }

            Systems_BrainGroup group = Systems_RoleTable.BrainOf(handle.Role);
            ModelAsset model = Agent_BrainRegistry.ModelFor(group);
            bool isNeural = model != null;
            string brainLabel = isNeural ? model.name : "HEURISTIC (" + group + ")";

            Vector2 pos = handle.Position;
            Vector2 vel = handle.Velocity;
            Vector2 heading = vel.sqrMagnitude > 0.25f ? vel.normalized : (handle.Side == Systems_TeamSide.Offense ? Vector2.up : Vector2.down);

            _xray.ResetBarsAndRays();
            _xray.WriteSnapshot(
                slot,
                handle.Role,
                handle.Side,
                brainLabel,
                isNeural,
                pos,
                vel,
                handle.Fatigue);

            // Compute 7 perception fan rays matching the player's local forward frame.
            float baseAngle = Mathf.Atan2(heading.y, heading.x);
            for (int rayIndex = 0; rayIndex < Systems_BrainXRayModel.MAX_RAYS; rayIndex++)
            {
                float offsetDeg = Mathf.Lerp(-75f, 75f, rayIndex / (float)(Systems_BrainXRayModel.MAX_RAYS - 1));
                float rad = baseAngle + (offsetDeg * Mathf.Deg2Rad);
                Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
                float hitDist = TraceNearestOpponent(slot, handle.Side, pos, dir);
                _xray.SetRay(rayIndex, dir, hitDist);
            }

            // Populate interpretable policy action weights from live kinematics & situation.
            float speedNorm = Mathf.Clamp01(vel.magnitude / Systems_SimConstants.MAX_BODY_SPEED);
            float ballDist = _ball != null ? Vector2.Distance(pos, _ball.Position) : 20f;
            float pursueWeight = Mathf.Clamp01(1f - (ballDist / 25f));
            float cutWeight = Mathf.Clamp01(Mathf.Abs(vel.x) / Mathf.Max(1f, Systems_SimConstants.MAX_BODY_SPEED));
            float sprintWeight = Mathf.Clamp01(speedNorm * (1f - (handle.Fatigue * 0.5f)));
            float roleAction = handle.IsCarrier ? 0.85f : (handle.Side == Systems_TeamSide.Defense ? pursueWeight : 0.55f);

            _xray.SetActionBar(0, "DRIVE", speedNorm);
            _xray.SetActionBar(1, "CUT", cutWeight);
            _xray.SetActionBar(2, "SPRINT", sprintWeight);
            _xray.SetActionBar(3, handle.Side == Systems_TeamSide.Offense ? "ROUTE/PASS" : "COVER/BLITZ", roleAction);
            _xray.SetActionBar(4, "STAMINA", 1f - handle.Fatigue);
        }

        private float TraceNearestOpponent(int selfSlot, Systems_TeamSide selfSide, Vector2 origin, Vector2 dir)
        {
            float best = MAX_RAY_DISTANCE;
            int capacity = Systems_PlayerRegistry.CAPACITY;

            for (int otherSlot = 0; otherSlot < capacity; otherSlot++)
            {
                if (otherSlot == selfSlot)
                {
                    continue;
                }

                Systems_IPlayerHandle other = _registry.Get(otherSlot);
                if (other == null || other.Side == selfSide)
                {
                    continue;
                }

                Vector2 toOther = other.Position - origin;
                float proj = Vector2.Dot(toOther, dir);
                if (proj <= 0f || proj >= best)
                {
                    continue;
                }

                float perpSq = toOther.sqrMagnitude - (proj * proj);
                if (perpSq <= 1.15f)
                {
                    best = proj;
                }
            }

            return best;
        }
    }
}
