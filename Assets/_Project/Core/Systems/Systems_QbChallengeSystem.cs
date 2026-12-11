using System;
using MessagePipe;
using PoFootball.Models;
using UnityEngine;
using VContainer.Unity;
using Random = Unity.Mathematics.Random;

namespace PoFootball.Systems
{
    /// <summary>
    /// The QB challenge: the human is the quarterback of the home team for one
    /// two-minute arcade period (Systems_GameLength.QbChallenge), and the
    /// computer plays everything else — his ten team-mates, the whole defense,
    /// and every snap his team is not on offense for, at FAST_FORWARD_SCALE and
    /// off his clock, until the ball is his again. What he is scored on is the
    /// arcade score this system keeps (Systems_ChallengeScoreModel), not the
    /// scoreboard.
    ///
    /// Phone first, portrait: a tap on a card calls and snaps it; a tap on a
    /// receiver ahead of him is a pass led to where that man will be; a tap on a
    /// back beside or behind him a handoff or pitch (and a run card hands off
    /// with no tap at all); a tap or a drag on open grass is where the carrier
    /// runs; a double tap on grass a pass to the spot. On his snaps the defense
    /// lines up in a coverage shell (DRILL_PASS_DEFENSE), so the run is the
    /// open play and the throw has to be earned.
    ///
    /// Per down of his: deals nine plays from Systems_Playbook (plus the punt and,
    /// in range, the field goal on fourth down), applies the one he picks — a
    /// design and a formation for a play, the call itself for a kick — and holds
    /// the snap (Systems_ISnapGate) until he taps the field to hike. During the
    /// play a tap is where the carrier runs, or a handoff or pitch to a team-mate
    /// beside or behind him (Systems_HumanControlModel.TakeAction), and a double
    /// tap is a pass to the spot (TakePass); the throw, handoff or pitch itself
    /// goes through the agent's own action path, so it is judged by the same
    /// legality and mask as any brain's.
    ///
    /// Game mode only, and only for this variant; every other game binds
    /// Systems_OpenSnapGate instead. Ticks before the director and the referee
    /// (registration order), so the gate and the hand are current for the tick
    /// they are read in.
    /// </summary>
    public sealed class Systems_QbChallengeSystem : Systems_ISnapGate, IFixedTickable, IDisposable
    {
        /// <summary>The team the human plays for.</summary>
        public const Systems_TeamId HUMAN_TEAM = Systems_TeamId.Home;

        /// <summary>Its own stream off the episode seed, as every seeded draw here has.</summary>
        private const uint SEED_OFFSET = 0x51ED270Bu;

        private readonly Systems_HumanControlModel _control;
        private readonly Systems_GameModel _game;
        private readonly Systems_PlayModel _play;
        private readonly Systems_PlayerRegistry _registry;
        private readonly Systems_SimSpeedSystem _simSpeed;
        private readonly Systems_ChallengeScoreModel _score;
        private readonly IDisposable _subscription;
        private readonly IDisposable _resolvedSubscription;

        /// <summary>
        /// Ticks left of the hold after one of his downs, at his speed, so he can
        /// read what it earned before a turnover or a score sends the game into
        /// fast-forward (DRILL_DEAD_BALL_TICKS).
        /// </summary>
        private int _resultHoldTicks;

        /// <summary>
        /// The fronts the defense alternates between on his snaps: the coverage
        /// shells, each with two deep and no more than seven in the box.
        /// </summary>
        private static readonly Systems_DefensiveFormation[] DRILL_PASS_DEFENSE =
        {
            Systems_DefensiveFormation.Cover2,
            Systems_DefensiveFormation.Nickel,
        };

        private int _humanSnaps;
        private readonly int[] _deck = new int[Systems_Playbook.Plays.Length];

        private Random _rng;

        public Systems_QbChallengeSystem(
            Systems_HumanControlModel control,
            Systems_GameModel game,
            Systems_PlayModel play,
            Systems_PlayerRegistry registry,
            Systems_SimSpeedSystem simSpeed,
            ISubscriber<Systems_PlaySnappedMessage> snapped,
            ISubscriber<Systems_DownResolvedMessage> resolved,
            Systems_ChallengeScoreModel score)
        {
            _control = control;
            _game = game;
            _play = play;
            _registry = registry;
            _simSpeed = simSpeed;
            _score = score;

            uint seed = Systems_EpisodeSeed.Value ^ SEED_OFFSET;
            _rng = new Random(seed == 0u ? 1u : seed);

            for (int index = 0; index < _deck.Length; index++)
            {
                _deck[index] = index;
            }

            _subscription = snapped.Subscribe(OnSnapped);
            _resolvedSubscription = resolved.Subscribe(OnResolved);
        }

        /// <summary>
        /// Scores each of his snaps. Not a try or a kickoff, which the drill never
        /// plays anyway; a field goal he called is his.
        /// </summary>
        private void OnResolved(Systems_DownResolvedMessage message)
        {
            if (message.Offense != HUMAN_TEAM
                || message.Kind == Systems_PlayKind.Kickoff
                || message.Kind.IsTry())
            {
                return;
            }

            // A touchdown or a safety the OTHER side scored on his snap — a pick six,
            // a fumble returned, a sack in his end zone — is his mistake, not his
            // score: booked as the turnover (or the loss) it began as.
            Systems_DownResult result = message.PlayResult;

            if (message.PointsScored > 0 && message.ScoringTeam != HUMAN_TEAM)
            {
                result = message.Outcome == Systems_PlayOutcome.FumbleLost
                    ? Systems_DownResult.FumbleLost
                    : message.Outcome == Systems_PlayOutcome.Interception
                        ? Systems_DownResult.Interception
                        : Systems_DownResult.Safety;
            }

            _score.Record(result, message.YardsGained);
            _resultHoldTicks = Systems_GameRules.DRILL_DEAD_BALL_TICKS;
        }

        /// <summary>Shut only before a human down's snap, until he has hiked.</summary>
        public bool IsOpen => !_control.IsAwaitingSnap;

        public bool IsHumanSnap => _control.HumanOnOffense;

        /// <summary>
        /// Thirty seconds, not the trainer's twelve, on the human's downs: a person
        /// weaving a catch-and-run was whistled dead at the opponent's ten in a
        /// played game (Systems_PlayModel.TickCeiling).
        /// </summary>
        public const int HUMAN_TICK_CEILING = 1500;

        public void FixedTick()
        {
            bool humanDown = IsHumanDown();

            _control.SetHumanOnOffense(humanDown);

            // Every snap that is not his — the computer's drives, the kicks and the
            // tries — plays fast (Systems_SimSpeedSystem.SetFastForward); his own
            // downs, and the final whistle, at the speed he chose.
            bool holdingHisResult = _resultHoldTicks > 0;

            if (holdingHisResult)
            {
                _resultHoldTicks--;
            }

            _simSpeed.SetFastForward(!humanDown && !holdingHisResult && _game.Phase != Systems_GamePhase.Final);

            // The drill can end at 0:00 with a hand still dealt and the snap held
            // (Systems_GameFlowSystem.TickDrillClock): no pick and no hike after it.
            if (_game.Phase == Systems_GamePhase.Final)
            {
                _control.TakePick();
                _control.TakeClick();
                _control.TakeDoubleTap();
                _control.SetHovered(-1);
                return;
            }

            ApplyPick(_control.TakePick());

            bool clicked = _control.TakeClick();
            bool doubleTapped = _control.TakeDoubleTap();

            if (_play.Phase == Systems_PlayPhase.PreSnap)
            {
                if (clicked && _control.IsAwaitingSnap && _control.SelectedCard >= 0)
                {
                    _control.Hike();

                    // The hike's tap pairs with nothing: a double tap to snap is
                    // not a pass thrown from under centre.
                    _control.ForgetTap();
                }
                else if (clicked && _control.HasHiked && _control.HumanOnOffense)
                {
                    // Tapped during the count after his hike (PRESNAP_TICKS): where
                    // he drops to once the ball is snapped. Swallowed, a quick
                    // "hike, tap behind" lost the drop and he stood under centre.
                    _control.SetMoveTarget(_control.ClickWorld, Systems_Formation.QUARTERBACK_SLOT_INDEX);
                }

                _control.SetHovered(-1);
                return;
            }

            Systems_IPlayerHandle carrier = HumanCarrier();

            _control.SetHovered(_control.HasPointer ? BallToTarget(_control.PointerWorld, carrier) : -1);

            if (_play.Phase != Systems_PlayPhase.Live || !_control.HumanOnOffense)
            {
                return;
            }

            if (clicked)
            {
                OnTap(_control.ClickWorld, carrier);
            }
            else if (carrier != null && _control.TakeDrag(out Vector2 dragged))
            {
                // A held, moving finger: the carrier follows it.
                _control.SetMoveTarget(dragged, carrier.Id);
            }

            // A DOUBLE TAP IS A PASS TO THE SPOT, and only a quarterback throws one;
            // the agent judges whether he still may (Agent_ActionLegality).
            if (doubleTapped && carrier != null
                && carrier.Id == Systems_Formation.QUARTERBACK_SLOT_INDEX)
            {
                _control.QueuePass(_control.DoubleTapWorld);
            }
        }

        /// <summary>
        /// A single tap during his play: on a team-mate beside or behind the
        /// carrier it is a handoff or a pitch to him; anywhere else — open grass,
        /// a man downfield, his own linemen in the pocket — it is where the
        /// carrier runs. A pass is a double tap (OnTap's second call never comes:
        /// Systems_HumanControlModel.Tap reports it as a double instead).
        /// </summary>
        private void OnTap(Vector2 world, Systems_IPlayerHandle carrier)
        {
            int target = BallToTarget(world, carrier);

            if (target >= 0)
            {
                _control.QueueAction(target);
                return;
            }

            // A receiver ahead of him: a pass, led to where the man will be when
            // the ball comes down (LeadSpotFor). The agent's own pass path judges
            // whether it may still be thrown (HumanPassToSpot).
            int receiver = PassTargetAt(world, carrier);

            if (receiver >= 0)
            {
                _control.QueuePass(LeadSpotFor(carrier, _registry.Get(receiver)));
                return;
            }

            _control.SetMoveTarget(world, carrier == null ? -1 : carrier.Id);
        }

        /// <summary>
        /// The team-mate a tap at <paramref name="world"/> would give the ball to —
        /// under it, not a lineman, and beside or behind the carrier — or -1.
        /// </summary>
        private int BallToTarget(Vector2 world, Systems_IPlayerHandle carrier)
        {
            if (carrier == null)
            {
                return -1;
            }

            int target = HoveredTeammate(world);
            Systems_IPlayerHandle mate = target >= 0 ? _registry.Get(target) : null;

            bool isBallTo = mate != null
                && mate.Role != Systems_PlayerRole.OffensiveLine
                && mate.Position.y - carrier.Position.y <= Systems_SimConstants.LATERAL_LEVEL_TOLERANCE;

            return isBallTo ? target : -1;
        }

        /// <summary>
        /// The receiver a tap at <paramref name="world"/> throws to: the nearest
        /// man ahead of the quarterback (not a lineman) inside
        /// PASS_TARGET_RADIUS_METRES, while the quarterback has the ball behind
        /// the line and has not thrown; -1 otherwise.
        /// </summary>
        private int PassTargetAt(Vector2 world, Systems_IPlayerHandle carrier)
        {
            if (carrier == null || carrier.Id != Systems_Formation.QUARTERBACK_SLOT_INDEX
                || _play.ForwardPassThrown || carrier.Position.y > _play.LineOfScrimmageY)
            {
                return -1;
            }

            int best = -1;
            float bestSquared = Systems_HumanControlModel.PASS_TARGET_RADIUS_METRES
                * Systems_HumanControlModel.PASS_TARGET_RADIUS_METRES;

            for (int slot = 0; slot < Systems_FormationBook.SLOTS_PER_SIDE; slot++)
            {
                Systems_IPlayerHandle player = _registry.Get(slot);

                if (player == null || player.IsCarrier
                    || player.Role == Systems_PlayerRole.OffensiveLine
                    || player.Position.y - carrier.Position.y <= Systems_SimConstants.LATERAL_LEVEL_TOLERANCE)
                {
                    continue;
                }

                float squared = (player.Position - world).sqrMagnitude;

                if (squared < bestSquared)
                {
                    bestSquared = squared;
                    best = slot;
                }
            }

            return best;
        }

        /// <summary>
        /// Where <paramref name="receiver"/> will be when a spot pass to him comes
        /// down: his position plus his velocity over the flight, the flight timed
        /// the way Systems_BallSystem.ThrowToSpot times it. Twice round, because
        /// the flight depends on the distance and the distance on the flight.
        /// </summary>
        public static Vector2 LeadSpotFor(Systems_IPlayerHandle passer, Systems_IPlayerHandle receiver)
        {
            Vector2 spot = receiver.Position;

            for (int pass = 0; pass < 2; pass++)
            {
                float metres = Vector2.Distance(passer.Position, spot);
                float speed = Mathf.Clamp(
                    Mathf.Sqrt(metres * Systems_SimConstants.PASS_GRAVITY / (2f * Systems_SimConstants.PASS_LOFT_RATIO)),
                    Systems_SimConstants.PASS_SPEED_MIN,
                    Systems_SimConstants.PASS_SPEED_MAX);
                float flightSeconds = metres / Mathf.Max(speed, 0.1f);
                spot = receiver.Position + (receiver.Velocity * flightSeconds);
            }

            return spot;
        }

        /// <summary>Whoever of the human's offense has the ball, or null while it is in the air or loose.</summary>
        private Systems_IPlayerHandle HumanCarrier()
        {
            for (int slot = 0; slot < Systems_FormationBook.SLOTS_PER_SIDE; slot++)
            {
                Systems_IPlayerHandle player = _registry.Get(slot);

                if (player != null && player.IsCarrier)
                {
                    return player;
                }
            }

            return null;
        }

        public void Dispose()
        {
            _subscription.Dispose();
            _resolvedSubscription.Dispose();
        }

        /// <summary>
        /// A new episode is set up and waiting for its snap. If it is the human's
        /// down, deal his hand and shut the gate; otherwise leave it open.
        /// </summary>
        private void OnSnapped(Systems_PlaySnappedMessage message)
        {
            bool humanDown = IsHumanDown();

            _control.SetHumanOnOffense(humanDown);
            _control.BeginDown(humanDown);

            if (!humanDown)
            {
                return;
            }

            _play.SetTickCeiling(HUMAN_TICK_CEILING);

            // THE DEFENSE PLAYS THE PASS. Against his snaps it lines up in a
            // coverage shell, never the drawn 46 or zero blitz: two deep and a
            // light box, so the throw is contested and the run is there to be
            // taken. Called before the coordinator asks (KICK_CALL_WINDOW_TICKS),
            // and the first call stands (Systems_PlayModel.CallDefense).
            _play.CallDefense((int)DRILL_PASS_DEFENSE[_humanSnaps++ % DRILL_PASS_DEFENSE.Length]);

            Deal();

            // Fourth down: the kicks are on the table as well. The field goal only
            // in range — the same rule the quarterback's mask applies.
            if (_play.Down >= Systems_GameRules.DOWNS_PER_SERIES && _play.Kind == Systems_PlayKind.Scrimmage)
            {
                _control.AddCard(Systems_Playbook.Punt);

                if (IsInFieldGoalRange(_play.LineOfScrimmageY))
                {
                    _control.AddCard(Systems_Playbook.FieldGoal);
                }
            }
        }

        /// <summary>Nine distinct plays, a partial Fisher-Yates shuffle of the whole book.</summary>
        private void Deal()
        {
            int count = Mathf.Min(Systems_Playbook.HAND_SIZE, _deck.Length);

            for (int index = 0; index < count; index++)
            {
                int swap = _rng.NextInt(index, _deck.Length);
                (_deck[index], _deck[swap]) = (_deck[swap], _deck[index]);
                _control.AddCard(Systems_Playbook.Plays[_deck[index]]);
            }
        }

        /// <summary>
        /// A play is a design and a formation; a kick is the call itself, latched
        /// before the snap the way a quarterback's pre-snap kick call is, which is
        /// what brings the kicking unit out (Systems_PlayModel.LatchCall).
        /// </summary>
        private void ApplyPick(int cardIndex)
        {
            if (cardIndex < 0 || cardIndex >= _control.HandCount
                || !_control.IsAwaitingSnap || _play.Phase != Systems_PlayPhase.PreSnap)
            {
                return;
            }

            Systems_PlayDesign design = _control.Hand[cardIndex];

            if (design.IsKick)
            {
                // A kick, once latched, cannot be taken back; the formation is
                // already re-forming for it. Picking it again changes nothing.
                _play.LatchCall(design.Call);

                if (_play.Call == design.Call)
                {
                    _control.Select(cardIndex);
                    HikeOnPick();
                }

                return;
            }

            if (_play.CallIsLatched)
            {
                return;
            }

            _play.SetDesign(design);
            _control.Select(cardIndex);
            HikeOnPick();
        }

        /// <summary>
        /// THE DRILL SNAPS ON THE PICK: one tap on a card is the call and the hike,
        /// which is what a two-minute game on a phone wants. The tap that picked
        /// it pairs with nothing (ForgetTap).
        /// </summary>
        private void HikeOnPick()
        {
            if (_game.Length.Arcade && _control.IsAwaitingSnap && _control.SelectedCard >= 0)
            {
                _control.Hike();
                _control.ForgetTap();
            }
        }

        private bool IsHumanDown()
        {
            return _game.Phase != Systems_GamePhase.Final
                && _game.Possession == HUMAN_TEAM
                && _play.Kind.HasLiveCall();
        }

        /// <summary>
        /// The offense player nearest <paramref name="world"/> inside the hover
        /// radius, other than whoever has the ball; -1 if nobody is. Linemen count,
        /// so a tap on one is a move into the pocket rather than snapped to a
        /// back two metres further away (BallToTarget).
        /// </summary>
        private int HoveredTeammate(Vector2 world)
        {
            int best = -1;
            float bestSquared = Systems_HumanControlModel.HOVER_RADIUS_METRES
                * Systems_HumanControlModel.HOVER_RADIUS_METRES;

            for (int slot = 0; slot < Systems_FormationBook.SLOTS_PER_SIDE; slot++)
            {
                Systems_IPlayerHandle player = _registry.Get(slot);

                if (player == null || player.IsCarrier)
                {
                    continue;
                }

                float squared = (player.Position - world).sqrMagnitude;

                if (squared < bestSquared)
                {
                    bestSquared = squared;
                    best = slot;
                }
            }

            return best;
        }

        /// <summary>
        /// Distance to the goal line plus the seventeen yards every real field goal
        /// carries — Agent_ActionLegality.IsInFieldGoalRange's rule, which lives in
        /// an assembly this one cannot see.
        /// </summary>
        private static bool IsInFieldGoalRange(float lineOfScrimmageY)
        {
            float yardsToGoalLine = Systems_FieldModel.YardsToAttackingGoal(lineOfScrimmageY);

            return yardsToGoalLine + Systems_GameRules.FIELD_GOAL_SNAP_YARDS
                <= Systems_GameRules.FIELD_GOAL_MAX_YARDS;
        }
    }
}
