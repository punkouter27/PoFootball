using PoFootball.Models;
using PoFootball.Rewards;
using PoFootball.Systems;
using Unity.MLAgents.Actuators;
using UnityEngine;

namespace PoFootball.Agents
{
    public sealed partial class Agent_FootballPlayer
    {
        /// <summary>
        /// Scripted football, used whenever no trained brain is bound — which,
        /// until a set is promoted against the current contract, is always.
        ///
        /// WHY THIS IS NOT A STUB ANY MORE. It used to write zeros for everyone and
        /// a Keep call for the quarterback. That is a legal action vector, so the
        /// down machinery ran and the clock advanced, but nobody moved: every play
        /// hit the 750-tick cap and expired, no tackle ever happened, no pass was
        /// ever thrown, and the entire game was twenty-two stationary shapes. The
        /// app was unreviewable without a trained brain, and there is no trained
        /// brain.
        ///
        /// It is deliberately simple — pursue, block, run, throw — and makes no
        /// attempt to be good. Its job is to exercise every branch of the rules
        /// layer (tackles, incompletions, interceptions, touchdowns, turnovers on
        /// downs, safeties) so a playthrough is worth watching and a bug in the
        /// game layer has somewhere to show itself.
        ///
        /// STEERING IS A VELOCITY since revision 17: Steer asks for a direction and
        /// a speed, and Agent_VelocityController — the same actuator every trained
        /// brain drives — does the turning. Through revision 16 the body was
        /// car-like at the action level and this method had to turn it by hand.
        /// </summary>
        public override void Heuristic(in ActionBuffers actionsOut)
        {
            ActionSegment<float> continuousActions = actionsOut.ContinuousActions;
            ActionSegment<int> discreteActions = actionsOut.DiscreteActions;

            for (int index = 0; index < continuousActions.Length; index++)
            {
                continuousActions[index] = 0f;
            }

            for (int index = 0; index < discreteActions.Length; index++)
            {
                discreteActions[index] = 0;
            }

            if (_play == null)
            {
                return;
            }

            // Before the snap the bodies are set; the only scripted decision is the
            // quarterback's kick-or-go on fourth down.
            if (_play.Phase == Systems_PlayPhase.PreSnap)
            {
                // On a human down the kick is a card he picks (Systems_QbChallengeSystem).
                if (_hasQuarterbackActions && _play.CanCallKick
                    && (_humanControl == null || !_humanControl.HumanOnOffense))
                {
                    discreteActions[PLAY_CALL_BRANCH] = (int)ChooseKickCall();
                }

                // THE SCRIPTED OFFENSE RUNS THE PLAYBOOK (revision 19). Until then
                // only the human's QB challenge did: every computer snap was the same
                // "run upfield and spread". The call is still the coach's
                // (PlannedCall); the card is a play in the book that runs it.
                if (_hasQuarterbackActions && _simMode == Systems_SimMode.Game)
                {
                    TryCallDesign();
                }


                return;
            }

            if (_play.Phase != Systems_PlayPhase.Live)
            {
                return;
            }

            // Cleared before TargetPoint, which sets it again only for the zone
            // branches. Full throttle is the default and anything that wants
            // damping has to ask for it.
            _settleRadius = 0f;

            // The human's player is written in OnActionReceived (OverrideWithHuman),
            // the one place that sees a brain's actions as well as these. Filling
            // it here too would spend his one-shot pass or handoff on a buffer the
            // override then overwrites.
            if (IsHumanControlled())
            {
                return;
            }

            Steer(continuousActions, TargetPoint());

            // ON A HUMAN DOWN NOBODY CALLS FOR HIM. A quarterback the human is not
            // steering at this moment — the ball came loose, say — would otherwise
            // write the script's planned call, and the dropback latch would commit
            // the human to it.
            if (_hasQuarterbackActions
                && (_humanControl == null || !_humanControl.HumanOnOffense))
            {
                HeuristicQuarterback(continuousActions, discreteActions);
            }
            else
            {
                HeuristicPitch(discreteActions);
            }
        }

        /// <summary>
        /// Where this player wants to be. One expression per job, which is the
        /// whole of the "tactics".
        /// </summary>
        private Vector2 TargetPoint()
        {
            Vector2 position = Position;

            // A kneel-down or a spike: nobody plays.
            if (_play.Kind == Systems_PlayKind.KneelDown || _play.Kind == Systems_PlayKind.Spike)
            {
                return position;
            }

            if (TrySpecialTeamsTarget(position, out Vector2 specialTeams))
            {
                return specialTeams;
            }

            // A LOOSE BALL IS EVERYBODY'S NEAR IT (revision 14). Whoever can get
            // there in a few strides goes for it; the rest keep their jobs.
            if (_ball != null && _ball.IsLoose
                && Vector2.Distance(position, _ball.Position) < LOOSE_BALL_CHASE_METRES)
            {
                return _ball.Position;
            }

            // A pitch in the air: the side that threw it goes to meet it.
            if (_ball != null && _ball.IsInFlight && _ball.PassKind == Systems_PassKind.Lateral
                && Vector2.Distance(position, _ball.Position) < LATERAL_CHASE_METRES)
            {
                return _ball.Position;
            }

            // Whoever has the ball runs at the goal line, drifting toward whichever
            // side of the field the nearest defender is not on. That drift is what
            // produces runs that break outside instead of everyone piling up on the
            // hash marks.
            // The scripted dropback, and then the pocket. A quarterback holding the
            // ball retreats off the line rather than running at the goal line like
            // any other carrier, which is what gives the pocket time to form and the
            // receivers time to get downfield.
            //
            // IT USED TO END THE INSTANT THE CALL LATCHED, and that was wrong. The
            // call latches DROPBACK_TICKS after the snap and the heuristic does not
            // release until THROW_AT_TICK, so a quarterback that had just committed
            // to a PASS spent the twenty ticks in between falling through to the
            // ordinary carrier branch below — turning round and running at the goal
            // line, straight into the four linemen rushing it, while still holding
            // the ball it was about to throw. Only once the throw window closes is
            // it really out of options, and only then does it scramble.
            // A RUN DOES NOT DROP BACK. The call is drawn before the latch
            // (PlannedCall), so on a planned run the quarterback stays at the depth
            // he took the snap at — out of his own end zone if he took it there —
            // and the back meets him there, instead of seven yards deep.
            if (_isCarrier && _hasQuarterbackActions && !_play.CallIsLatched
                && _play.Kind.HasLiveCall()
                && IsRunCall(PlannedCall()))
            {
                return new Vector2(
                    position.x,
                    Mathf.Max(
                        position.y,
                        Systems_FieldModel.OWN_GOAL_LINE_Y + RUN_GOAL_LINE_CUSHION_METRES));
            }

            if (_isCarrier && _hasQuarterbackActions && IsHoldingThePocket())
            {
                float dropback = _play.LineOfScrimmageY
                    - (Systems_SimConstants.DROPBACK_DEPTH_YARDS * Systems_FieldModel.YARD);

                // AND NOT INTO OUR OWN END ZONE. The drop used to be an unclamped
                // offset from the line of scrimmage, so any snap inside our own
                // seven put the target point behind the goal line and the
                // quarterback walked backwards over it — a safety, two points, and
                // the ball, conceded by the scripted behaviour on purpose every
                // time the offense was backed up. A real quarterback shortens the
                // drop when there is no room behind him, which is exactly what
                // taking the max does here.
                float floor = Systems_FieldModel.OWN_GOAL_LINE_Y
                    + (Systems_SimConstants.POCKET_GOAL_LINE_CUSHION_YARDS
                        * Systems_FieldModel.YARD);

                return new Vector2(PocketX(position), Mathf.Max(dropback, floor));
            }

            // THE MESH POINT. On a latched handoff the quarterback runs AT THE BACK,
            // not at the goal line.
            //
            // THIS IS THE STEP THAT WAS MISSING, and IsHoldingThePocket's summary
            // has always claimed it existed: "on a handoff the quarterback's job is
            // to close on the back, and Systems_BallSystem.TryHandoff completes on
            // proximity alone." The first half of that was never implemented. A
            // handoff drops out of the pocket branch the moment it latches and then
            // fell straight through to the ordinary carrier branch below — so the
            // quarterback turned and ran at the goal line still holding the ball,
            // while the back, no longer clearing the lane either, ran at the goal
            // line too. Two players four metres apart running the same direction at
            // the same speed close on each other only by accident, and TryHandoff
            // needs them inside HANDOFF_RADIUS — two metres.
            //
            // Measured over two full games: every handoff that failed to mesh became
            // a quarterback scramble, 11 of 80 plays in one game ended on the
            // MAX_PHYSICS_TICKS cap rather than on football, and one side finished a
            // game with MINUS 44 rushing yards.
            //
            // Targeting the back's live position rather than a fixed spot is what
            // makes it converge: the back is moving, and a static mesh point behind
            // the line would be stale by the time either arrived.
            // BOTH SIDES CLOSE ON EACH OTHER, and that redundancy is the point.
            //
            // A shallower mesh was tried and measured, because with both closing the
            // exchange lands near the MIDPOINT — the quarterback lines up 2.5 m
            // behind the line and the halfback 6.5 m, so the ball changes hands
            // around 4.5 m deep and the back has four yards to make up before he
            // reaches the line at all. That really is why a carry averages a couple
            // of yards here.
            //
            // Having the quarterback HOLD his depth and let the back come to him
            // fixes the geometry and breaks the play. Measured over a full game:
            // yards per play went NEGATIVE at -0.27, twenty-three of eighty-eight
            // plays died on the MAX_PHYSICS_TICKS cap, and there were sixteen punts.
            // A stationary quarterback has no way to recover when the back is held
            // up or knocked off his path — nobody is closing the gap, so the mesh
            // simply never happens and the down burns to the cap. Two players
            // converging always meet; one waiting depends on the other arriving.
            //
            // So the depth stays, and the yards-per-carry cost with it. The lever
            // that actually moved yards per play without breaking the down was
            // Systems_SimConstants.DEEP_SHOT_EVERY_N_PLAYS, which is where that
            // tuning lives.
            if (_isCarrier && _hasQuarterbackActions)
            {
                Systems_IPlayerHandle back = HandoffTarget();

                if (back != null)
                {
                    return back.Position;
                }
            }

            if (_isCarrier)
            {
                // THE CARRIER JUKES, BUT HE IS NOT UNCATCHABLE. This used to be a
                // binary: any opponent within six metres vertically produced a full
                // eight-metre sidestep directly away from him, recomputed every
                // decision. That is a perfect evasion policy against the nearest
                // defender — it never mistimes, never commits the wrong way, and
                // flips instantly the moment someone else becomes nearest. Measured
                // at 11.2 yards per play with one fourth down in an entire game.
                //
                // Now the cut is PROPORTIONAL to how close the man actually is and
                // half the size, so a defender who has the angle can still close it
                // off. A back running free in space is barely deflected; one with a
                // defender on his hip cuts hard.
                Systems_IPlayerHandle chaser = NearestOpponent();
                float lateral = 0f;

                if (chaser != null)
                {
                    float distance = Vector2.Distance(position, chaser.Position);
                    float closeness =
                        1f - Mathf.Clamp01(distance / Systems_SimConstants.EVASION_RANGE);

                    lateral = (position.x < chaser.Position.x ? -1f : 1f)
                        * Systems_SimConstants.EVASION_LATERAL * closeness;
                }

                // At the goal line HIS side attacks: +Y for the offense of the snap,
                // -Y for a defender returning a pick or a kick (revision 14).
                return new Vector2(
                    Mathf.Clamp(
                        position.x + lateral,
                        -Systems_FieldModel.HALF_WIDTH,
                        Systems_FieldModel.HALF_WIDTH),
                    Systems_FieldModel.GoalLineYOf(_side));
            }

            // THE BALL IS THE OTHER SIDE'S: chase it. The defense of the snap has its
            // assignments for that; the offense chasing a returner simply runs him
            // down.
            Systems_IPlayerHandle holder = CurrentCarrier();

            if (holder != null && holder.Side != _side && _side == Systems_TeamSide.Offense)
            {
                return InterceptOf(holder);
            }

            // THE BALL IS OURS AND WE ARE THE DEFENSE OF THE SNAP: a return. Get in
            // front of whoever is chasing it.
            if (holder != null && holder.Side == _side && _side == Systems_TeamSide.Defense)
            {
                return ReturnBlockTarget(position, holder);
            }

            if (_side == Systems_TeamSide.Defense)
            {
                return DefensiveTarget(position);
            }

            // Blockers stand BETWEEN the rusher and the ball rather than driving at
            // the rusher itself.
            //
            // Driving at him meant arriving where he had just been and shoving from
            // behind, which a rusher running past simply leaves. Taking the inside
            // position puts the blocker's body in the path to the quarterback, which
            // is the whole job — and it is the same thing Reward_Role.Block already
            // measures, so the scripted line and the reward finally want the same
            // thing instead of two different ones.
            // THE HUMAN'S PASS TO A SPOT (the QB challenge's double tap): it was
            // thrown at grass, not at a man, so every eligible team-mate in reach of
            // where it comes down breaks for it, as a receiver does for a ball in
            // the air. Whoever is under it first catches it.
            if (_side == Systems_TeamSide.Offense && !_isBlocker && !_hasQuarterbackActions
                && IsInReachOfLandingSpot(position))
            {
                return _ball.LandingSpot;
            }

            // A designed play (the QB challenge): every eligible team-mate of the
            // human runs the card's job until the ball is caught or handed off.
            if (_side == Systems_TeamSide.Offense && !_isBlocker && !_play.Design.IsNone
                && !_hasQuarterbackActions && IsBallStillInTheBackfield())
            {
                return DesignedTarget(position);
            }

            if (_isBlocker)
            {
                return BlockTarget(position);
            }

            // Backs clear the quarterback's retreat lane while the call is still
            // open. All three start on x = 0 — quarterback at -2.5, fullback at
            // -4.5, halfback at -6.5 — so a seven-yard dropback reverses straight
            // through both of them. Slot parity splits them opposite ways, which is
            // also what a back does on a pass: release to the flat.
            if (_isBack && !_play.CallIsLatched)
            {
                float lane = (_formationSlotIndex % 2 == 0) ? -1f : 1f;
                return new Vector2(
                    lane * Systems_SimConstants.POCKET_LANE_X, position.y);
            }

            // THE OTHER HALF OF THE MESH. The designated back closes on the
            // quarterback rather than running upfield away from him.
            //
            // Without this the fix above only halves the problem: a quarterback
            // chasing a back who is running away at the same top speed never gains a
            // metre, so the pair would cross HANDOFF_RADIUS only if the back happened
            // to be turning. Both sides closing makes the mesh deterministic — it
            // completes within a few ticks of the call latching, every time.
            //
            // It ends the moment the ball changes hands: _isCarrier is then true for
            // this player and the carrier branch above has already returned.
            if (_isBack && IsDesignatedBallCarrierOnHandoff())
            {
                Systems_IPlayerHandle quarterback =
                    _registry == null
                        ? null
                        : _registry.Get(Systems_Formation.QUARTERBACK_SLOT_INDEX);

                if (quarterback != null)
                {
                    return quarterback.Position;
                }
            }

            // Receivers and backs run upfield and spread. Slot index parity fans
            // them left and right so they do not all occupy the same lane.
            float split = (_formationSlotIndex % 2 == 0) ? -1f : 1f;

            return new Vector2(
                Mathf.Clamp(
                    position.x + (split * 10f),
                    -Systems_FieldModel.HALF_WIDTH,
                    Systems_FieldModel.HALF_WIDTH),
                Systems_FieldModel.ATTACKING_GOAL_LINE_Y);
        }

        /// <summary>
        /// Blockers stand BETWEEN the rusher and the ball rather than driving at
        /// the rusher itself — see TargetPoint. Shared by the five linemen and, on
        /// a designed play, by anyone whose job is Block.
        /// </summary>
        private Vector2 BlockTarget(Vector2 position)
        {
            Systems_IPlayerHandle opponent = NearestOpponent();
            if (opponent == null)
            {
                return new Vector2(position.x, position.y + 4f);
            }

            // RUN BLOCKING: FIRE OUT, THEN DRIVE (2026-10-16). Every snap was
            // pass protection — stand on the rusher's line to the ball — and on
            // a run the ball is a back six metres deep, so the whole line gave
            // ground toward him: sampled on the merged build, the defensive
            // front drove it from a metre behind the line to nearly five in
            // 1.2 s, and the handoff was taken inside the collapse. Every
            // snap now starts with the line coming off the ball into the man
            // in front, aiming past him upfield; a run keeps driving, and only
            // a called pass sets up to protect.
            // The EFFECTIVE call (Systems_PlayModel.EffectiveCall): the latched
            // one, or a human quarterback's designed play before he commits —
            // identical to the old test for every scripted snap.
            Systems_PlayCall call = _play.EffectiveCall;

            if (call == Systems_PlayCall.None || IsRunCall(call))
            {
                return opponent.Position + new Vector2(0f, RUN_BLOCK_DRIVE_METRES);
            }

            Vector2 anchor = _ball == null ? position : _ball.Position;
            Vector2 rusherToAnchor = anchor - opponent.Position;

            // Degenerate only if a rusher is standing exactly on the ball, in
            // which case there is no line to take and meeting him is correct.
            if (rusherToAnchor.sqrMagnitude < 0.0001f)
            {
                return opponent.Position;
            }

            return opponent.Position
                + (rusherToAnchor.normalized * Systems_SimConstants.BLOCK_CUSHION);
        }

        /// <summary>
        /// True while a designed play is still being run as designed: the
        /// quarterback has the ball, or has thrown it and it is in the air.
        /// </summary>
        private bool IsBallStillInTheBackfield()
        {
            if (_ball == null)
            {
                return false;
            }

            if (_ball.IsHeld)
            {
                return _ball.CarrierId == Systems_Formation.QUARTERBACK_SLOT_INDEX;
            }

            return _ball.IsInFlight && _ball.PassKind != Systems_PassKind.Lateral;
        }

        /// <summary>
        /// A pass to a spot is in the air and this player could get under it: no
        /// further from where it comes down than he can run in the flight left, at
        /// his top speed, plus the catch radius. Players out of reach keep doing
        /// what they were.
        /// </summary>
        private bool IsInReachOfLandingSpot(Vector2 position)
        {
            if (_ball == null || !_ball.HasLandingSpot)
            {
                return false;
            }

            float secondsLeft = Mathf.Max(0, _ball.LandingTicks - _ball.FlightTicks) * Time.fixedDeltaTime;
            float reach = (secondsLeft * _topSpeed) + Systems_SimConstants.CATCH_RADIUS;

            return (_ball.LandingSpot - position).sqrMagnitude <= reach * reach;
        }

        /// <summary>
        /// This player's job on the human quarterback's card (Systems_PlayDesign).
        /// A back the human has handed off to closes on him first, whatever the
        /// card said — the handoff completes on proximity (Systems_BallSystem
        /// .TryHandoff), so the back has to come for it.
        /// </summary>
        private Vector2 DesignedTarget(Vector2 position)
        {
            if (_routeEpisode != _play.EpisodeIndex)
            {
                _routeEpisode = _play.EpisodeIndex;
                _routeStart = position;
                _routeLegComplete = false;
            }

            Systems_IPlayerHandle quarterback = _registry == null
                ? null
                : _registry.Get(Systems_Formation.QUARTERBACK_SLOT_INDEX);

            if (_isBack && quarterback != null && IsDesignatedBallCarrierOnHandoff())
            {
                return quarterback.Position;
            }

            Systems_Route route = _play.Design.RouteOf(_formationSlotIndex);

            if (route == Systems_Route.Handoff)
            {
                // Coming for the ball until the quarterback commits elsewhere: once
                // a call has latched that is not this back's handoff, he blocks.
                if (!_play.CallIsLatched && quarterback != null)
                {
                    return quarterback.Position;
                }

                route = Systems_Route.Block;
            }

            if (route == Systems_Route.Block)
            {
                return BlockTarget(position);
            }

            // PLAY ACTION (revision 19): to the mesh beside the quarterback as if for
            // the ball, until the call is made — then out to the flat.
            if (route == Systems_Route.Fake && !_play.CallIsLatched && quarterback != null)
            {
                float side = _routeStart.x >= 0f ? 1f : -1f;
                return quarterback.Position + new Vector2(side * PLAY_ACTION_MESH_METRES, 0f);
            }

            Vector2 target = Systems_RouteBook.TargetFor(
                route, _routeStart, _play.LineOfScrimmageY, position,
                ref _routeLegComplete, out float settleRadius);

            _settleRadius = settleRadius;
            return target;
        }

        /// <summary>
        /// Whether the human is steering this player right now
        /// (Systems_HumanControlModel.IsControlling).
        /// </summary>
        private bool IsHumanControlled()
        {
            return _humanControl != null
                && _play != null
                && _humanControl.IsControlling(
                    _side == Systems_TeamSide.Offense,
                    _isCarrier,
                    _play.Phase == Systems_PlayPhase.Live);
        }

        /// <summary>Whether this snap is the QB challenge human's (Systems_HumanControlModel.HumanOnOffense).</summary>
        private bool IsHumanDown()
        {
            return _humanControl != null && _humanControl.HumanOnOffense;
        }

        /// <summary>
        /// Replaces this step's actions with the human's, from a cleared buffer as
        /// Heuristic starts from, so nothing the brain wrote survives into a
        /// branch he did not set.
        /// </summary>
        private void OverrideWithHuman(ActionBuffers actions)
        {
            ActionSegment<float> continuousActions = actions.ContinuousActions;
            ActionSegment<int> discreteActions = actions.DiscreteActions;

            for (int index = 0; index < continuousActions.Length; index++)
            {
                continuousActions[index] = 0f;
            }

            for (int index = 0; index < discreteActions.Length; index++)
            {
                discreteActions[index] = 0;
            }

            HumanControl(continuousActions, discreteActions);
        }

        /// <summary>
        /// The human's player: run to the spot he tapped, act on a team-mate he
        /// tapped, throw to a spot he double-tapped. Written into the same action
        /// buffer a brain or the script would fill, so the mask's predicates and
        /// the handlers judge it exactly as they judge them (Agent_ActionLegality).
        /// </summary>
        private void HumanControl(
            ActionSegment<float> continuousActions, ActionSegment<int> discreteActions)
        {
            Vector2 command = _humanControl.CommandToward(Position, Velocity, _formationSlotIndex);
            Vector2 up = Facing;
            Vector2 left = new Vector2(-up.y, up.x);

            continuousActions[0] = Vector2.Dot(command, up);
            continuousActions[1] = Vector2.Dot(command, left);

            int targetSlot = _humanControl.TakeAction();
            Systems_IPlayerHandle mate =
                targetSlot >= 0 && _registry != null ? _registry.Get(targetSlot) : null;

            if (!_hasQuarterbackActions)
            {
                // Anyone but the quarterback: a tap on a team-mate level with
                // him or behind is a pitch (to the nearest such man, the branch's
                // only target).
                if (mate != null
                    && mate.Position.y - Position.y <= Systems_SimConstants.LATERAL_LEVEL_TOLERANCE)
                {
                    discreteActions[LATERAL_BRANCH] = LATERAL_PITCH;
                }

                return;
            }

            if (_humanControl.TakePass(out Vector2 spot))
            {
                HumanPassToSpot(continuousActions, discreteActions, spot);
                return;
            }

            HumanQuarterback(continuousActions, discreteActions, mate);
        }

        /// <summary>
        /// The double tap: a forward pass to the spot, if a run has not already
        /// been committed to. The ball system brings it down there
        /// (Systems_BallSystem.Throw); the aim here only has to point at it. A
        /// spot inside MIN_CATCH_DISTANCE could never be caught by anybody and is
        /// a tap on his own feet, not a throw.
        /// </summary>
        private void HumanPassToSpot(
            ActionSegment<float> continuousActions, ActionSegment<int> discreteActions,
            Vector2 spot)
        {
            Vector2 toSpot = spot - Position;

            // Agent_ActionLegality.CanReleasePass's rules that hold before the call
            // latches, checked first so a refused throw leaves no spot behind for
            // the ball system to find on a later one.
            if (toSpot.magnitude < Systems_SimConstants.MIN_CATCH_DISTANCE
                || _play.ForwardPassThrown
                || _play.PhysicsTick > Systems_SimConstants.THROW_WINDOW_TICKS
                || Position.y > _play.LineOfScrimmageY)
            {
                return;
            }

            bool latched = _play.CallIsLatched;

            if (latched && !_play.Call.IsPass())
            {
                return;
            }

            if (!latched)
            {
                discreteActions[PLAY_CALL_BRANCH] = _play.Design.IsPass
                    ? (int)_play.Design.Call
                    : (int)Systems_PlayCall.Pass;
            }

            _humanControl.NoteIntendedSpot(spot);

            Vector2 aim = toSpot.normalized;
            discreteActions[THROW_BRANCH] = THROW_RELEASE;
            continuousActions[2] = aim.x;
            continuousActions[3] = aim.y;
        }

        /// <summary>
        /// The quarterback's tap on a team-mate beside or behind him (the QB
        /// challenge system sends no other): a back within reach is a handoff,
        /// anyone else a pitch. Nothing tapped and over the line of scrimmage with
        /// no call is a keeper. Each latches its call on the spot
        /// (HandleQuarterback). Passes are double taps, HumanPassToSpot.
        /// </summary>
        private void HumanQuarterback(
            ActionSegment<float> continuousActions, ActionSegment<int> discreteActions,
            Systems_IPlayerHandle mate)
        {
            bool latched = _play.CallIsLatched;

            if (mate == null)
            {
                // A RUN CARD HANDS OFF BY ITSELF. He picked the halfback dive: the
                // halfback gets the ball at the mesh (Systems_BallSystem.TryHandoff)
                // and he steers the runner, with no tap on a back to get right
                // first. Only a designed handoff — a keeper or a pass card is still
                // his to play.
                if (!latched && _play.Kind.HasLiveCall()
                    && Systems_Formation.HandoffSlotOf(_play.Design.Call) >= 0
                    && Position.y <= _play.LineOfScrimmageY)
                {
                    discreteActions[PLAY_CALL_BRANCH] = (int)_play.Design.Call;
                    return;
                }

                if (!latched && _play.Kind.HasLiveCall() && Position.y > _play.LineOfScrimmageY)
                {
                    discreteActions[PLAY_CALL_BRANCH] = (int)Systems_PlayCall.KeepQuarterback;
                }

                return;
            }

            Vector2 offset = mate.Position - Position;
            bool levelOrBehind = offset.y <= Systems_SimConstants.LATERAL_LEVEL_TOLERANCE;

            if (levelOrBehind)
            {
                bool isBack = mate.Id == Systems_FormationBook.FULLBACK_SLOT_INDEX
                    || mate.Id == Systems_FormationBook.HALFBACK_SLOT_INDEX;

                if (!latched && isBack
                    && offset.magnitude <= Systems_SimConstants.HANDOFF_RADIUS + HUMAN_HANDOFF_REACH_METRES)
                {
                    discreteActions[PLAY_CALL_BRANCH] = mate.Id == Systems_FormationBook.FULLBACK_SLOT_INDEX
                        ? (int)Systems_PlayCall.HandoffFullback
                        : (int)Systems_PlayCall.HandoffHalfback;
                    return;
                }

                // A pitch. With a pass already called the release would be a
                // forward pass thrown backwards — refused rather than wasted.
                if (latched && _play.Call.IsPass())
                {
                    return;
                }

                if (!latched)
                {
                    discreteActions[PLAY_CALL_BRANCH] = (int)Systems_PlayCall.KeepQuarterback;
                }

                Vector2 pitch = offset.sqrMagnitude > 0.0001f ? offset.normalized : Vector2.down;
                discreteActions[THROW_BRANCH] = THROW_RELEASE;
                continuousActions[2] = pitch.x;
                continuousActions[3] = pitch.y;
            }
        }

        /// <summary>
        /// The back this play's call hands off to, or null when the call is not a
        /// handoff, has not latched yet, or the ball has already changed hands.
        ///
        /// The slot comes from Systems_Formation.HandoffSlotOf, which
        /// Systems_BallSystem.TryHandoff reads too: one decides where the
        /// quarterback runs, the other whether arriving there completes the handoff,
        /// so they must never disagree.
        /// </summary>
        private Systems_IPlayerHandle HandoffTarget()
        {
            int slot = HandoffTargetSlot();

            if (slot < 0 || _registry == null)
            {
                return null;
            }

            return _registry.Get(slot);
        }

        private int HandoffTargetSlot()
        {
            if (_play == null || !_play.CallIsLatched)
            {
                return -1;
            }

            return Systems_Formation.HandoffSlotOf(_play.Call);
        }

        /// <summary>
        /// True when THIS player is the back the latched handoff is going to and the
        /// quarterback is still holding the ball.
        /// </summary>
        private bool IsDesignatedBallCarrierOnHandoff()
        {
            if (_ball == null || !_ball.IsHeld)
            {
                return false;
            }

            // Already ours, or already someone else's — either way there is no mesh
            // left to run.
            if (_ball.CarrierId != Systems_Formation.QUARTERBACK_SLOT_INDEX)
            {
                return false;
            }

            return HandoffTargetSlot() == _formationSlotIndex;
        }

        /// <summary>
        /// Whether the quarterback is still a passer rather than a runner: either it
        /// has not committed to anything yet, or it has called a pass and the throw
        /// window is still open.
        ///
        /// A handoff drops out of here the moment it latches, which is correct — on
        /// a handoff the quarterback's job is to close on the back, and
        /// Systems_BallSystem.TryHandoff completes on proximity alone. That closing
        /// is TargetPoint's mesh branch; until it was written this comment described
        /// behaviour that did not exist and the quarterback ran at the goal line
        /// holding the ball instead.
        /// </summary>
        private bool IsHoldingThePocket()
        {
            if (!_play.CallIsLatched)
            {
                return true;
            }

            return _play.Call.IsPass()
                && _play.PhysicsTick <= Systems_SimConstants.THROW_WINDOW_TICKS;
        }

        /// <summary>
        /// Where a defender wants to be.
        ///
        /// THIS USED TO BE ONE LINE — every defender, every tick, targeted the ball.
        /// That produced eleven bodies converging on the quarterback the instant the
        /// ball was snapped: no coverage, no leverage, nothing between a receiver and
        /// the end zone. The 4-3 with two-high safeties that Systems_Formation lines
        /// up was cosmetic, dissolving into a swarm before anyone had run a step, and
        /// the two split receivers were uncovered about a second after every snap.
        ///
        /// The structure below is Cover 1 and it is only three ideas deep:
        ///
        ///   THE BALL IN THE AIR OVERRIDES EVERYTHING. Assignments exist to stop the
        ///   ball being caught; once it is thrown, the ball IS the assignment. This
        ///   is also what keeps a pass contested rather than a free completion, which
        ///   is the property Systems_BallSystem.FindCatcher depends on to make
        ///   coverage worth learning at all.
        ///
        ///   SO DOES A BALL PAST THE LINE. A carrier who has crossed the line of
        ///   scrimmage has beaten the call; holding a zone behind him is how a five
        ///   yard gain becomes sixty. Everyone chases.
        ///
        ///   OTHERWISE, PLAY YOUR JOB. Linemen rush, linebackers hold a zone,
        ///   corners and the strong safety play their man, the free safety plays the
        ///   deep middle.
        ///
        /// None of this is reachable by a trained policy — it is the heuristic only.
        /// A brain sees the same observations it always did and is free to invent
        /// something better.
        /// </summary>
        private Vector2 DefensiveTarget(Vector2 position)
        {
            if (_ball == null || _play == null)
            {
                return position;
            }

            // A PASS IN THE AIR: GO TO WHERE IT IS GOING (2026-10-16). Every defender
            // used to steer at the ball's current position, which on a long throw
            // is behind the catch for its whole flight: eleven men converged on
            // where the ball had been, arrived after the receiver had it, and in a
            // measured game fourteen of thirty-seven passes went for touchdowns.
            // The same intercept every defender already runs at a carrier, solved
            // against the ball's velocity, puts them on its path instead.
            if (_ball.IsInFlight)
            {
                // Realistic reaction delay on throws (#7): defenders do not instantly
                // warp off their coverage landmarks the millisecond the ball leaves the hand.
                if (_ball.FlightTicks >= DEFENDER_READ_TICKS)
                {
                    if (IsInReachOfLandingSpot(position))
                    {
                        return _ball.LandingSpot;
                    }

                    // Keep far-side defenders disciplined unless reasonably close to the ball lane.
                    float distToBall = Vector2.Distance(position, _ball.Position);
                    if (distToBall <= 18f || _role == Systems_PlayerRole.Safety)
                    {
                        return InterceptPoint(_ball.Position, _ball.Velocity);
                    }
                }

                // Until read triggers (or if far-side), hold coverage landmark / rush QB.
                if (_role == Systems_PlayerRole.DefensiveLine)
                {
                    return InterceptPoint(_ball.Position, _ball.Velocity);
                }
            }

            Systems_IPlayerHandle carrier = CurrentCarrier();

            if (carrier == null)
            {
                return _ball.Position;
            }

            if (carrier.Position.y > _play.LineOfScrimmageY)
            {
                return InterceptOf(carrier);
            }

            // THE QB CHALLENGE'S DEFENSE READS PASS FIRST (DRILL_RUN_READ_TICKS).
            // On the player's snaps it sits in a coverage shell, and for a moment
            // after the handoff it plays the pass it is set for: every man holds
            // his ground — the line engaged, the rest in their drops. Without that
            // beat the line broke for the back the tick he had the ball and met
            // him in the backfield on most carries; sent at the quarterback
            // instead, it ran straight through the back's path to him.
            if (IsReadingPassOnHumanRun(carrier))
            {
                _settleRadius = ZONE_SETTLE_RADIUS;
                return position;
            }

            switch (_role)
            {
                case Systems_PlayerRole.DefensiveLine:
                    return InterceptOf(carrier);

                // The two branches that return a SPOT rather than a body. Both ease
                // in rather than charging — see ZONE_SETTLE_RADIUS.
                case Systems_PlayerRole.Linebacker:
                    _settleRadius = ZONE_SETTLE_RADIUS;
                    return LinebackerZone(carrier);

                case Systems_PlayerRole.Cornerback:
                case Systems_PlayerRole.Safety:
                    _settleRadius = ZONE_SETTLE_RADIUS;
                    return CoverageSpot(carrier);

                default:
                    return InterceptOf(carrier);
            }
        }

        /// <summary>
        /// True for DRILL_RUN_READ_TICKS after the ball is handed or pitched to a
        /// back on the human's own snap (Systems_HumanControlModel.HumanOnOffense).
        /// Never in training or any computer-only game, where no snap is a human's.
        /// </summary>
        private bool IsReadingPassOnHumanRun(Systems_IPlayerHandle carrier)
        {
            if (_humanControl == null || !_humanControl.HumanOnOffense || _registry == null)
            {
                return false;
            }

            if (_runReadEpisode != _play.EpisodeIndex)
            {
                _runReadEpisode = _play.EpisodeIndex;
                _runReadHandoffTick = -1;
            }

            if (carrier.Id == Systems_Formation.QUARTERBACK_SLOT_INDEX
                || carrier.Id >= Systems_FormationBook.SLOTS_PER_SIDE
                || _play.ForwardPassThrown)
            {
                return false;
            }

            if (_runReadHandoffTick < 0)
            {
                _runReadHandoffTick = _play.PhysicsTick;
            }

            return _play.PhysicsTick - _runReadHandoffTick < Systems_GameRules.DRILL_RUN_READ_TICKS;
        }

        private int _runReadEpisode = -1;
        private int _runReadHandoffTick = -1;

        /// <summary>
        /// Where to run to actually MEET the carrier, rather than where he is now.
        ///
        /// PURE PURSUIT CANNOT CATCH ANYBODY. Steering at a runner's current
        /// position means arriving where he has just been, so a defender only ever
        /// closes if he is strictly faster — and Systems_RoleTable gives a corner
        /// and a receiver the same 9.3 m/s, a linebacker and a back within a whisker
        /// of each other. Once a carrier cleared the line he was, in practice,
        /// uncatchable: a 40-play sample came back with eleven touchdowns and six
        /// plays that hit the clock with nobody having laid a hand on him.
        ///
        /// This is the same mistake the blocker branch above already documents —
        /// "driving at him meant arriving where he had just been" — and the same
        /// fix. Solving for the intercept lets equal speed be enough, because the
        /// defender cuts the angle instead of running the same path a step behind.
        ///
        /// Three Newton iterations, exactly as LeadAim does for a throw: the flight
        /// time depends on the distance, which depends on the lead. It converges
        /// immediately at these speeds and needs no closed form.
        /// </summary>
        private Vector2 InterceptOf(Systems_IPlayerHandle carrier)
        {
            return InterceptPoint(carrier.Position, carrier.Velocity);
        }

        /// <summary>
        /// Where to run to meet something moving at <paramref name="velocity"/> from
        /// <paramref name="from"/>: a carrier, or a ball in the air.
        /// </summary>
        private Vector2 InterceptPoint(Vector2 from, Vector2 velocity)
        {
            float speed = _topSpeed;

            if (speed <= 0.01f)
            {
                return from;
            }

            Vector2 origin = Position;
            Vector2 carrierPosition = from;
            Vector2 carrierVelocity = velocity;

            Vector2 aim = carrierPosition;

            for (int iteration = 0; iteration < 3; iteration++)
            {
                float seconds = (aim - origin).magnitude / speed;

                // Capped so a runner who is briefly faster cannot throw the solution
                // out to the far end of the field, which would turn a pursuit into a
                // sprint at the end zone and give up the angle entirely.
                seconds = Mathf.Min(seconds, MAX_PURSUIT_LEAD_SECONDS);

                aim = carrierPosition + (carrierVelocity * seconds);
            }

            return aim;
        }

        /// <summary>
        /// The ball's carrier, or null while it is in the air. Read straight from
        /// the ball model rather than through Systems_Referee so this works for an
        /// agent that was never injected with one.
        /// </summary>
        private Systems_IPlayerHandle CurrentCarrier()
        {
            if (_ball == null || !_ball.IsHeld || _registry == null)
            {
                return null;
            }

            return _registry.Get(_ball.CarrierId);
        }

        /// <summary>
        /// A linebacker's spot: true zone/pattern-match landmark when in a zone shell (#1),
        /// with authentic Play-Action run-key bite (#14) when the offense runs a fake mesh.
        /// </summary>
        private bool IsPlayActionActive()
        {
            if (!_play.Design.IsNone)
            {
                return _play.Design.Halfback == Systems_Route.Fake
                    || _play.Design.Fullback == Systems_Route.Fake;
            }

            // Trigger authentic play-action bite in AI-vs-AI games on deep shots out of heavy/under-center sets (#4).
            return _play.Call == Systems_PlayCall.PassDeep
                && (Formations.Offense == Systems_OffensiveFormation.ProI
                    || Formations.Offense == Systems_OffensiveFormation.StrongI
                    || Formations.Offense == Systems_OffensiveFormation.Wing);
        }

        private Vector2 LinebackerZone(Systems_IPlayerHandle carrier)
        {
            Vector2 spot;
            if (Systems_ZoneCoveragePlanner.UsesZoneRules(Formations.Defense))
            {
                spot = Systems_ZoneCoveragePlanner.ResolveZoneOrPatternMatch(
                    Systems_ZoneCoveragePlanner.ShellFor(Formations.Defense),
                    _formationSlotIndex,
                    _play.LineOfScrimmageY,
                    _play.LineOfScrimmageX,
                    carrier.Position,
                    _registry);
            }
            else
            {
                float anchorX = Formations.GetSlot(_formationSlotIndex).OffsetX;

                float x = anchorX
                    + ((carrier.Position.x - anchorX) * Systems_SimConstants.ZONE_BALL_LEAN);

                float y = _play.LineOfScrimmageY
                    + (Systems_SimConstants.LINEBACKER_DROP_YARDS * Systems_FieldModel.YARD);

                spot = new Vector2(
                    Mathf.Clamp(x, -Systems_FieldModel.HALF_WIDTH, Systems_FieldModel.HALF_WIDTH),
                    y);
            }

            if (IsPlayActionActive())
            {
                spot = Systems_RunPassConflictSystem.ApplyPlayActionBite(
                    spot, Position, carrier.Position, _play.PhysicsTick, true, _role, _traits);
            }

            return spot;
        }

        /// <summary>
        /// A cover defender's spot: true zone/pattern-match coverage (#1) on zone shells
        /// (Cover 2, Cover 3, Quarters, Tampa 2), or goalside man leverage on man fronts.
        /// </summary>
        private Vector2 CoverageSpot(Systems_IPlayerHandle carrier)
        {
            if (Systems_ZoneCoveragePlanner.UsesZoneRules(Formations.Defense))
            {
                Vector2 zoneSpot = Systems_ZoneCoveragePlanner.ResolveZoneOrPatternMatch(
                    Systems_ZoneCoveragePlanner.ShellFor(Formations.Defense),
                    _formationSlotIndex,
                    _play.LineOfScrimmageY,
                    _play.LineOfScrimmageX,
                    carrier.Position,
                    _registry);

                if (IsPlayActionActive() && _role == Systems_PlayerRole.Safety)
                {
                    zoneSpot = Systems_RunPassConflictSystem.ApplyPlayActionBite(
                        zoneSpot, Position, carrier.Position, _play.PhysicsTick, true, _role, _traits);
                }

                return zoneSpot;
            }

            int assignedSlot = Formations.CoverageAssignmentFor(_formationSlotIndex);

            Systems_IPlayerHandle receiver = assignedSlot < 0 || _registry == null
                ? null
                : _registry.Get(assignedSlot);

            if (receiver == null)
            {
                // The free safety. Deep middle, leaning slightly to the ball, so
                // nothing gets behind the coverage down either seam.
                float deepY = _play.LineOfScrimmageY
                    + (Systems_SimConstants.SAFETY_DEPTH_YARDS * Systems_FieldModel.YARD);

                return new Vector2(
                    carrier.Position.x * Systems_SimConstants.ZONE_BALL_LEAN, deepY);
            }

            // Between the receiver and the end zone it is running at — see
            // Systems_SimConstants.COVERAGE_CUSHION for why not on top of it.
            return new Vector2(
                receiver.Position.x,
                receiver.Position.y + Systems_SimConstants.COVERAGE_CUSHION);
        }

        /// <summary>
        /// Turns a world-space destination into a velocity command: toward it, at
        /// full speed, in the body's frame (revision 17).
        ///
        /// The turning is Agent_VelocityController's now — it used to be here, nine
        /// lines that scaled drive by alignment so a player turning around rotated on
        /// the spot instead of driving off. The scripted players keep it by asking
        /// for a direction like everybody else, and a zone defender easing onto his
        /// spot asks for less than BACKPEDAL_SPEED_FRACTION, so one settling onto a
        /// spot behind him backpedals into it, which is what a zone drop is.
        /// </summary>
        private void Steer(ActionSegment<float> continuousActions, Vector2 target)
        {
            Vector2 toTarget = target - Position;

            if (toTarget.sqrMagnitude < 0.0001f)
            {
                return;
            }

            float throttle = 1f;

            // Ease off approaching a spot that is not going anywhere, so the body
            // settles onto it instead of oscillating across it.
            if (_settleRadius > 0f)
            {
                throttle = Mathf.Clamp01(toTarget.magnitude / _settleRadius);
            }

            Vector2 up = Facing;
            Vector2 left = new Vector2(-up.y, up.x);
            Vector2 command = toTarget.normalized * throttle;

            continuousActions[0] = Vector2.Dot(command, up);
            continuousActions[1] = Vector2.Dot(command, left);
        }

        /// <summary>
        /// The quarterback's call and, on a pass, the throw.
        ///
        /// The call is chosen from field position rather than at random so a
        /// playthrough shows the whole playbook without being unwatchably erratic:
        /// throw from deep, run when close. Slot parity picks between the two
        /// handoffs, which is enough to keep both in the sample.
        /// </summary>
        private void HeuristicQuarterback(
            ActionSegment<float> continuousActions, ActionSegment<int> discreteActions)
        {
            // A kick, a kneel, a spike: the quarterback is a kicker or a clock, and
            // throws nothing.
            if (!_play.Kind.HasLiveCall())
            {
                return;
            }

            if (!_play.CallIsLatched)
            {
                discreteActions[0] = (int)PlannedCall();
                return;
            }

            if (_play.Call == Systems_PlayCall.KeepQuarterback)
            {
                HeuristicOption(continuousActions, discreteActions);
                return;
            }

            if (!_play.Call.IsPass() || !CanReleasePass())
            {
                return;
            }

            // Hold the ball a moment so the routes develop, then release inside the
            // window OnActionReceived enforces. A deep shot holds longer, because a
            // fifteen-yard route is still eight yards downfield at THROW_AT_TICK.
            bool isDeepShot = _play.Call == Systems_PlayCall.PassDeep;

            int releaseTick = isDeepShot
                ? Systems_SimConstants.DEEP_SHOT_THROW_AT_TICK
                : THROW_AT_TICK;

            // Jitter the release so the same call does not unfold tick for tick the
            // way it did last time. Drawn once per play rather than per tick — a
            // fresh draw every step would re-roll until it passed and defeat itself.
            releaseTick += ReleaseJitterForThisPlay();

            if (_play.PhysicsTick < releaseTick
                || _play.PhysicsTick > Systems_SimConstants.THROW_WINDOW_TICKS)
            {
                return;
            }

            // On a deep play, look downfield first and only settle for the ordinary
            // read if nobody got open deep. Without the fallback a covered deep
            // route would hold the ball until the window shut and turn every deep
            // call into a scramble.
            Systems_IPlayerHandle target = isDeepShot ? DeepReceiver() : null;

            if (target == null)
            {
                target = MostOpenReceiver();
            }

            // NOBODY OPEN AND THE RUSH ON HIM (revision 14): from outside the
            // tackle box he throws it away rather than take the sack. From inside
            // it he throws to his read anyway — a throw at nobody from the pocket
            // is intentional grounding.
            bool covered = target == null || RoomOf(target) < COVERED_ROOM_METRES;

            if (covered && IsUnderPressure()
                && Mathf.Abs(Position.x) > Systems_SimConstants.TACKLE_BOX_HALF_WIDTH)
            {
                float sideline = Position.x >= 0f ? 1f : -1f;
                Vector2 away = new Vector2(sideline, THROWAWAY_UPFIELD_SLOPE).normalized;

                discreteActions[1] = 1;
                continuousActions[2] = away.x;
                continuousActions[3] = away.y;
                return;
            }

            if (target == null)
            {
                return;
            }

            Vector2 aim = LeadAim(target);

            // A TOUCH PASS (revision 19): with a defender sitting in the lane
            // underneath, a softer ball climbs over him — the arc is real now — where
            // a bullet goes straight through his hands.
            if (IsDefenderInTheLane(target.Position))
            {
                aim *= TOUCH_PASS_AIM;
            }


            discreteActions[1] = 1;
            continuousActions[2] = aim.x;
            continuousActions[3] = aim.y;
        }

        /// <summary>
        /// Where to throw so that the ball and the receiver arrive together.
        ///
        /// THE PREVIOUS VERSION AIMED AT target.Position, AND THAT MADE MOST PASSES
        /// UNCATCHABLE BY CONSTRUCTION. Systems_BallSystem flies the ball in a
        /// straight line at a fixed speed and completes the catch only when someone
        /// is within CATCH_RADIUS — 1.2 m — of it. A receiver twenty metres downfield
        /// is most of a second of flight away and has run five or six metres in that
        /// time, so the ball arrived four or five catch radii behind him. Every
        /// throw at a moving target was a scripted incompletion, and no amount of
        /// route running or coverage could change that.
        ///
        /// The fix is the standard intercept solve. Guess a flight time from the
        /// present separation, walk the receiver along its own velocity by that
        /// much, remeasure against the new point. It converges geometrically; three
        /// passes is well under a centimetre for any throw this field allows, and it
        /// allocates nothing.
        ///
        /// The release speed is read from the same constant Systems_BallSystem uses,
        /// because HeuristicQuarterback hands it a unit-length aim and unit length
        /// is full power. If either side of that is ever retuned the lead follows it
        /// rather than quietly going stale.
        /// </summary>
        private Vector2 LeadAim(Systems_IPlayerHandle target)
        {
            Vector2 origin = Position;
            Vector2 targetPosition = target.Position;
            Vector2 targetVelocity = target.Velocity;

            const float SPEED = Systems_SimConstants.PASS_SPEED_MAX;

            Vector2 aimPoint = targetPosition;

            for (int iteration = 0; iteration < 3; iteration++)
            {
                float flightSeconds = (aimPoint - origin).magnitude / SPEED;
                aimPoint = targetPosition + (targetVelocity * flightSeconds);
            }

            Vector2 aim = aimPoint - origin;

            // A receiver standing exactly on the quarterback has no direction to be
            // led in; straight downfield is the same fallback Systems_BallSystem
            // applies to a degenerate aim.
            if (aim.sqrMagnitude < 1e-4f)
            {
                return Vector2.up;
            }

            // The exact lead, deliberately. The throw's error used to be added
            // here; since revision 13 Systems_BallSystem.Throw applies it to the
            // ball, for every quarterback (THROW_SCATTER_BASE_DEGREES).
            return aim.normalized;
        }

        /// <summary>
        /// This play's release-timing offset, drawn once and held for the play.
        ///
        /// HELD, NOT REDRAWN. HeuristicQuarterback runs every decision step, so a
        /// fresh draw each tick would be re-rolled until one of them happened to
        /// clear the threshold — which is not jitter, it is just the earliest tick
        /// with a lucky draw, and the effect would collapse back to deterministic.
        /// Keying the cached value on the episode index is what makes it one draw
        /// per play.
        /// </summary>
        private int ReleaseJitterForThisPlay()
        {
            if (_releaseJitterEpisode != _play.EpisodeIndex)
            {
                _releaseJitterEpisode = _play.EpisodeIndex;

                float unit = (NextHeuristicUnit() * 2f) - 1f;
                _releaseJitterTicks = Mathf.RoundToInt(unit * THROW_RELEASE_JITTER_TICKS);
            }

            return _releaseJitterTicks;
        }

        /// <summary>
        /// Charges the quarterback for repeating itself, and records the call in
        /// the rolling window the charge is computed from.
        ///
        /// The window is this agent's own, deliberately: Agent_Telemetry keeps a
        /// separate 200-play histogram for the Call/Entropy series, and the two
        /// must not share state. That one is a measurement and has to stay a
        /// faithful record of what happened; this one is part of the reward and
        /// feeds back into what happens next. Wiring the reward to read the
        /// telemetry would make the metric that detects a collapse a participant
        /// in causing one.
        /// </summary>
        private void ChargeCallRepetition(Systems_PlayCall call)
        {
            int index = (int)call;

            if (index < 0 || index >= _callCounts.Length)
            {
                return;
            }

            // Share BEFORE recording this call, so a quarterback is charged for the
            // habit it already had rather than for the play it is about to run.
            float charge = Reward_Call.Repetition(Reward_Call.ShareOf(_callCounts, call));

            AddReward(charge);
            _callRewardSum += charge;

            // Fixed-size ring: evict the oldest, add the new one. No allocation.
            if (_callWindowFilled == Systems_SimConstants.CALL_HISTORY_PLAYS)
            {
                _callCounts[(int)_callWindow[_callWindowCursor]]--;
            }
            else
            {
                _callWindowFilled++;
            }

            _callWindow[_callWindowCursor] = call;
            _callCounts[index]++;
            _callWindowCursor =
                (_callWindowCursor + 1) % Systems_SimConstants.CALL_HISTORY_PLAYS;
        }

        /// <summary>
        /// The heuristic's own RNG, seeded once from <see cref="Systems_EpisodeSeed"/>.
        ///
        /// WHY THE HEURISTIC IS STOCHASTIC AT ALL. Everything under it is
        /// deterministic by design — fixed delta time, seeded spots, a fixed
        /// formation — so a play call chosen by slot parity made the whole game
        /// deterministic too. With no promoted brain the heuristic IS the policy, and
        /// two sessions of SCN_GAME produced the same play tally to the digit and the
        /// same final score. Variety has to enter through the policy, because that is
        /// the only part of the loop that is allowed to be stochastic: a trained
        /// quarterback samples from a distribution every down, and this is the
        /// stand-in for one.
        ///
        /// THE SIMULATION STAYS REPRODUCIBLE. The seed comes from
        /// Systems_EpisodeSeed, which Systems_GameLifetimeScope pins in Training and
        /// varies per session in Game. A training run therefore replays call for
        /// call, which UNITY_RULES section 2 asks for; a played game does not, which
        /// is what makes it a game. The slot index is folded in so 22 players do not
        /// draw the same stream.
        ///
        /// Unity.Mathematics.Random is a struct, so this costs no allocation on a
        /// path that runs every decision step.
        /// </summary>
        private Unity.Mathematics.Random _heuristicRng;

        /// <summary>
        /// <see cref="NextHeuristicUnit"/> as a delegate, built once: passing the
        /// method group would allocate a new Func on every snap.
        /// </summary>
        private System.Func<float> _nextHeuristicUnit;

        private bool _heuristicRngReady;

        private int _releaseJitterEpisode = -1;

        private int _releaseJitterTicks;

        private Unity.Mathematics.Random HeuristicRng
        {
            get
            {
                if (!_heuristicRngReady)
                {
                    // Zero is not a legal xorshift state, so the slot is folded in
                    // with an odd multiplier and the whole thing is forced non-zero.
                    uint seed = Systems_EpisodeSeed.Value
                        + ((uint)(_formationSlotIndex + 1) * 2654435761u);

                    _heuristicRng = new Unity.Mathematics.Random(seed == 0u ? 1u : seed);
                    _heuristicRngReady = true;
                }

                return _heuristicRng;
            }
        }

        /// <summary>Draws once and writes the advanced state back.</summary>
        private float NextHeuristicUnit()
        {
            Unity.Mathematics.Random rng = HeuristicRng;
            float value = rng.NextFloat();
            _heuristicRng = rng;
            return value;
        }

        /// <summary>
        /// The pre-snap kick-or-go, from <see cref="Agent_PlayCaller.ChooseKick"/>.
        /// None means "go for it".
        /// </summary>
        /// <summary>
        /// The head coach of the side this body is on this snap (revision 19). A
        /// neutral one outside a game, where there are no teams.
        /// </summary>
        private Systems_TeamProfile Coach()
        {
            return _profiles == null || _roster == null
                ? default
                : _profiles.Of(_roster.TeamOf(_formationSlotIndex));
        }

        /// <summary>
        /// Aim length of a touch pass: the slowest release the arm has
        /// (Systems_BallSystem.ThrowSpeedFor), still pointing where the lead is.
        /// </summary>
        private const float TOUCH_PASS_AIM = 0.05f;

        /// <summary>A throw shorter than this cannot get high enough to clear anybody.</summary>
        private const float TOUCH_PASS_MIN_METRES = 18f;

        /// <summary>Metres either side of the throwing line a defender counts as in it.</summary>
        private const float LANE_HALF_WIDTH = 1.5f;

        /// <summary>
        /// A defender (not a lineman) standing in the middle of the throw — between a
        /// quarter and seven tenths of the way out, within LANE_HALF_WIDTH of the line.
        /// </summary>
        private bool IsDefenderInTheLane(Vector2 targetPosition)
        {
            Vector2 origin = Position;
            Vector2 line = targetPosition - origin;
            float length = line.magnitude;

            if (_registry == null || length < TOUCH_PASS_MIN_METRES)
            {
                return false;
            }

            Vector2 along = line / length;

            for (int slotIndex = 0; slotIndex < Systems_PlayerRegistry.CAPACITY; slotIndex++)
            {
                Systems_IPlayerHandle candidate = _registry.Get(slotIndex);

                if (candidate == null || candidate.Side == _side
                    || candidate.Role == Systems_PlayerRole.DefensiveLine)
                {
                    continue;
                }

                Vector2 offset = candidate.Position - origin;
                float distanceAlong = Vector2.Dot(offset, along);

                if (distanceAlong < 0.25f * length || distanceAlong > 0.7f * length)
                {
                    continue;
                }

                float across = Mathf.Abs((offset.x * along.y) - (offset.y * along.x));

                if (across <= LANE_HALF_WIDTH)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Metres beside the quarterback a play-action back fakes the mesh at.</summary>
        private const float PLAY_ACTION_MESH_METRES = 1.2f;

        /// <summary>
        /// Before the snap, once: the design for this snap's scripted call, from the
        /// playbook. Not on a kick, a fourth down still deciding whether to kick, a
        /// human's down, or a snap that already has one.
        /// </summary>
        private void TryCallDesign()
        {
            if (_play.Kind != Systems_PlayKind.Scrimmage
                || !_play.Design.IsNone
                || _play.CallIsLatched
                || _play.RunsOnly
                || (_humanControl != null && _humanControl.HumanOnOffense)
                || (_play.CanCallKick && ChooseKickCall() != Systems_PlayCall.None))
            {
                return;
            }

            Systems_PlayCall call = PlannedCall();

            // Passes only. A designed run sets every receiver to Block, where the
            // scripted run game has them clear the secondary out of the way, and
            // measured on the fixed seeds it lost yards on most carries.
            if (!call.IsPass())
            {
                return;
            }

            Systems_PlayDesign[] plays = Systems_Playbook.Plays;
            int matching = 0;

            for (int index = 0; index < plays.Length; index++)
            {
                matching += plays[index].Call == call ? 1 : 0;
            }

            if (matching == 0)
            {
                return;
            }

            _nextHeuristicUnit ??= NextHeuristicUnit;
            int pick = Mathf.Min(matching - 1, (int)(_nextHeuristicUnit() * matching));

            for (int index = 0; index < plays.Length; index++)
            {
                if (plays[index].Call != call)
                {
                    continue;
                }

                if (pick-- == 0)
                {
                    _play.SetDesign(plays[index]);
                    return;
                }
            }
        }

        private Systems_PlayCall ChooseKickCall()
        {
            float yardsToGoal = Systems_FieldModel.YardsToAttackingGoal(_play.LineOfScrimmageY);

            return Agent_PlayCaller.ChooseKick(
                _play.Down, _play.YardsToGo, yardsToGoal, IsInFieldGoalRange(), Coach());
        }

        /// <summary>
        /// This snap's scripted call, drawn on first asking and then held. It used
        /// to be redrawn every decision until the latch took whichever came up at
        /// DROPBACK_TICKS, so nothing before the latch could act on it.
        /// </summary>
        private Systems_PlayCall PlannedCall()
        {
            if (_plannedCallEpisode != _play.EpisodeIndex)
            {
                _plannedCallEpisode = _play.EpisodeIndex;
                _plannedCall = ChooseCall();
            }

            return _plannedCall;
        }

        private static bool IsRunCall(Systems_PlayCall call)
        {
            return call == Systems_PlayCall.HandoffFullback
                || call == Systems_PlayCall.HandoffHalfback
                || call == Systems_PlayCall.KeepQuarterback;
        }

        /// <summary>
        /// Delegates to <see cref="Agent_PlayCaller"/>, which owns the judgement.
        /// This method's whole job is turning agent state into the four numbers it
        /// takes, and handing over the seeded draw so the policy stays reproducible
        /// without owning an RNG of its own.
        /// </summary>
        private Systems_PlayCall ChooseCall()
        {
            float yardsToGoal = Systems_FieldModel.YardsToAttackingGoal(Position.y);

            _nextHeuristicUnit ??= NextHeuristicUnit;

            Systems_PlayCall call = Agent_PlayCaller.Choose(
                _play.Down,
                _play.YardsToGo,
                yardsToGoal,
                IsInFieldGoalRange(),
                _nextHeuristicUnit,
                Coach());

            // The deep shot is a call of its own since revision 14. Made here, on
            // the same plays IsDeepShotPlay always picked, so the scripted offense
            // throws deep exactly as often as it did when "deep" was something the
            // quarterback decided after calling Pass.
            // The run-fit drill offers no pass; the scripted caller hands off instead.
            if (_play.RunsOnly && call.IsPass())
            {
                return Systems_PlayCall.HandoffHalfback;
            }

            return call == Systems_PlayCall.Pass && IsDeepShotPlay()
                ? Systems_PlayCall.PassDeep
                : call;
        }

        /// <summary>
        /// Whether this play is one of the scripted deep shots.
        ///
        /// Driven off the episode index rather than a random draw: execution here is
        /// deterministic, so the same seed has to produce the same call every time.
        /// </summary>
        private bool IsDeepShotPlay()
        {
            return _play != null
                && Systems_SimConstants.DEEP_SHOT_EVERY_N_PLAYS > 0
                && (_play.EpisodeIndex % Systems_SimConstants.DEEP_SHOT_EVERY_N_PLAYS) == 0;
        }

        /// <summary>
        /// The best target at least DEEP_SHOT_MIN_YARDS past the line of scrimmage,
        /// or null if nobody is that deep with room to catch it.
        ///
        /// WHY THIS IS SEPARATE FROM MostOpenReceiver. That method ranks on
        /// separation alone, and separation is exactly what a deep receiver does not
        /// have — there is a safety over the top by design, while a back released
        /// into the flat has the whole field to himself. So the most open receiver
        /// was the shortest one on every single snap, the ball never travelled, and
        /// the defense never had to respect anything behind it.
        ///
        /// The depth gate is measured from the line of scrimmage, not from the
        /// quarterback, because the quarterback has retreated DROPBACK_DEPTH_YARDS by
        /// the time it throws — measuring from where it stands would count the seven
        /// yards of its own dropback as route depth and call a flat route deep.
        /// </summary>
        private Systems_IPlayerHandle DeepReceiver()
        {
            if (_registry == null || _play == null)
            {
                return null;
            }

            float depthGate = _play.LineOfScrimmageY
                + (Systems_SimConstants.DEEP_SHOT_MIN_YARDS * Systems_FieldModel.YARD);

            float roomGate = Systems_SimConstants.DEEP_SHOT_MIN_ROOM
                * Systems_SimConstants.DEEP_SHOT_MIN_ROOM;

            Systems_IPlayerHandle best = null;
            float bestRoom = -1f;

            for (int slotIndex = 0; slotIndex < Systems_PlayerRegistry.CAPACITY; slotIndex++)
            {
                Systems_IPlayerHandle candidate = _registry.Get(slotIndex);

                if (candidate == null
                    || candidate.Side != Systems_TeamSide.Offense
                    || candidate.Id == Id
                    || !candidate.Role.IsEligibleReceiver()
                    || candidate.Position.y < depthGate)
                {
                    continue;
                }

                float room = RoomSquared(candidate.Position);

                if (room < roomGate)
                {
                    continue;
                }

                if (room > bestRoom)
                {
                    bestRoom = room;
                    best = candidate;
                }
            }

            if (best == null)
            {
                return null;
            }

            return PickFromReads(bestRoom, best);
        }

        /// <summary>
        /// Chooses among the receivers who are comparably open, rather than always
        /// the single most open one.
        ///
        /// WHY NOT JUST TAKE THE BEST. MostOpenReceiver ranks by separation and the
        /// ranking is deterministic, so on a given play the same man came open by
        /// the same margin and got the ball every single time. Watching it, the
        /// offense looked like it was running one play on a loop. A quarterback does
        /// not solve a maximum either — he works a progression and throws to a man
        /// who is open, which on most snaps is more than one of them.
        ///
        /// ACCEPTABLE_READ_SHARE is applied to SQUARED separation, so 0.5 here is
        /// about 71% of the best actual separation. Anyone that open is a live read;
        /// anyone tighter than that is genuinely covered and stays out of it, which
        /// keeps this from degenerating into throwing at random.
        ///
        /// Reservoir sampling so the pick is uniform over the live reads in one pass
        /// and with no list to allocate — this runs on the decision-step path.
        /// </summary>
        private Systems_IPlayerHandle PickFromReads(
            float bestRoom, Systems_IPlayerHandle best)
        {
            float threshold = bestRoom * ACCEPTABLE_READ_SHARE;

            Systems_IPlayerHandle chosen = null;
            int seen = 0;

            for (int slotIndex = 0; slotIndex < Systems_PlayerRegistry.CAPACITY; slotIndex++)
            {
                Systems_IPlayerHandle candidate = _registry.Get(slotIndex);

                if (candidate == null
                    || candidate.Side != Systems_TeamSide.Offense
                    || candidate.Id == Id
                    || !candidate.Role.IsEligibleReceiver()
                    || candidate.Position.y <= Position.y)
                {
                    continue;
                }

                float room = RoomSquared(candidate.Position);

                if (room < threshold)
                {
                    continue;
                }

                seen++;

                if (NextHeuristicUnit() < 1f / seen)
                {
                    chosen = candidate;
                }
            }

            return chosen ?? best;
        }

        /// <summary>
        /// The receiver with the most room — furthest from its nearest defender,
        /// and downfield of the throw. Nothing clever, but it means a completion is
        /// a reward for the routes having spread rather than a coin flip.
        /// </summary>
        private Systems_IPlayerHandle MostOpenReceiver()
        {
            if (_registry == null)
            {
                return null;
            }

            Systems_IPlayerHandle best = null;
            float bestRoom = -1f;

            for (int slotIndex = 0; slotIndex < Systems_PlayerRegistry.CAPACITY; slotIndex++)
            {
                Systems_IPlayerHandle candidate = _registry.Get(slotIndex);

                if (candidate == null
                    || candidate.Side != Systems_TeamSide.Offense
                    || candidate.Id == Id
                    || !candidate.Role.IsEligibleReceiver()
                    || candidate.Position.y <= Position.y)
                {
                    continue;
                }

                float room = RoomSquared(candidate.Position);

                if (room > bestRoom)
                {
                    bestRoom = room;
                    best = candidate;
                }
            }

            return best;
        }

        // =====================================================================
        // Revision 14: the scripted special teams, returns, pitches and throwaways
        // =====================================================================

        /// <summary>
        /// A return-team blocker and the man he would block both have to be this
        /// close to the returner for the block to be on, metres.
        /// </summary>
        private const float RETURN_BLOCKING_RANGE_METRES = 8f;

        /// <summary>A loose ball this close is worth going for, metres.</summary>
        private const float LOOSE_BALL_CHASE_METRES = 15f;

        /// <summary>How far past the man in front a run blocker aims: through him, upfield.</summary>
        private const float RUN_BLOCK_DRIVE_METRES = 1.5f;

        /// <summary>How far out of his own end zone a quarterback holding for a run stands.</summary>
        private const float RUN_GOAL_LINE_CUSHION_METRES = 2.0f;

        /// <summary>A pitch in the air this close is worth going to meet, metres.</summary>
        private const float LATERAL_CHASE_METRES = 8f;

        /// <summary>A read with a defender this close is blanketed, metres.</summary>
        private const float COVERED_ROOM_METRES = 0.7f;

        /// <summary>
        /// Ticks before the throw window shuts at which a quarterback still holding
        /// the ball under pressure breaks out of the pocket.
        /// </summary>
        private const int THROWAWAY_LEAD_TICKS = 25;

        /// <summary>How far upfield a throwaway is aimed against how far sideways.</summary>
        private const float THROWAWAY_UPFIELD_SLOPE = 0.6f;

        /// <summary>A rusher this close is pressure, metres.</summary>
        private const float PRESSURE_METRES = 3.5f;

        /// <summary>
        /// Chance per decision that a carrier about to be tackled pitches it to a
        /// trailing team-mate. Small: a real game has a lateral every few games.
        /// </summary>
        private const float PITCH_CHANCE_PER_DECISION = 0.004f;

        /// <summary>A carrier with a defender this close is about to be tackled, metres.</summary>
        private const float ABOUT_TO_BE_TACKLED_METRES = 1.4f;

        /// <summary>Distance at which the option quarterback pitches to the back, metres.</summary>
        private const float OPTION_PITCH_METRES = 2.5f;

        /// <summary>
        /// The quarterback's x in the pocket — where he stands, unless the rush is on
        /// him late in the down, when he breaks out of the tackle box so that a
        /// throwaway is legal.
        /// </summary>
        private float PocketX(Vector2 position)
        {
            bool late = _play.Call.IsPass()
                && _play.PhysicsTick
                    >= Systems_SimConstants.THROW_WINDOW_TICKS - (3 * THROWAWAY_LEAD_TICKS);

            if (!late || !IsUnderPressure())
            {
                return position.x;
            }

            float side = position.x >= 0f ? 1f : -1f;
            return side * (Systems_SimConstants.TACKLE_BOX_HALF_WIDTH + 2f);
        }

        private bool IsUnderPressure()
        {
            Systems_IPlayerHandle rusher = NearestOpponent();

            return rusher != null
                && Vector2.Distance(rusher.Position, Position) < PRESSURE_METRES;
        }

        /// <summary>
        /// Squared distance from a point to the nearest defender: the room a
        /// receiver standing there has. Shared by every read the quarterback makes.
        /// </summary>
        private float RoomSquared(Vector2 at)
        {
            float room = float.MaxValue;

            for (int slotIndex = 0; slotIndex < Systems_PlayerRegistry.CAPACITY; slotIndex++)
            {
                Systems_IPlayerHandle defender = _registry.Get(slotIndex);

                if (defender == null || defender.Side != Systems_TeamSide.Defense)
                {
                    continue;
                }

                room = Mathf.Min(room, (defender.Position - at).sqrMagnitude);
            }

            return room;
        }

        /// <summary>Distance from this receiver to the nearest defender, metres.</summary>
        private float RoomOf(Systems_IPlayerHandle receiver)
        {
            if (_registry == null)
            {
                return float.MaxValue;
            }

            float nearestSquared = float.MaxValue;

            for (int slotIndex = 0; slotIndex < Systems_PlayerRegistry.CAPACITY; slotIndex++)
            {
                Systems_IPlayerHandle defender = _registry.Get(slotIndex);

                if (defender == null || defender.Side == receiver.Side)
                {
                    continue;
                }

                nearestSquared = Mathf.Min(
                    nearestSquared, (defender.Position - receiver.Position).sqrMagnitude);
            }

            return Mathf.Sqrt(nearestSquared);
        }

        /// <summary>
        /// THE OPTION. A quarterback keeping it pitches to the halfback trailing him
        /// once the edge defender commits — inside OPTION_PITCH_METRES.
        /// </summary>
        private void HeuristicOption(
            ActionSegment<float> continuousActions, ActionSegment<int> discreteActions)
        {
            if (!CanLateral())
            {
                return;
            }

            Systems_IPlayerHandle chaser = NearestOpponent();

            if (chaser == null
                || Vector2.Distance(chaser.Position, Position) > OPTION_PITCH_METRES)
            {
                return;
            }

            Systems_IPlayerHandle back = _registry.Get(Systems_Formation.HALFBACK_SLOT_INDEX);

            if (back == null || _ballSystem.ResolveLateralTarget(this, back.Position - Position) != back)
            {
                return;
            }

            Vector2 toBack = (back.Position - Position).normalized;

            discreteActions[1] = 1;
            continuousActions[2] = toBack.x;
            continuousActions[3] = toBack.y;
        }

        /// <summary>A carrier about to go down sometimes gets rid of it to a man behind him.</summary>
        private void HeuristicPitch(ActionSegment<int> discreteActions)
        {
            if (!CanLateral())
            {
                return;
            }

            Systems_IPlayerHandle chaser = NearestOpponent();

            if (chaser == null
                || Vector2.Distance(chaser.Position, Position) > ABOUT_TO_BE_TACKLED_METRES)
            {
                return;
            }

            if (NextHeuristicUnit() < PITCH_CHANCE_PER_DECISION)
            {
                discreteActions[LATERAL_BRANCH] = LATERAL_PITCH;
            }
        }

        /// <summary>
        /// A returner's blocker: between the nearest man chasing and the ball — but
        /// only a man already near the returner. Everybody else runs with the play
        /// and arrives too late to block anyone, which is what a return unit that
        /// was set up to cover a pass actually does. Blocking every pursuer on the
        /// field at once turned half the interceptions into touchdowns.
        /// </summary>
        private Vector2 ReturnBlockTarget(Vector2 position, Systems_IPlayerHandle returner)
        {
            Systems_IPlayerHandle chaser = NearestOpponent();

            bool inThePlay = chaser != null
                && Vector2.Distance(chaser.Position, returner.Position) < RETURN_BLOCKING_RANGE_METRES
                && Vector2.Distance(position, returner.Position) < RETURN_BLOCKING_RANGE_METRES;

            if (!inThePlay)
            {
                return returner.Position;
            }

            Vector2 toReturner = returner.Position - chaser.Position;

            if (toReturner.sqrMagnitude < 0.0001f)
            {
                return chaser.Position;
            }

            return chaser.Position
                + (toReturner.normalized * Systems_SimConstants.BLOCK_CUSHION);
        }

        /// <summary>
        /// The kicking game, scripted. Returns false to fall through to the ordinary
        /// jobs — a punt team's line blocks exactly as an offensive line does.
        ///
        /// BEFORE THE KICK: the kickoff units stand; on a punt the gunners release,
        /// the punter waits, the rushers go for him and the jammers take the gunners;
        /// on a placekick everybody blocks or rushes. IN THE AIR: the returner goes
        /// to where it will come down, his team-mates get in front of the cover men,
        /// and the cover team runs to the ball — all but the kicker, who stays back as
        /// the last man.
        /// </summary>
        private bool TrySpecialTeamsTarget(Vector2 position, out Vector2 target)
        {
            target = position;
            Systems_PlayKind kind = _play.Kind;

            if (!kind.IsKick() || _ball == null)
            {
                return false;
            }

            bool beforeTheKick = !_play.WasKicked
                && _ball.IsHeld
                && _ball.CarrierId == Systems_Formation.QUARTERBACK_SLOT_INDEX
                && _ball.PossessingSide == Systems_TeamSide.Offense;

            if (beforeTheKick)
            {
                return BeforeTheKick(position, kind, ref target);
            }

            if (!_ball.IsKicked)
            {
                return false;
            }

            if (kind.IsPlaceKick())
            {
                // Nothing to do but watch it.
                return true;
            }

            Vector2 landing = PredictKickLanding();

            if (_side == Systems_TeamSide.Defense)
            {
                if (IsTheReturner(landing))
                {
                    _settleRadius = 1.5f;
                    target = landing;
                    return true;
                }

                Systems_IPlayerHandle coverMan = NearestOpponent();

                if (coverMan == null)
                {
                    target = landing;
                    return true;
                }

                Vector2 toLanding = landing - coverMan.Position;

                target = toLanding.sqrMagnitude < 0.0001f
                    ? coverMan.Position
                    : coverMan.Position + (toLanding.normalized * Systems_SimConstants.BLOCK_CUSHION);

                return true;
            }

            if (_hasQuarterbackActions)
            {
                // The kicker is the last man back.
                target = new Vector2(
                    landing.x * 0.3f,
                    Mathf.Min(landing.y - 15f, _play.LineOfScrimmageY + 20f));

                _settleRadius = ZONE_SETTLE_RADIUS;
                return true;
            }

            target = landing;
            return true;
        }

        private bool BeforeTheKick(Vector2 position, Systems_PlayKind kind, ref Vector2 target)
        {
            if (_side == Systems_TeamSide.Offense)
            {
                if (kind == Systems_PlayKind.Kickoff || _hasQuarterbackActions)
                {
                    target = position;
                    return true;
                }

                // The gunners are off at the snap.
                if (kind == Systems_PlayKind.Punt && _role == Systems_PlayerRole.WideReceiver)
                {
                    target = new Vector2(position.x, Systems_FieldModel.ATTACKING_GOAL_LINE_Y);
                    return true;
                }

                // Everybody else blocks, exactly as a line does.
                return false;
            }

            if (kind == Systems_PlayKind.Kickoff || _role == Systems_PlayerRole.Safety)
            {
                _settleRadius = ZONE_SETTLE_RADIUS;
                target = position;
                return true;
            }

            if (kind == Systems_PlayKind.Punt && _role == Systems_PlayerRole.Cornerback)
            {
                Systems_IPlayerHandle gunner = NearestOpponentOfRole(Systems_PlayerRole.WideReceiver);

                if (gunner != null)
                {
                    target = InterceptOf(gunner);
                    return true;
                }
            }

            Systems_IPlayerHandle kicker = _registry == null
                ? null
                : _registry.Get(Systems_Formation.QUARTERBACK_SLOT_INDEX);

            target = kicker == null ? position : InterceptOf(kicker);
            return true;
        }

        /// <summary>
        /// Where the kick in the air will come down: the projectile solved for the
        /// tick its height reaches the turf.
        /// </summary>
        private Vector2 PredictKickLanding()
        {
            float vertical = _ball.VerticalVelocity;
            float height = Mathf.Max(0f, _ball.Height);
            float gravity = Systems_SimConstants.KICK_GRAVITY;

            float seconds = (vertical + Mathf.Sqrt((vertical * vertical) + (2f * gravity * height)))
                / gravity;

            Vector2 landing = _ball.Position + (_ball.Velocity * seconds);

            return Systems_FieldModel.ClampToField(landing);
        }

        /// <summary>The safety nearer to where the kick is coming down fields it; the other blocks.</summary>
        private bool IsTheReturner(Vector2 landing)
        {
            if (_role != Systems_PlayerRole.Safety || _registry == null)
            {
                return false;
            }

            int otherSlot = _formationSlotIndex == Systems_FormationBook.FREE_SAFETY_SLOT_INDEX
                ? Systems_FormationBook.STRONG_SAFETY_SLOT_INDEX
                : Systems_FormationBook.FREE_SAFETY_SLOT_INDEX;

            Systems_IPlayerHandle other = _registry.Get(otherSlot);

            return other == null
                || (Position - landing).sqrMagnitude <= (other.Position - landing).sqrMagnitude;
        }

        private Systems_IPlayerHandle NearestOpponentOfRole(Systems_PlayerRole role)
        {
            if (_registry == null)
            {
                return null;
            }

            Systems_IPlayerHandle best = null;
            float bestSquared = float.MaxValue;

            for (int slotIndex = 0; slotIndex < Systems_PlayerRegistry.CAPACITY; slotIndex++)
            {
                Systems_IPlayerHandle candidate = _registry.Get(slotIndex);

                if (candidate == null || candidate.Side == _side || candidate.Role != role)
                {
                    continue;
                }

                float squared = (candidate.Position - Position).sqrMagnitude;

                if (squared < bestSquared)
                {
                    bestSquared = squared;
                    best = candidate;
                }
            }

            return best;
        }
    }
}
