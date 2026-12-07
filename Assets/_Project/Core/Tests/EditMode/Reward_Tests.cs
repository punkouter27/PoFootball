using NUnit.Framework;
using PoFootball.Models;
using PoFootball.Rewards;
using PoFootball.Sensors;
using UnityEngine;

namespace PoFootball.Tests
{
    public sealed class Reward_Tests
    {
        /// <summary>
        /// Self-play ELO rates offense against defense. If any outcome paid both
        /// sides positively the two policies could collude into a shared local
        /// optimum instead of competing, and the ELO curves would stop meaning
        /// anything.
        /// </summary>
        private void TerminalReward_IsZeroSumForEveryOutcome()
        {
            float[] yardages = { -20f, -1f, 0f, 1f, 45f };
            bool[] completions = { false, true };

            foreach (Systems_PlayOutcome outcome in
                     System.Enum.GetValues(typeof(Systems_PlayOutcome)))
            {
                foreach (float netYards in yardages)
                {
                    foreach (bool completed in completions)
                    {
                        float offense = Reward_Terminal.For(
                            Systems_TeamSide.Offense, outcome, netYards, completed);
                        float defense = Reward_Terminal.For(
                            Systems_TeamSide.Defense, outcome, netYards, completed);

                        // The one deliberate exception, a charge to the defense alone
                        // (Reward_Terminal.StallCharge): taken out, the split is zero-sum.
                        Assert.That(
                            offense + defense + Reward_Terminal.StallCharge(outcome), Is.EqualTo(0f).Within(1e-5f),
                            $"{outcome} at {netYards} yards (completed {completed}) "
                            + $"pays {offense} / {defense}");
                    }
                }
            }
        }

        private void Touchdown_IsTheBestOutcomeForTheOffense()
        {
            float touchdown = Reward_Terminal.For(Systems_TeamSide.Offense, Systems_PlayOutcome.Touchdown, 40f, false);
            float tackle = Reward_Terminal.For(Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, 4f, false);
            float timeout = Reward_Terminal.For(Systems_TeamSide.Offense, Systems_PlayOutcome.TimeExpired, 4f, false);

            Assert.That(touchdown, Is.GreaterThan(tackle));
            Assert.That(touchdown, Is.GreaterThan(timeout));
            Assert.That(touchdown, Is.GreaterThan(0f));
        }

        private void TackleBehindTheLine_HurtsTheOffenseMoreThanATackleAfterAGain()
        {
            float forLoss = Reward_Terminal.For(Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, -3f, false);
            float afterGain = Reward_Terminal.For(Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, 6f, false);

            Assert.That(forLoss, Is.LessThan(afterGain));
        }

        /// <summary>
        /// Holding the ball until the tick cap was the cheaper way to lose a down
        /// through football_base13 — half a tackle — and a quarter of all plays
        /// ended there. The time cost is not counted here, so equality is enough:
        /// it only ever makes the stall worse.
        /// </summary>
        private void RunningOutTheClock_IsNoCheaperThanBeingTackled()
        {
            float timeout = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.TimeExpired, 4f, false);
            float tackle = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, 4f, false);

            Assert.That(timeout, Is.LessThanOrEqualTo(tackle));
        }

        private void ReachingTheLineToGain_PaysOnATackle()
        {
            float converted = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, 11f, false, true);
            float stopped = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, 11f, false, false);

            Assert.That(
                converted - stopped,
                Is.EqualTo(Systems_SimConstants.FIRST_DOWN_REWARD).Within(1e-6f));
        }

        /// <summary>
        /// Zero-sum: a stall priced below a tackle for the offense is priced above
        /// one for the defense, and football_base20's defenders shadowed carriers
        /// past the sticks without tackling them. So the offense is paid exactly a
        /// tackle, on every spot, with and without the first down — and the defense
        /// a tackle LESS the stall charge, because with the time cost on the offense
        /// alone, equality left the defense indifferent and football_base32 stalled.
        /// </summary>
        private void RunningOutTheClock_IsATackleForTheOffenseAndWorseForTheDefense()
        {
            foreach (float netYards in new[] { -3f, 4f, 11f })
            {
                foreach (bool reachedLine in new[] { false, true })
                {
                    Assert.That(
                        Reward_Terminal.For(Systems_TeamSide.Offense, Systems_PlayOutcome.TimeExpired, netYards, false, reachedLine),
                        Is.EqualTo(Reward_Terminal.For(Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, netYards, false, reachedLine))
                            .Within(1e-6f),
                        $"Offense {netYards} yards, line reached {reachedLine}");

                    float defenseStall = Reward_Terminal.For(
                        Systems_TeamSide.Defense, Systems_PlayOutcome.TimeExpired, netYards, false, reachedLine);
                    float defenseTackle = Reward_Terminal.For(
                        Systems_TeamSide.Defense, Systems_PlayOutcome.Tackle, netYards, false, reachedLine);

                    Assert.That(
                        defenseTackle - defenseStall,
                        Is.EqualTo(Systems_SimConstants.STALL_DEFENSE_CHARGE).Within(1e-6f),
                        $"Defense {netYards} yards, line reached {reachedLine}");
                }
            }
        }

        /// <summary>
        /// The stall charge must make the defense prefer the stop without making a
        /// stall worse for it than giving up a first down on the same play.
        /// </summary>
        private void StallCharge_IsPositiveAndBelowAFirstDown()
        {
            Assert.That(Systems_SimConstants.STALL_DEFENSE_CHARGE, Is.GreaterThan(0f));
            Assert.That(Systems_SimConstants.STALL_DEFENSE_CHARGE, Is.LessThan(Systems_SimConstants.FIRST_DOWN_REWARD));
            Assert.That(Reward_Terminal.StallCharge(Systems_PlayOutcome.Tackle), Is.EqualTo(0f));
        }

        /// <summary>
        /// The best ordinary play — a completion past the sticks — must still be
        /// worth less than scoring, or a drive has no reason to finish.
        /// </summary>
        private void ACompletionForAFirstDown_IsStillWorthLessThanATouchdown()
        {
            float bestStop = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, 30f, true, true);
            float touchdown = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Touchdown, 30f, true, true);

            Assert.That(touchdown, Is.GreaterThan(bestStop));
        }

        /// <summary>
        /// The floor under COMPLETION_REWARD. Below it the offense is paid more for
        /// throwing the ball into the ground than for a short catch.
        /// </summary>
        private void AShortCompletionThatIsTackled_BeatsAnIncompletion()
        {
            float completedForNothing = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, 0f, true);
            float incompletion = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Incompletion, 0f, false);

            Assert.That(completedForNothing, Is.GreaterThan(incompletion));
        }

        private void NoOutcome_PaysNothing()
        {
            Assert.That(
                Reward_Terminal.For(Systems_TeamSide.Offense, Systems_PlayOutcome.None, 10f, false),
                Is.EqualTo(0f));
        }

        private void ForwardProgress_PaysTheOffenseAndCostsTheDefense()
        {
            float offense = Reward_Progress.PerTick(Systems_TeamSide.Offense, 1f);
            float defense = Reward_Progress.PerTick(Systems_TeamSide.Defense, 1f);

            Assert.That(offense, Is.GreaterThan(0f));
            Assert.That(defense, Is.LessThan(0f));
        }

        /// <summary>
        /// The anti-stalling guarantee: with the ball going nowhere the offense
        /// must still be losing something, or doing nothing becomes free.
        /// </summary>
        private void StandingStill_CostsTheOffense()
        {
            float offense = Reward_Progress.PerTick(Systems_TeamSide.Offense, 0f);

            Assert.That(offense, Is.LessThan(0f));
        }

        private void StandingStill_IsNeutralForTheDefense()
        {
            Assert.That(
                Reward_Progress.PerTick(Systems_TeamSide.Defense, 0f),
                Is.EqualTo(0f).Within(1e-6f));
        }

        private void LosingGround_PaysTheDefense()
        {
            Assert.That(
                Reward_Progress.PerTick(Systems_TeamSide.Defense, -2f),
                Is.GreaterThan(0f));
        }

        private void DenseRewardOverAWholePlay_DoesNotDwarfTheTerminalReward()
        {
            // A tackle after a typical gain should still be a meaningful share of
            // the play's total signal. If dense yardage overwhelms it, the policy
            // optimises yards and stops caring how the play ends — which is what
            // run football_base01 did.
            const float typicalGainYards = 6f;

            float dense = typicalGainYards * Systems_SimConstants.YARD_REWARD_SCALE;
            float terminal =
                Mathf_Abs(Reward_Terminal.For(Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, typicalGainYards, false));

            Assert.That(
                terminal, Is.GreaterThan(dense),
                $"dense {dense} outweighs terminal {terminal} on a routine play");
        }

        /// <summary>
        /// The test above, at the gain that actually broke football_base05.
        ///
        /// It only ever checked a SIX yard carry, where 0.05/yd came to 0.30
        /// against a 0.50 tackle and passed comfortably. The inversion lived in the
        /// tail: at fifty yards the same scale paid 2.50, and a hundred-yard drive
        /// paid 5.00 against a TOUCHDOWN_REWARD of 1.0 — so the longest possible
        /// run was worth five times the score it produced, and the policy duly
        /// optimised yards and ignored the end zone. The offense's mean reward at
        /// 7.5M steps was +0.702 and its yardage term alone was +0.675.
        ///
        /// A regression guard that only samples the typical case cannot see a
        /// problem that only exists in the tail.
        /// </summary>
        private void ScoringAlwaysOutweighsTheGroundCoveredToReachIt()
        {
            // The longest drive the field allows.
            const float fullFieldYards = 100f;

            float dense = fullFieldYards * Systems_SimConstants.YARD_REWARD_SCALE;

            Assert.That(
                Systems_SimConstants.TOUCHDOWN_REWARD,
                Is.GreaterThanOrEqualTo(dense),
                $"a {fullFieldYards} yd drive pays {dense} in dense yardage against a "
                + $"touchdown worth {Systems_SimConstants.TOUCHDOWN_REWARD}; yardage "
                + "dominates scoring and the policy will farm it");
        }

        // --- Play-call diversity ---------------------------------------------

        private void CallRepetition_IsFreeAtAnEvenSplit()
        {
            Assert.That(Reward_Call.Repetition(Reward_Call.EVEN_SHARE), Is.Zero);
            Assert.That(Reward_Call.Repetition(0f), Is.Zero);
        }

        private void CallRepetition_CostsMoreTheMoreOneCallIsRepeated()
        {
            float half = Reward_Call.Repetition(0.5f);
            float collapsed = Reward_Call.Repetition(0.99f);

            Assert.That(half, Is.LessThan(0f), "an over-used call should cost something");
            Assert.That(
                collapsed, Is.LessThan(half),
                "near-total collapse should cost more than a mere preference");
        }

        /// <summary>
        /// The penalty has to be worth more than the play it is discouraging, or it
        /// is decoration. Priced against a routine gain under the corrected yardage
        /// scale — not against a breakaway, which the policy should still chase.
        /// </summary>
        private void CallRepetition_AtCollapseOutweighsARoutineGain()
        {
            const float routineGainYards = 6f;

            float routine = routineGainYards * Systems_SimConstants.YARD_REWARD_SCALE;
            float collapsed = Mathf_Abs(Reward_Call.Repetition(0.99f));

            Assert.That(
                collapsed, Is.GreaterThan(routine),
                $"collapse costs {collapsed} but a routine carry pays {routine}; the "
                + "quarterback can pay the penalty out of petty cash");
        }

        private void CallShare_IgnoresNoneAndReportsTheRest()
        {
            int[] counts = new int[Sensor_FootballState.PLAY_CALL_BRANCH_SIZE];
            counts[(int)Systems_PlayCall.None] = 50;
            counts[(int)Systems_PlayCall.HandoffHalfback] = 3;
            counts[(int)Systems_PlayCall.Pass] = 1;

            // 3 of the 4 real calls, not 3 of 54.
            Assert.That(
                Reward_Call.ShareOf(counts, Systems_PlayCall.HandoffHalfback),
                Is.EqualTo(0.75f).Within(1e-5f));
        }

        private void CallShare_IsZeroBeforeAnythingHasBeenCalled()
        {
            int[] counts = new int[Sensor_FootballState.PLAY_CALL_BRANCH_SIZE];

            Assert.That(
                Reward_Call.ShareOf(counts, Systems_PlayCall.Pass), Is.Zero,
                "the first call of a run must not be penalised");
        }

        // --- Passing economics, priced -----------------------------------------

        /// <summary>
        /// Throwing has to be worth doing at a completion rate the policy can
        /// actually reach early on.
        ///
        /// football_base05 threw at 27-44% and needed 39% just to break even, so
        /// passing was EV-negative against a handoff that reliably paid its
        /// yardage. Call/Pass reached 0.000 and stayed there — the second run in a
        /// row to abandon the passing game outright, for a different reason than
        /// base03 did.
        /// </summary>
        private void Passing_IsWorthAttemptingAtAReachableCompletionRate()
        {
            const float completionRate = 0.35f;
            const float interceptionRate = 0.15f;
            float incompletionRate = 1f - completionRate - interceptionRate;

            float expected =
                (completionRate * Systems_SimConstants.COMPLETION_REWARD)
                + (incompletionRate * -Systems_SimConstants.INCOMPLETION_PENALTY)
                + (interceptionRate * -Systems_SimConstants.INTERCEPTION_REWARD);

            Assert.That(
                expected, Is.GreaterThan(0f),
                $"a pass completing {completionRate:P0} of the time has expected value "
                + $"{expected}; the quarterback is correct to never throw");
        }

        // --- Passing economics -----------------------------------------------

        /// <summary>
        /// The reason football_base03 never threw a single pass in 2.4M steps.
        ///
        /// COMPLETION_REWARD was declared and read by nothing — Reward_Terminal had
        /// no completion branch at all — while INCOMPLETION_PENALTY was live and
        /// LARGER than it. Every pass outcome the reward could see was a bad one,
        /// so throwing was strictly dominated before aim could possibly have been
        /// learned and Call/Pass sat at 0.000 for the whole run.
        /// </summary>
        private void CompletingAPass_PaysTheOffense()
        {
            float completed = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, 8f, true);
            float notCompleted = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, 8f, false);

            Assert.That(
                completed, Is.GreaterThan(notCompleted),
                "a completed pass pays the offense nothing over an identical run");
        }

        private void CompletionIsWorthMoreThanAnIncompletionCosts()
        {
            Assert.That(
                Systems_SimConstants.COMPLETION_REWARD,
                Is.GreaterThan(Systems_SimConstants.INCOMPLETION_PENALTY),
                "an untrained throw is negative expected value, so the policy learns "
                + "never to throw long before it could learn to throw accurately");
        }

        private void AnIncompletion_CostsNoMoreThanBeingTackledForNoGain()
        {
            float incompletion = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Incompletion, 0f, false);
            float tackled = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, 0f, false);

            Assert.That(
                incompletion, Is.GreaterThanOrEqualTo(tackled),
                "throwing the ball away is punished harder than being dropped for no gain");
        }

        /// <summary>
        /// A safety is the floor of the reward function, and an interception is the
        /// worst thing that can happen short of one.
        ///
        /// This test used to say an interception was the worst outcome outright, and
        /// it was right until a safety became a distinct outcome. It is not a
        /// close call: an interception costs the ball, while a safety costs the ball
        /// AND two points, so anything that ranked them equal was mispricing the
        /// difference between losing possession and being scored on.
        /// </summary>
        private void ASafety_IsTheWorstOutcomeForTheOffense()
        {
            float safety = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Safety, 12f, false);

            foreach (Systems_PlayOutcome outcome in
                     System.Enum.GetValues(typeof(Systems_PlayOutcome)))
            {
                if (outcome == Systems_PlayOutcome.Safety)
                {
                    continue;
                }

                Assert.That(
                    safety,
                    Is.LessThanOrEqualTo(
                        Reward_Terminal.For(Systems_TeamSide.Offense, outcome, 12f, false)),
                    $"{outcome} is worse for the offense than conceding a safety");
            }
        }

        private void AnInterception_IsTheWorstOutcomeShortOfASafety()
        {
            float interception = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Interception, 12f, false);

            foreach (Systems_PlayOutcome outcome in
                     System.Enum.GetValues(typeof(Systems_PlayOutcome)))
            {
                if (outcome == Systems_PlayOutcome.Interception
                    || outcome == Systems_PlayOutcome.Safety)
                {
                    continue;
                }

                Assert.That(
                    interception,
                    Is.LessThanOrEqualTo(
                        Reward_Terminal.For(Systems_TeamSide.Offense, outcome, 12f, false)),
                    $"{outcome} is worse for the offense than a turnover");
            }
        }

        /// <summary>
        /// Punting has to be cheap. It is the correct call on most fourth downs, and
        /// a reward function that prices it like a turnover teaches the offense to
        /// avoid the right decision — which is how you end up with a policy going for
        /// it on 4th and 12 from its own 15.
        /// </summary>
        private void Punting_CostsFarLessThanTurningTheBallOver()
        {
            float punt = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Punt, 0f, false);
            float interception = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Interception, 0f, false);
            float tackledShort = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Tackle, -1f, false);

            Assert.That(punt, Is.GreaterThan(interception));
            Assert.That(
                punt, Is.GreaterThan(tackledShort),
                "punting must beat being dropped short of the sticks");
            Assert.That(punt, Is.LessThan(0f), "a punt is still a drive that failed");
        }

        /// <summary>
        /// Three points must stay clearly worth less than seven, or a policy learns
        /// to stop driving at the twenty and take the kick every time.
        /// </summary>
        private void AFieldGoal_PaysWellBelowATouchdown()
        {
            float fieldGoal = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.FieldGoalGood, 0f, false);
            float touchdown = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Touchdown, 0f, false);
            float missed = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.FieldGoalMissed, 0f, false);
            float punt = Reward_Terminal.For(
                Systems_TeamSide.Offense, Systems_PlayOutcome.Punt, 0f, false);

            Assert.That(fieldGoal, Is.GreaterThan(0f));
            Assert.That(fieldGoal, Is.LessThan(touchdown * 0.6f));
            Assert.That(
                missed, Is.LessThan(punt),
                "missing gives the ball up seven yards behind the line; punting does not");
        }

        // --- Role-shaped terms -------------------------------------------------

        /// <summary>
        /// These must stay an order of magnitude below the terminal rewards. A
        /// shaped term worth more than a touchdown is one the policy will farm
        /// instead of playing the game.
        /// </summary>
        private void RoleShapedTerms_CannotOutweighTheTerminalRewardOverAWholePlay()
        {
            float ticks = Systems_PlayModel.MAX_PHYSICS_TICKS;

            float maxBlock = ticks * Systems_SimConstants.BLOCK_REWARD_PER_TICK;
            float maxSeparation = ticks * Systems_SimConstants.SEPARATION_REWARD_PER_TICK;

            // A quarter of a touchdown is the ceiling: these shape which behaviour
            // is explored, they do not decide who wins the play.
            float ceiling = Systems_SimConstants.TOUCHDOWN_REWARD * 0.25f;

            Assert.That(maxBlock, Is.LessThan(ceiling));
            Assert.That(maxSeparation, Is.LessThan(ceiling));
        }

        /// <summary>
        /// No shaped term may pay more per tick than the offense's time cost, or
        /// the player earning it is paid to make the play last. The block term did
        /// exactly that at 0.00025 against a 0.0002 time cost.
        /// </summary>
        private void NoShapedOffensiveTerm_OutpaysTheTimeCost()
        {
            float timeCostPerTick =
                -Systems_SimConstants.TIME_COST_PER_DECISION / Systems_SimConstants.DECISION_PERIOD;

            Assert.That(
                Systems_SimConstants.BLOCK_REWARD_PER_TICK,
                Is.LessThanOrEqualTo(timeCostPerTick + 1e-9f));
            Assert.That(
                Systems_SimConstants.SEPARATION_REWARD_PER_TICK,
                Is.LessThanOrEqualTo(timeCostPerTick + 1e-9f));
        }

        /// <summary>
        /// The ball's flight is not progress. Paying on it made an incomplete
        /// forty-yard heave worth +0.30 to the offense — more than any run that
        /// ended in a tackle short of forty yards.
        /// </summary>
        private void APassInTheAir_IsNotPaidAsProgress()
        {
            Assert.That(Reward_Progress.CountsAsProgress(Systems_BallState.InFlight), Is.False);
            Assert.That(Reward_Progress.CountsAsProgress(Systems_BallState.Held), Is.True);
        }

        /// <summary>
        /// The dropback is not charged by the yard (football_base26: the
        /// quarterback learned to run from the snap and never threw). Past the
        /// line, after a throw, after the window or after a turnover it is
        /// ordinary progress again.
        /// </summary>
        private void TheDropback_IsNotChargedTickByTick()
        {
            const float line = 30f;
            int inWindow = Systems_SimConstants.THROW_WINDOW_TICKS;

            Assert.That(Reward_Progress.HoldsBaselineInBackfield(true, false, false, inWindow, line - 6f, line), Is.True);
            Assert.That(Reward_Progress.HoldsBaselineInBackfield(true, false, false, inWindow, line + 1f, line), Is.False);
            Assert.That(Reward_Progress.HoldsBaselineInBackfield(true, false, true, inWindow, line - 6f, line), Is.False);
            Assert.That(Reward_Progress.HoldsBaselineInBackfield(true, false, false, inWindow + 1, line - 6f, line), Is.False);
            Assert.That(Reward_Progress.HoldsBaselineInBackfield(true, true, false, inWindow, line - 6f, line), Is.False);
            Assert.That(Reward_Progress.HoldsBaselineInBackfield(false, false, false, inWindow, line - 6f, line), Is.False);
        }

        private void Block_PaysOnlyWhenTheBlockerIsBetweenTheRusherAndTheBall()
        {
            Vector2 rusher = new Vector2(0f, 0f);
            Vector2 ball = new Vector2(0f, -4f);

            // Squarely on the rusher's path to the ball.
            float shielding = Reward_Role.Block(new Vector2(0f, -1.5f), rusher, ball);

            // The same distance away, but the rusher is already past.
            float beaten = Reward_Role.Block(new Vector2(0f, 1.5f), rusher, ball);

            Assert.That(shielding, Is.GreaterThan(0f));
            Assert.That(beaten, Is.EqualTo(0f));
        }

        private void Block_PaysNothingBeyondEngageRange()
        {
            Vector2 rusher = Vector2.zero;
            Vector2 ball = new Vector2(0f, -10f);
            float beyond = Systems_SimConstants.BLOCK_ENGAGE_RANGE + 0.5f;

            Assert.That(
                Reward_Role.Block(new Vector2(0f, -beyond), rusher, ball),
                Is.EqualTo(0f));
        }

        /// <summary>
        /// Separation saturates so a receiver cannot farm it by running to an empty
        /// corner of the field and standing there.
        /// </summary>
        private void Separation_SaturatesBeyondItsRange()
        {
            float atRange = Reward_Role.Separation(
                Systems_SimConstants.SEPARATION_SATURATION_RANGE);
            float wellBeyond = Reward_Role.Separation(
                Systems_SimConstants.SEPARATION_SATURATION_RANGE * 5f);

            Assert.That(wellBeyond, Is.EqualTo(atRange).Within(1e-6f));
            Assert.That(Reward_Role.Separation(0f), Is.EqualTo(0f));
        }

        /// <summary>
        /// The negative half is the half that matters: a purely positive pursuit
        /// term is satisfied by a defender who stands still and waits.
        /// </summary>
        private void Pursuit_PaysForClosingAndCostsForRetreating()
        {
            Assert.That(Reward_Role.Pursuit(1f), Is.GreaterThan(0f));
            Assert.That(Reward_Role.Pursuit(-1f), Is.LessThan(0f));
            Assert.That(Reward_Role.Pursuit(0f), Is.EqualTo(0f));
        }

        // --- The defense's intercept shaping (football_base24) -----------------

        /// <summary>Running straight at each other at 5 m/s each from 20 m: 2 s.</summary>
        private void InterceptSeconds_HeadOn_IsDistanceOverClosingSpeed()
        {
            float seconds = Reward_Role.InterceptSeconds(
                Vector2.zero, 5f, new Vector2(0f, 20f), new Vector2(0f, -5f));

            Assert.That(seconds, Is.EqualTo(2f).Within(1e-4f));
        }

        /// <summary>A 6 m/s defender behind a 4 m/s carrier 10 m ahead: 5 s.</summary>
        private void InterceptSeconds_ChaseFromBehind_IsGapOverSpeedDifference()
        {
            float seconds = Reward_Role.InterceptSeconds(
                Vector2.zero, 6f, new Vector2(0f, 10f), new Vector2(0f, 4f));

            Assert.That(seconds, Is.EqualTo(5f).Within(1e-4f));
        }

        /// <summary>
        /// A faster carrier running away can never be met — and an equal-speed one
        /// running away cannot either, which is the case the linear branch exists for.
        /// </summary>
        private void InterceptSeconds_ARunnerPullingAway_IsOutOfReach()
        {
            Assert.That(
                float.IsPositiveInfinity(Reward_Role.InterceptSeconds(
                    Vector2.zero, 6f, new Vector2(0f, 10f), new Vector2(0f, 8f))),
                Is.True);
            Assert.That(
                float.IsPositiveInfinity(Reward_Role.InterceptSeconds(
                    Vector2.zero, 6f, new Vector2(0f, 10f), new Vector2(0f, 6f))),
                Is.True);
            Assert.That(
                Reward_Role.InterceptPotential(float.PositiveInfinity), Is.EqualTo(0f));
        }

        /// <summary>
        /// A crossing carrier: the solution is a real meeting point (the defender
        /// covers exactly s t to reach where the carrier is at t), and it is sooner
        /// than chasing the carrier's current spot would suggest is possible at all.
        /// </summary>
        private void InterceptSeconds_ACrossingCarrier_MeetsAtTheSolvedPoint()
        {
            Vector2 carrier = new Vector2(-10f, 10f);
            Vector2 velocity = new Vector2(7f, 0f);
            float speed = 7f;

            float seconds = Reward_Role.InterceptSeconds(Vector2.zero, speed, carrier, velocity);

            Assert.That(float.IsPositiveInfinity(seconds), Is.False);

            Vector2 meeting = carrier + (velocity * seconds);
            Assert.That(meeting.magnitude, Is.EqualTo(speed * seconds).Within(1e-3f));
        }

        /// <summary>
        /// The angle is what pays: a defender who cuts toward the meeting point
        /// earns positive shaping, one who runs away from it earns negative, and
        /// one who stays out of reach earns exactly nothing — no drip for standing
        /// off, the habit base22's defense had.
        /// </summary>
        private void InterceptShaping_PaysTheCutCostsTheRetreatAndIgnoresTheDistant()
        {
            Vector2 carrier = new Vector2(0f, 20f);
            Vector2 velocity = new Vector2(0f, -4f);
            float speed = 8f;

            float before = Reward_Role.InterceptPotential(
                Reward_Role.InterceptSeconds(Vector2.zero, speed, carrier, velocity));

            // One tick later the carrier has moved on; the defender either closed
            // or backed off.
            Vector2 carrierNext = carrier + (velocity * 0.02f);
            float closed = Reward_Role.InterceptPotential(Reward_Role.InterceptSeconds(
                new Vector2(0f, speed * 0.02f), speed, carrierNext, velocity));
            float retreated = Reward_Role.InterceptPotential(Reward_Role.InterceptSeconds(
                new Vector2(0f, -speed * 0.02f), speed, carrierNext, velocity));

            Assert.That(Reward_Role.InterceptShaping(before, closed), Is.GreaterThan(0f));
            Assert.That(Reward_Role.InterceptShaping(before, retreated), Is.LessThan(0f));
            Assert.That(Reward_Role.InterceptShaping(0f, 0f), Is.EqualTo(0f));
        }

        /// <summary>
        /// The potential is bounded, so a whole play's intercept shaping is too:
        /// under a quarter of a touchdown and well under a tackle, like every other
        /// shaped term (see RoleShapedTerms_CannotOutweighTheTerminalRewardOverAWholePlay).
        /// </summary>
        private void InterceptPotential_IsBoundedWellBelowATackle()
        {
            float onTheBall = Reward_Role.InterceptPotential(0f);

            Assert.That(onTheBall, Is.GreaterThan(0f));
            Assert.That(onTheBall, Is.LessThan(Systems_SimConstants.TOUCHDOWN_REWARD * 0.25f));
            Assert.That(onTheBall, Is.LessThan(Systems_SimConstants.TACKLE_REWARD * 0.25f));
            Assert.That(
                Reward_Role.InterceptPotential(Reward_Role.INTERCEPT_HORIZON_SECONDS + 1f),
                Is.EqualTo(0f));
        }

        private void RoleClassification_DoesNotOverlap()
        {
            foreach (Systems_PlayerRole role in System.Enum.GetValues(typeof(Systems_PlayerRole)))
            {
                Assert.That(
                    Reward_Role.IsBlocker(role) && Reward_Role.IsReceiver(role),
                    Is.False,
                    $"{role} would earn both the blocking and the separation term");
            }
        }

        private static float Mathf_Abs(float value)
        {
            return value < 0f ? -value : value;
        }
        // --- Revision 14 -------------------------------------------------------

        private static Systems_PlayResult Result(
            Systems_PlayOutcome outcome,
            Systems_PlayKind kind,
            Systems_TeamSide side,
            float returnYards = 0f,
            int offenseFouls = 0,
            int defenseFouls = 0,
            float receivingYardLine = 35f,
            float kickNetYards = 40f)
        {
            return new Systems_PlayResult(
                outcome, kind, 0f, false, false, side, returnYards,
                offenseFouls, 0, defenseFouls, 0, receivingYardLine, kickNetYards);
        }

        private void APickSix_CostsTheOffenseMoreThanATouchdownPays()
        {
            float pickSix = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Touchdown, Systems_PlayKind.Scrimmage, Systems_TeamSide.Defense));

            float touchdown = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Touchdown, Systems_PlayKind.Scrimmage, Systems_TeamSide.Offense));

            Assert.That(-pickSix, Is.GreaterThan(touchdown));
        }

        private void AReturnedInterception_CostsMoreThanOneDownedOnTheSpot()
        {
            float returned = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Interception, Systems_PlayKind.Scrimmage,
                    Systems_TeamSide.Defense, returnYards: 30f));

            float downed = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Interception, Systems_PlayKind.Scrimmage,
                    Systems_TeamSide.Defense));

            Assert.That(returned, Is.LessThan(downed));
        }

        private void AFlag_CostsTheSideThatDrewItWhatItPaysTheOther()
        {
            float clean = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Tackle, Systems_PlayKind.Scrimmage, Systems_TeamSide.Offense));

            float offenseFlagged = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Tackle, Systems_PlayKind.Scrimmage,
                    Systems_TeamSide.Offense, offenseFouls: 1));

            float defenseFlagged = Reward_Terminal.For(
                Systems_TeamSide.Defense,
                Result(Systems_PlayOutcome.Tackle, Systems_PlayKind.Scrimmage,
                    Systems_TeamSide.Offense, defenseFouls: 1));

            Assert.That(offenseFlagged, Is.EqualTo(clean - Systems_SimConstants.FOUL_REWARD).Within(1e-5f));
            Assert.That(defenseFlagged, Is.EqualTo(-clean - Systems_SimConstants.FOUL_REWARD).Within(1e-5f));
        }

        private void ABetterPunt_PaysTheCoverTeamMore()
        {
            float short_ = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Punt, Systems_PlayKind.Punt,
                    Systems_TeamSide.Defense, kickNetYards: 30f));

            float long_ = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Punt, Systems_PlayKind.Punt,
                    Systems_TeamSide.Defense, kickNetYards: 50f));

            Assert.That(long_, Is.GreaterThan(short_));
        }

        private void AKickoffPinnedInsideTheTwenty_BeatsATouchbackForTheKickers()
        {
            float pinned = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Kickoff, Systems_PlayKind.Kickoff,
                    Systems_TeamSide.Defense, receivingYardLine: 18f));

            float touchback = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Touchback, Systems_PlayKind.Kickoff,
                    Systems_TeamSide.Defense, receivingYardLine: 35f));

            Assert.That(pinned, Is.GreaterThan(touchback));
        }

        private void AKickFieldPositionTerm_NeverOutweighsAScore()
        {
            float bestKickoff = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Kickoff, Systems_PlayKind.Kickoff,
                    Systems_TeamSide.Defense, receivingYardLine: 1f));

            Assert.That(bestKickoff, Is.LessThan(Systems_SimConstants.FIELD_GOAL_REWARD));
        }

        private void ATry_PaysLessThanTheTouchdownBeforeIt()
        {
            float twoPoint = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.Touchdown, Systems_PlayKind.TwoPoint, Systems_TeamSide.Offense));

            float extraPoint = Reward_Terminal.For(
                Systems_TeamSide.Offense,
                Result(Systems_PlayOutcome.FieldGoalGood, Systems_PlayKind.ExtraPoint, Systems_TeamSide.Offense));

            Assert.That(twoPoint, Is.LessThan(Systems_SimConstants.TOUCHDOWN_REWARD));
            Assert.That(extraPoint, Is.LessThan(twoPoint));
            Assert.That(extraPoint, Is.GreaterThan(0f));
        }

        // --- Foul prices (2026-10-16) ------------------------------------------

        /// <summary>
        /// Interfering with a receiver must never be cheaper than letting him catch
        /// it: a game hands over the catch, the spot and a first down anyway.
        /// </summary>
        private void PassInterference_CostsTheDefenseMoreThanTheCatchItStopped()
        {
            float lineOfScrimmage = 0f;
            Systems_Foul interference = new Systems_Foul(
                Systems_FoulType.DefensivePassInterference, Systems_TeamSide.Defense, 15,
                lineOfScrimmage + (20f * Systems_FieldModel.YARD), 60);

            float cost = Systems_FoulPrice.Of(interference, lineOfScrimmage, false, false);

            Assert.That(
                cost,
                Is.GreaterThanOrEqualTo(
                    Systems_SimConstants.COMPLETION_REWARD + Systems_SimConstants.FIRST_DOWN_REWARD
                    + (20f * Systems_SimConstants.YARD_REWARD_SCALE) - 0.001f));
        }

        /// <summary>Holding that sprang a run past the sticks gives the first down back.</summary>
        private void OffensiveHoldingOnAPlayThatMovedTheChains_CostsTheFirstDown()
        {
            Systems_Foul holding = new Systems_Foul(
                Systems_FoulType.OffensiveHolding, Systems_TeamSide.Offense, 2, 0f, 40);

            float cost = Systems_FoulPrice.Of(holding, 0f, false, true);

            Assert.That(
                cost,
                Is.GreaterThanOrEqualTo(Systems_SimConstants.FIRST_DOWN_REWARD + 0.1f - 0.001f));
        }

        /// <summary>No flag is cheaper than the old flat price.</summary>
        private void EveryFoul_CostsAtLeastTheFlatPrice()
        {
            foreach (Systems_FoulType type in System.Enum.GetValues(typeof(Systems_FoulType)))
            {
                foreach (Systems_TeamSide side in new[] { Systems_TeamSide.Offense, Systems_TeamSide.Defense })
                {
                    float cost = Systems_FoulPrice.Of(new Systems_Foul(type, side, 0, 0f, 0), 0f, false, false);
                    Assert.That(cost, Is.GreaterThanOrEqualTo(Systems_SimConstants.FOUL_REWARD), $"{side} {type}");
                }
            }
        }

        /// <summary>football_base28: roughing was priced to the defense as a group only.</summary>
        private void TheFouler_PaysForHisOwnFlag_AndNobodyElseDoes()
        {
            Systems_PlayModel play = new Systems_PlayModel();
            play.BeginEpisode(0f, 0f, 1, Systems_GameRules.YARDS_TO_GAIN);
            play.Snap();
            play.RecordFoul(new Systems_Foul(
                Systems_FoulType.RoughingThePasser, Systems_TeamSide.Defense, 15, 0f, 60));

            float fouler = Reward_Terminal.OwnFouls(play, 15, Systems_TeamSide.Defense);

            Assert.That(fouler, Is.LessThan(0f), "the man who hit the passer pays");
            Assert.That(fouler, Is.EqualTo(-Systems_FoulPrice.Of(
                play.GetFoul(0), play.LineOfScrimmageY, play.PassCompleted, false)).Within(1e-6f));
            Assert.That(Reward_Terminal.OwnFouls(play, 14, Systems_TeamSide.Defense), Is.EqualTo(0f),
                "a team-mate who did nothing pays nothing extra");
            Assert.That(Reward_Terminal.OwnFouls(play, 15, Systems_TeamSide.Offense), Is.EqualTo(0f),
                "the same slot on the other side is not him");
        }

        [Test]
        public void Reward__Group1()
        {
            TerminalReward_IsZeroSumForEveryOutcome();
            Touchdown_IsTheBestOutcomeForTheOffense();
            TackleBehindTheLine_HurtsTheOffenseMoreThanATackleAfterAGain();
            RunningOutTheClock_IsNoCheaperThanBeingTackled();
            ReachingTheLineToGain_PaysOnATackle();
            RunningOutTheClock_IsATackleForTheOffenseAndWorseForTheDefense();
            StallCharge_IsPositiveAndBelowAFirstDown();
            ACompletionForAFirstDown_IsStillWorthLessThanATouchdown();
            AShortCompletionThatIsTackled_BeatsAnIncompletion();
            NoOutcome_PaysNothing();
            ForwardProgress_PaysTheOffenseAndCostsTheDefense();
            StandingStill_CostsTheOffense();
            StandingStill_IsNeutralForTheDefense();
            LosingGround_PaysTheDefense();
        }

        [Test]
        public void Reward__Group2()
        {
            DenseRewardOverAWholePlay_DoesNotDwarfTheTerminalReward();
            ScoringAlwaysOutweighsTheGroundCoveredToReachIt();
            CallRepetition_IsFreeAtAnEvenSplit();
            CallRepetition_CostsMoreTheMoreOneCallIsRepeated();
            CallRepetition_AtCollapseOutweighsARoutineGain();
            CallShare_IgnoresNoneAndReportsTheRest();
            CallShare_IsZeroBeforeAnythingHasBeenCalled();
            Passing_IsWorthAttemptingAtAReachableCompletionRate();
            CompletingAPass_PaysTheOffense();
            CompletionIsWorthMoreThanAnIncompletionCosts();
            AnIncompletion_CostsNoMoreThanBeingTackledForNoGain();
            ASafety_IsTheWorstOutcomeForTheOffense();
            AnInterception_IsTheWorstOutcomeShortOfASafety();
            Punting_CostsFarLessThanTurningTheBallOver();
        }

        [Test]
        public void Reward__Group3()
        {
            AFieldGoal_PaysWellBelowATouchdown();
            RoleShapedTerms_CannotOutweighTheTerminalRewardOverAWholePlay();
            NoShapedOffensiveTerm_OutpaysTheTimeCost();
            APassInTheAir_IsNotPaidAsProgress();
            TheDropback_IsNotChargedTickByTick();
            Block_PaysOnlyWhenTheBlockerIsBetweenTheRusherAndTheBall();
            Block_PaysNothingBeyondEngageRange();
            Separation_SaturatesBeyondItsRange();
            Pursuit_PaysForClosingAndCostsForRetreating();
            InterceptSeconds_HeadOn_IsDistanceOverClosingSpeed();
            InterceptSeconds_ChaseFromBehind_IsGapOverSpeedDifference();
            InterceptSeconds_ARunnerPullingAway_IsOutOfReach();
            InterceptSeconds_ACrossingCarrier_MeetsAtTheSolvedPoint();
            InterceptShaping_PaysTheCutCostsTheRetreatAndIgnoresTheDistant();
        }

        [Test]
        public void Reward__Group4()
        {
            InterceptPotential_IsBoundedWellBelowATackle();
            RoleClassification_DoesNotOverlap();
            APickSix_CostsTheOffenseMoreThanATouchdownPays();
            AReturnedInterception_CostsMoreThanOneDownedOnTheSpot();
            AFlag_CostsTheSideThatDrewItWhatItPaysTheOther();
            ABetterPunt_PaysTheCoverTeamMore();
            AKickoffPinnedInsideTheTwenty_BeatsATouchbackForTheKickers();
            AKickFieldPositionTerm_NeverOutweighsAScore();
            ATry_PaysLessThanTheTouchdownBeforeIt();
            PassInterference_CostsTheDefenseMoreThanTheCatchItStopped();
            OffensiveHoldingOnAPlayThatMovedTheChains_CostsTheFirstDown();
            EveryFoul_CostsAtLeastTheFlatPrice();
            TheFouler_PaysForHisOwnFlag_AndNobodyElseDoes();
        }
    }
}
