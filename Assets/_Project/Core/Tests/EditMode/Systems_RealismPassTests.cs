using NUnit.Framework;
using PoFootball.Agents;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;

namespace PoFootball.Tests
{
    /// <summary>
    /// Contract revision 19, the realism pass: the depth chart, the sky, the
    /// athlete in the skill model, the pass's arc, the new fouls and the coach.
    /// Each is a rule someone could quietly break without any other test noticing.
    /// </summary>
    public sealed class Systems_RealismPassTests
    {
        private const float TOLERANCE = 1e-4f;

        // --- The depth chart ------------------------------------------------------

        private static Systems_Roster GameRoster(out Systems_PlayModel play)
        {
            play = new Systems_PlayModel();
            return new Systems_Roster(Systems_SimMode.Game, play, new Systems_MatchProfiles(), null);
        }

        private static int SlotOf(Systems_PlayerRole role, int from)
        {
            for (int slot = from; slot < Systems_PlayerRegistry.CAPACITY; slot++)
            {
                if (Systems_Formation.RoleFor(slot) == role)
                {
                    return slot;
                }
            }

            Assert.Fail($"no {role} from slot {from}");
            return -1;
        }

        private void Fatigue_BelongsToTheAthlete_NotTheBody()
        {
            Systems_Roster roster = GameRoster(out _);
            int quarterback = Systems_Formation.QUARTERBACK_SLOT_INDEX;

            roster.NextPlay(Systems_TeamId.Home);
            roster.RecordFatigue(quarterback, 0.8f);

            // The other team has the ball: slot 0 is now THEIR quarterback.
            roster.NextPlay(Systems_TeamId.Away);
            Assert.That(roster.FatigueOf(quarterback), Is.EqualTo(0f).Within(TOLERANCE));
            roster.RecordFatigue(quarterback, 0f);

            // Back again: the home quarterback, rested for a snap on the sideline.
            roster.NextPlay(Systems_TeamId.Home);
            Assert.That(
                roster.FatigueOf(quarterback),
                Is.EqualTo(0.8f * Systems_GameRules.BENCH_FATIGUE_CARRIED).Within(TOLERANCE));
        }

        private void ATiredDefensiveLineman_RotatesOut_AndBackIn()
        {
            Systems_Roster roster = GameRoster(out _);
            int lineman = SlotOf(Systems_PlayerRole.DefensiveLine, Systems_FormationBook.SLOTS_PER_SIDE);

            roster.NextPlay(Systems_TeamId.Home);
            Systems_PlayerTraits starter = roster.TraitsOf(lineman);
            roster.RecordFatigue(lineman, Systems_GameRules.ROTATE_OUT_FATIGUE_LINE + 0.05f);

            roster.NextPlay(Systems_TeamId.Home);
            Assert.That(roster.SubstitutionsThisGame, Is.EqualTo(1));
            Assert.That(roster.FatigueOf(lineman), Is.EqualTo(0f).Within(TOLERANCE), "the backup is fresh");
            Assert.That(roster.TraitsOf(lineman).Speed, Is.Not.EqualTo(starter.Speed), "a different man");

            // The starter rests on the sideline until he has his wind back.
            for (int snap = 0; snap < 6; snap++)
            {
                roster.RecordFatigue(lineman, 0f);
                roster.NextPlay(Systems_TeamId.Home);
            }

            Assert.That(roster.TraitsOf(lineman).Speed, Is.EqualTo(starter.Speed), "the starter is back");
        }

        private void AQuarterback_ComesOffForInjuryOnly()
        {
            Systems_Roster roster = GameRoster(out _);
            int quarterback = Systems_Formation.QUARTERBACK_SLOT_INDEX;

            roster.NextPlay(Systems_TeamId.Home);
            Systems_PlayerTraits starter = roster.TraitsOf(quarterback);
            roster.RecordFatigue(quarterback, 1f);
            roster.NextPlay(Systems_TeamId.Home);

            Assert.That(roster.SubstitutionsThisGame, Is.Zero);
            Assert.That(roster.TraitsOf(quarterback).Accuracy, Is.EqualTo(starter.Accuracy));
        }

        private void TrainingRoster_HandsEverySlotItsOwnFatigueBack()
        {
            Systems_Roster roster = new Systems_Roster(Systems_SimMode.Training);

            roster.RecordFatigue(4, 0.37f);
            roster.NextPlay(Systems_TeamId.Away);

            Assert.That(roster.FatigueOf(4), Is.EqualTo(0.37f).Within(TOLERANCE));
        }

        private void TheSameTeamName_IsTheSameTeam()
        {
            Systems_TeamProfile first = Systems_TeamProfile.For("BEARS", 7u, Systems_TeamId.Home);
            Systems_TeamProfile again = Systems_TeamProfile.For("bears", 7u, Systems_TeamId.Home);
            Systems_TeamProfile other = Systems_TeamProfile.For("LIONS", 7u, Systems_TeamId.Home);

            Assert.That(again.PassOffense, Is.EqualTo(first.PassOffense));
            Assert.That(again.Aggression, Is.EqualTo(first.Aggression));
            Assert.That(other.PassOffense, Is.Not.EqualTo(first.PassOffense));
            Assert.That(first.PassOffense, Is.InRange(-1f, 1f));
        }

        [Test]
        public void Systems_RealismPass_DepthChart()
        {
            Fatigue_BelongsToTheAthlete_NotTheBody();
            ATiredDefensiveLineman_RotatesOut_AndBackIn();
            AQuarterback_ComesOffForInjuryOnly();
            TrainingRoster_HandsEverySlotItsOwnFatigueBack();
            TheSameTeamName_IsTheSameTeam();
        }

        // --- The sky ------------------------------------------------------------------

        private void AStadiumWind_BlowsTheWayItIsGoing()
        {
            // 36 km/h out of the north is 10 m/s toward the south, field share applied.
            Vector2 wind = Systems_FieldConditions.WindFor(36f, 0f);

            Assert.That(wind.x, Is.EqualTo(0f).Within(TOLERANCE));
            Assert.That(wind.y, Is.EqualTo(-10f * Systems_SimConstants.WIND_FIELD_SHARE).Within(TOLERANCE));
        }

        private void RainAndCold_MakeTheBallHarderToHandle()
        {
            Systems_FieldConditions conditions = new Systems_FieldConditions();
            Assert.That(conditions.IsNeutral, Is.True);
            Assert.That(conditions.DropScale, Is.EqualTo(1f));

            conditions.Set(Vector2.zero, Systems_FieldConditions.WetnessFor(Systems_WeatherCondition.Rain, 1f),
                Systems_FieldConditions.ColdFor(Systems_SimConstants.COLD_FULL_CELSIUS));

            Assert.That(conditions.DropScale, Is.GreaterThan(1f));
            Assert.That(conditions.FumbleScale, Is.GreaterThan(1f));
            Assert.That(conditions.KickDistanceScale, Is.LessThan(1f));
            Assert.That(conditions.TractionScale, Is.LessThan(1f));
            Assert.That(Systems_FieldConditions.ColdFor(20f), Is.EqualTo(0f));
        }

        private void AWindAtTheBallsBack_CarriesItFurther()
        {
            Systems_BallModel calm = new Systems_BallModel();
            Systems_BallModel windy = new Systems_BallModel();

            calm.Kick(0, Vector2.zero, new Vector2(0f, 20f), 15f, Systems_TeamSide.Offense);
            windy.Kick(0, Vector2.zero, new Vector2(0f, 20f), 15f, Systems_TeamSide.Offense);
            windy.SetDrift(new Vector2(0f, 1f));

            for (int tick = 0; tick < 100; tick++)
            {
                calm.AdvanceFlight(0.02f);
                windy.AdvanceFlight(0.02f);
            }

            Assert.That(windy.Position.y, Is.GreaterThan(calm.Position.y + 1f));
        }

        [Test]
        public void Systems_RealismPass_Sky()
        {
            AStadiumWind_BlowsTheWayItIsGoing();
            RainAndCold_MakeTheBallHarderToHandle();
            AWindAtTheBallsBack_CarriesItFurther();
        }

        // --- The athlete in the draw ---------------------------------------------------

        private void ARusherInHisFace_WidensTheThrow()
        {
            // Two models on the same seed draw the same numbers: the ratio of the two
            // errors is exactly the pressure gain.
            Systems_SeededSkillModel clean = new Systems_SeededSkillModel();
            Systems_SeededSkillModel pressed = new Systems_SeededSkillModel();

            float calmError = clean.ThrowErrorRadians(20f, 0f, default, 0f, 0f);
            float hurried = pressed.ThrowErrorRadians(20f, 0f, default, 1f, 0f);

            Assume.That(Mathf.Abs(calmError), Is.GreaterThan(1e-5f));
            Assert.That(
                hurried / calmError,
                Is.EqualTo(1f + Systems_SimConstants.PRESSURE_THROW_GAIN).Within(1e-3f));
        }

        private void ABetterPasser_ThrowsTighter()
        {
            Systems_SeededSkillModel average = new Systems_SeededSkillModel();
            Systems_SeededSkillModel accurate = new Systems_SeededSkillModel();
            Systems_PlayerTraits sharp = new Systems_PlayerTraits(0f, 0f, 0f, 0f, 1f, 0f, 0f);

            float plain = average.ThrowErrorRadians(20f, 0f, default, 0f, 0f);
            float tight = accurate.ThrowErrorRadians(20f, 0f, sharp, 0f, 0f);

            Assert.That(Mathf.Abs(tight), Is.LessThan(Mathf.Abs(plain)));
        }

        private void AGoodTackler_MissesLess()
        {
            Systems_PlayerTraits sure = new Systems_PlayerTraits(0f, 0f, 0f, 0f, 0f, 0f, 1f);
            Systems_PlayerTraits poor = new Systems_PlayerTraits(0f, 0f, 0f, 0f, 0f, 0f, -1f);

            Assert.That(Systems_SeededSkillModel.TacklingEdge(sure, default), Is.LessThan(1f));
            Assert.That(Systems_SeededSkillModel.TacklingEdge(poor, default), Is.GreaterThan(1f));
            Assert.That(Systems_SeededSkillModel.TacklingEdge(default, default), Is.EqualTo(1f));
        }

        [Test]
        public void Systems_RealismPass_Athletes()
        {
            ARusherInHisFace_WidensTheThrow();
            ABetterPasser_ThrowsTighter();
            AGoodTackler_MissesLess();
        }

        // --- The arc --------------------------------------------------------------------

        private void APassThrownForALeadPoint_IsBackAtHandHeightThere()
        {
            Systems_BallModel ball = new Systems_BallModel();
            const float speed = 20f;
            const float metres = 30f;
            float flight = metres / speed;
            float climb = 0.5f * Systems_SimConstants.PASS_GRAVITY * flight;

            ball.Throw(0, Vector2.zero, new Vector2(0f, speed), Systems_PassKind.Forward, climb);

            float apex = 0f;
            int ticks = Mathf.RoundToInt(flight / 0.02f);

            for (int tick = 0; tick < ticks; tick++)
            {
                ball.AdvanceFlight(0.02f);
                apex = Mathf.Max(apex, ball.ArcHeight);
            }

            Assert.That(ball.ArcHeight, Is.EqualTo(0f).Within(0.2f), "back at the hands");
            Assert.That(apex, Is.GreaterThan(Systems_SimConstants.PASS_REACH_HEIGHT), "over the linebackers");
            Assert.That(ball.Height, Is.GreaterThanOrEqualTo(0f), "the drawn arc never goes underground");
        }

        [Test]
        public void Systems_RealismPass_Arc()
        {
            APassThrownForALeadPoint_IsBackAtHandHeightThere();
        }

        // --- Fouls and the coach -----------------------------------------------------------

        private void TheNewFouls_CarryTheirYardage()
        {
            Assert.That(Systems_FoulType.UnnecessaryRoughness.Yards(), Is.EqualTo(15f));
            Assert.That(Systems_FoulType.UnnecessaryRoughness.IsPersonalFoul(), Is.True);
            Assert.That(Systems_FoulType.IllegalContact.IsAutomaticFirstDown(), Is.True);
            Assert.That(Systems_FoulType.TooManyMen.IsPreSnap(), Is.True);
            Assert.That(Systems_FoulType.IneligibleDownfield.IsPreSnap(), Is.False);
        }

        private void AnAggressiveCoach_GoesForItWhereANeutralOnePunts()
        {
            Systems_TeamProfile bold = new Systems_TeamProfile(0f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f);
            Systems_TeamProfile timid = new Systems_TeamProfile(0f, 0f, 0f, 0f, 0f, -1f, 0f, 0f, 0f);

            Assert.That(
                Agent_PlayCaller.ChooseKick(4, 4f, 50f, false, default),
                Is.EqualTo(Systems_PlayCall.Punt));
            Assert.That(
                Agent_PlayCaller.ChooseKick(4, 4f, 50f, false, bold),
                Is.EqualTo(Systems_PlayCall.None));
            Assert.That(
                Agent_PlayCaller.ChooseKick(4, 2f, 50f, false, timid),
                Is.EqualTo(Systems_PlayCall.Punt));
        }

        private void APassFirstTeam_CallsFewerRuns()
        {
            Systems_TeamProfile airRaid = new Systems_TeamProfile(0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, 0f);
            float draw = Agent_PlayCaller.RunShareFor(1) - 0.05f;

            Assert.That(
                Agent_PlayCaller.Choose(1, 10f, 70f, false, () => draw, default).IsPass(),
                Is.False);
            Assert.That(
                Agent_PlayCaller.Choose(1, 10f, 70f, false, () => draw, airRaid).IsPass(),
                Is.True);
        }

        [Test]
        public void Systems_RealismPass_FoulsAndCoach()
        {
            TheNewFouls_CarryTheirYardage();
            AnAggressiveCoach_GoesForItWhereANeutralOnePunts();
            APassFirstTeam_CallsFewerRuns();
        }
    }
}
