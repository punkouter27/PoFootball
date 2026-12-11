using System;
using MessagePipe;
using PoFootball.Models;
using UnityEngine;
using Random = Unity.Mathematics.Random;

namespace PoFootball.Systems
{
    /// <summary>
    /// Who the twenty-two bodies are this snap.
    ///
    /// TRAINING: twenty-two athletes drawn fresh every play, one per slot, exactly
    /// as before revision 19 — the brains should see every kind of body in every
    /// slot, and nothing about a team.
    ///
    /// A GAME (revision 19): two TEAMS. Each has an offensive and a defensive unit
    /// of eleven positions, three deep (starter, backup, reserve), plus a kicker and
    /// a punter. A team's character (Systems_TeamProfile) tilts the draws of whole
    /// position groups — a team with a good secondary has good corners — and the
    /// depth chart is what the bodies wear.
    ///
    /// The bodies are frame slots, not people: slots 0..10 are whichever team has
    /// the ball. So the athlete's fatigue is kept HERE, per athlete, and loaded into
    /// the body each snap (Systems_EpisodeDirector), rather than left on the body
    /// where it used to cross over to the other team on a change of possession. A
    /// unit on the sideline rests; a tired runner or lineman rotates out for his
    /// backup and back in when he has his wind; a man hurt in a tackle misses some
    /// snaps, or the rest of the game, and the next man up plays.
    ///
    /// On a kicking snap the quarterback's slot is the kicker or the punter.
    /// </summary>
    public sealed class Systems_Roster : IDisposable
    {
        public const int DEPTH = 3;

        private const uint SEED_OFFSET = 0x85EBCA6Bu;
        private const uint INJURY_STREAM_OFFSET = 0x3C6EF372u;

        private const int SLOTS = Systems_PlayerRegistry.CAPACITY;
        private const int TEAMS = 2;
        private const int OUT_FOR_GAME = int.MaxValue;

        private readonly bool _isGame;
        private readonly Systems_PlayModel _play;
        private readonly Systems_MatchProfiles _profiles;
        private readonly IDisposable _subscription;

        // Training: one athlete per slot, redrawn every play.
        private readonly Systems_PlayerTraits[] _slotTraits = new Systems_PlayerTraits[SLOTS];
        private readonly float[] _slotFatigue = new float[SLOTS];

        // A game: [team, position, depth]. Position is the frame slot the athlete
        // plays in when his unit is on the field.
        private readonly Systems_PlayerTraits[,,] _traits = new Systems_PlayerTraits[TEAMS, SLOTS, DEPTH];
        private readonly float[,,] _fatigue = new float[TEAMS, SLOTS, DEPTH];
        private readonly int[,,] _injuredPlays = new int[TEAMS, SLOTS, DEPTH];
        private readonly int[,] _depthIn = new int[TEAMS, SLOTS];
        private readonly Systems_PlayerTraits[] _kicker = new Systems_PlayerTraits[TEAMS];
        private readonly Systems_PlayerTraits[] _punter = new Systems_PlayerTraits[TEAMS];

        private Random _rng;
        private Random _injuryRng;
        private Systems_TeamId _offense = Systems_TeamId.Home;
        private bool _hasLineup;

        public Systems_Roster(Systems_SimMode simMode)
            : this(simMode, null, null, null)
        {
        }

        [VContainer.Inject]
        public Systems_Roster(
            Systems_SimMode simMode,
            Systems_PlayModel play,
            Systems_MatchProfiles profiles,
            ISubscriber<Systems_TackleMessage> tackles)
        {
            uint seed = Systems_EpisodeSeed.Value + SEED_OFFSET;
            _rng = new Random(seed == 0u ? 1u : seed);

            uint injurySeed = Systems_EpisodeSeed.Value ^ INJURY_STREAM_OFFSET;
            _injuryRng = new Random(injurySeed == 0u ? 1u : injurySeed);

            _isGame = simMode == Systems_SimMode.Game;
            _play = play;
            _profiles = profiles ?? new Systems_MatchProfiles();

            if (_isGame)
            {
                DrawTeams();
                _subscription = tackles?.Subscribe(OnTackle);
            }
            else
            {
                DrawSlots();
            }
        }

        /// <summary>Who has the ball — slots 0..10 — this snap. Home outside a game.</summary>
        public Systems_TeamId Offense => _offense;

        /// <summary>Athletes hurt this game, both teams. Presentation and logs only.</summary>
        public int InjuriesThisGame { get; private set; }

        /// <summary>Substitutions made this game, both teams. Presentation and logs only.</summary>
        public int SubstitutionsThisGame { get; private set; }

        public void Dispose()
        {
            _subscription?.Dispose();
        }

        /// <summary>The team a frame slot belongs to this snap.</summary>
        public Systems_TeamId TeamOf(int slotIndex)
        {
            return slotIndex < Systems_FormationBook.SLOTS_PER_SIDE ? _offense : Other(_offense);
        }

        public Systems_PlayerTraits TraitsOf(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= SLOTS)
            {
                return default;
            }

            if (!_isGame)
            {
                return _slotTraits[slotIndex];
            }

            int team = (int)TeamOf(slotIndex);

            if (slotIndex == Systems_Formation.QUARTERBACK_SLOT_INDEX && _play != null && _play.Kind.IsKick())
            {
                return _play.Kind == Systems_PlayKind.Punt ? _punter[team] : _kicker[team];
            }

            Systems_PlayerTraits traits = _traits[team, slotIndex, _depthIn[team, slotIndex]];

            // The arcade edge (UseVariant): the player's own side a step up, the
            // computer's a step down — except the player's arm and hands, which
            // are left as drawn, so the pass is not the only play worth calling
            // (DRILL_PASS_COVERAGE_SCALE).
            if (_drillEdge != 0f)
            {
                if ((Systems_TeamId)team != Systems_TeamId.Home)
                {
                    return traits.Shifted(-_drillEdge);
                }

                Systems_PlayerTraits up = traits.Shifted(_drillEdge);
                return new Systems_PlayerTraits(
                    up.Speed, up.Strength, up.Agility, up.Discipline,
                    traits.Accuracy, traits.Hands, up.Tackling);
            }

            return traits;
        }

        /// <summary>Zero but in the QB challenge's drill: see Systems_GameRules.DRILL_TRAIT_EDGE.</summary>
        private float _drillEdge;

        /// <summary>
        /// Method-injected so every constructor a test calls stays as it was. Only
        /// a played QB challenge gets an edge; training never does.
        /// </summary>
        [VContainer.Inject]
        public void UseVariant(Systems_GameVariant variant)
        {
            _drillEdge = _isGame && variant == Systems_GameVariant.QbChallenge
                ? Systems_GameRules.DRILL_TRAIT_EDGE
                : 0f;
        }

        /// <summary>
        /// The fatigue the athlete in this slot brings to the snap. Called by the
        /// director after NextPlay and loaded into the body before it rests.
        /// </summary>
        public float FatigueOf(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= SLOTS)
            {
                return 0f;
            }

            if (!_isGame)
            {
                return _slotFatigue[slotIndex];
            }

            int team = (int)TeamOf(slotIndex);
            return _fatigue[team, slotIndex, _depthIn[team, slotIndex]];
        }

        /// <summary>
        /// What the body in this slot carried off the field at the whistle. Called
        /// by the director for every slot before NextPlay.
        /// </summary>
        public void RecordFatigue(int slotIndex, float fatigue)
        {
            if (slotIndex < 0 || slotIndex >= SLOTS)
            {
                return;
            }

            if (!_isGame)
            {
                _slotFatigue[slotIndex] = fatigue;
                return;
            }

            if (!_hasLineup)
            {
                return;
            }

            int team = (int)TeamOf(slotIndex);
            _fatigue[team, slotIndex, _depthIn[team, slotIndex]] = Mathf.Clamp01(fatigue);
        }

        /// <summary>Kept for callers with no situation: the next snap, same offense.</summary>
        public void NextPlay()
        {
            NextPlay(_offense);
        }

        public void NextPlay(Systems_TeamId offense)
        {
            if (!_isGame)
            {
                DrawSlots();
                return;
            }

            RestTheSideline();
            CountDownInjuries();

            _offense = offense;
            _hasLineup = true;

            for (int team = 0; team < TEAMS; team++)
            {
                for (int position = 0; position < SLOTS; position++)
                {
                    ChooseDepth(team, position);
                }
            }
        }

        // =====================================================================
        // A game: rotation and injuries
        // =====================================================================

        /// <summary>
        /// Every athlete who did not play the last snap gets the rest a man on the
        /// sideline gets, which is a great deal more than the walk back to a huddle.
        /// Who played it is whoever the lineup still says: called before it changes.
        /// </summary>
        private void RestTheSideline()
        {
            for (int team = 0; team < TEAMS; team++)
            {
                bool hadOffenseOn = _hasLineup && (Systems_TeamId)team == _offense;

                for (int position = 0; position < SLOTS; position++)
                {
                    bool unitWasOn = _hasLineup
                        && (position < Systems_FormationBook.SLOTS_PER_SIDE) == hadOffenseOn;

                    for (int depth = 0; depth < DEPTH; depth++)
                    {
                        if (unitWasOn && _depthIn[team, position] == depth)
                        {
                            continue;
                        }

                        _fatigue[team, position, depth] *= Systems_GameRules.BENCH_FATIGUE_CARRIED;
                    }
                }
            }
        }

        private void CountDownInjuries()
        {
            for (int team = 0; team < TEAMS; team++)
            {
                for (int position = 0; position < SLOTS; position++)
                {
                    for (int depth = 0; depth < DEPTH; depth++)
                    {
                        int plays = _injuredPlays[team, position, depth];

                        if (plays > 0 && plays != OUT_FOR_GAME)
                        {
                            _injuredPlays[team, position, depth] = plays - 1;
                        }
                    }
                }
            }
        }

        private void ChooseDepth(int team, int position)
        {
            int current = _depthIn[team, position];
            int chosen = 0;

            // The first man who is healthy. The reserve plays hurt if he must:
            // nobody leaves a hole in the formation.
            while (chosen < DEPTH - 1 && _injuredPlays[team, position, chosen] > 0)
            {
                chosen++;
            }

            // Rotation: only between a healthy starter and a healthy backup, and
            // only in the position groups that rotate.
            if (chosen == 0 && _injuredPlays[team, position, 1] == 0)
            {
                float outAt = RotateOutFatigue(Systems_Formation.RoleFor(position));
                float starterFatigue = _fatigue[team, position, 0];

                if (current == 1)
                {
                    chosen = starterFatigue <= Systems_GameRules.ROTATE_BACK_FATIGUE ? 0 : 1;
                }
                else if (starterFatigue >= outAt)
                {
                    chosen = 1;
                }
            }

            if (chosen != current)
            {
                SubstitutionsThisGame++;
            }

            _depthIn[team, position] = chosen;
        }

        private static float RotateOutFatigue(Systems_PlayerRole role)
        {
            switch (role)
            {
                case Systems_PlayerRole.DefensiveLine:
                    return Systems_GameRules.ROTATE_OUT_FATIGUE_LINE;
                case Systems_PlayerRole.RunningBack:
                case Systems_PlayerRole.Fullback:
                    return Systems_GameRules.ROTATE_OUT_FATIGUE_BACK;
                case Systems_PlayerRole.WideReceiver:
                case Systems_PlayerRole.TightEnd:
                case Systems_PlayerRole.Linebacker:
                    return Systems_GameRules.ROTATE_OUT_FATIGUE_SKILL;
                case Systems_PlayerRole.Cornerback:
                case Systems_PlayerRole.Safety:
                    return Systems_GameRules.ROTATE_OUT_FATIGUE_SECONDARY;

                // The quarterback and the offensive line come off for injury only.
                default:
                    return float.PositiveInfinity;
            }
        }

        private void OnTackle(Systems_TackleMessage message)
        {
            if (!_hasLineup)
            {
                return;
            }

            // Two draws, always, so the stream stays aligned however it lands.
            float carrierRoll = _injuryRng.NextFloat();
            float tacklerRoll = _injuryRng.NextFloat();
            float severityRoll = _injuryRng.NextFloat();
            float lengthRoll = _injuryRng.NextFloat();

            float hit = Mathf.Clamp01(message.ClosingSpeed / Systems_GameRules.INJURY_FULL_CLOSING_SPEED);
            float scale = Systems_GameRules.INJURY_HIT_FLOOR + ((1f - Systems_GameRules.INJURY_HIT_FLOOR) * hit);

            if (carrierRoll < Systems_GameRules.INJURY_CHANCE_CARRIER * scale)
            {
                Injure(message.CarrierId, severityRoll, lengthRoll);
            }
            else if (tacklerRoll < Systems_GameRules.INJURY_CHANCE_TACKLER * scale)
            {
                Injure(message.TacklerId, severityRoll, lengthRoll);
            }
        }

        private void Injure(int slotIndex, float severityRoll, float lengthRoll)
        {
            if (slotIndex < 0 || slotIndex >= SLOTS)
            {
                return;
            }

            int team = (int)TeamOf(slotIndex);
            int depth = _depthIn[team, slotIndex];

            bool forGame = severityRoll < Systems_GameRules.INJURY_OUT_FOR_GAME_SHARE;
            int plays = forGame
                ? OUT_FOR_GAME
                : Systems_GameRules.INJURY_MIN_PLAYS
                    + (int)(lengthRoll * (Systems_GameRules.INJURY_MAX_PLAYS - Systems_GameRules.INJURY_MIN_PLAYS));

            _injuredPlays[team, slotIndex, depth] = plays;
            InjuriesThisGame++;

            Debug.Log(
                $"[PoFootball] INJURY {(Systems_TeamId)team} {Systems_Formation.RoleFor(slotIndex)} "
                + $"(slot {slotIndex}, depth {depth}) "
                + (forGame ? "out for the game" : $"out {plays} plays"));
        }

        // =====================================================================
        // Drawing the athletes
        // =====================================================================

        private void DrawSlots()
        {
            for (int slotIndex = 0; slotIndex < SLOTS; slotIndex++)
            {
                _slotTraits[slotIndex] = DrawAthlete(default, 0f);
            }
        }

        private void DrawTeams()
        {
            for (int team = 0; team < TEAMS; team++)
            {
                Systems_TeamProfile profile = _profiles.Of((Systems_TeamId)team);

                for (int position = 0; position < SLOTS; position++)
                {
                    Systems_PlayerTraits bias = profile.BiasFor(Systems_Formation.RoleFor(position));

                    _traits[team, position, 0] = DrawAthlete(bias, 0f);
                    _traits[team, position, 1] = DrawAthlete(bias, -Systems_GameRules.BACKUP_TRAIT_PENALTY);
                    _traits[team, position, 2] = DrawAthlete(bias, -Systems_GameRules.RESERVE_TRAIT_PENALTY);
                }

                Systems_PlayerTraits specialist = profile.SpecialistBias();
                _kicker[team] = DrawAthlete(specialist, 0f);
                _punter[team] = DrawAthlete(specialist, 0f);
            }
        }

        /// <summary>
        /// Seven triangular draws, always, in this order. In training the bias is
        /// zero and the shift is zero.
        /// </summary>
        private Systems_PlayerTraits DrawAthlete(Systems_PlayerTraits bias, float shift)
        {
            float speed = NextDeviation();
            float strength = NextDeviation();
            float agility = NextDeviation();
            float discipline = NextDeviation();
            float accuracy = NextDeviation();
            float hands = NextDeviation();
            float tackling = NextDeviation();

            return new Systems_PlayerTraits(
                Systems_PlayerTraits.Clamp(speed + bias.Speed + shift),
                Systems_PlayerTraits.Clamp(strength + bias.Strength + shift),
                Systems_PlayerTraits.Clamp(agility + bias.Agility + shift),
                Systems_PlayerTraits.Clamp(discipline + bias.Discipline),
                Systems_PlayerTraits.Clamp(accuracy + bias.Accuracy + shift),
                Systems_PlayerTraits.Clamp(hands + bias.Hands + shift),
                Systems_PlayerTraits.Clamp(tackling + bias.Tackling + shift));
        }

        private float NextDeviation()
        {
            return (_rng.NextFloat() + _rng.NextFloat()) - 1f;
        }

        private static Systems_TeamId Other(Systems_TeamId team)
        {
            return team == Systems_TeamId.Home ? Systems_TeamId.Away : Systems_TeamId.Home;
        }
    }
}
