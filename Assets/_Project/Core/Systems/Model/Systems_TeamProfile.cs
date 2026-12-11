namespace PoFootball.Models
{
    /// <summary>
    /// What one team is: where its roster is stronger or weaker than the league,
    /// and how its coach likes to play. Every value is a deviation in [-1, 1], so
    /// default(Systems_TeamProfile) is the league-average team with a
    /// by-the-book coach — which is every team through revision 18, and still
    /// every team in training.
    ///
    /// WHY (revision 19). Systems_Roster drew twenty-two athletes from one
    /// distribution and gave them to whichever side had the ball, so the two
    /// teams were the same team in different colours: no game had a favourite,
    /// no matchup had a side to attack, and both coaches made every decision
    /// identically.
    ///
    /// A TEAM IS ITS NAME. <see cref="For"/> hashes the team's name into the five
    /// unit ratings and the four tendencies, so a team keeps its character from
    /// one game to the next — the season record (Systems_SeasonRecord) is then a
    /// record OF something — and a renamed team is a different team. The game's
    /// seed adds a little form on the day, so the same two teams do not play the
    /// same game twice.
    /// </summary>
    public readonly struct Systems_TeamProfile
    {
        /// <summary>How far a unit rating moves the traits of the players in that unit.</summary>
        public const float UNIT_TRAIT_BIAS = 0.4f;

        /// <summary>How far the day's form can move any one rating.</summary>
        public const float FORM_SPREAD = 0.2f;

        /// <summary>Share of a huddle the fastest-paced team saves and the slowest adds.</summary>
        public const float PACE_SPREAD = 0.2f;

        public Systems_TeamProfile(
            float passOffense, float runOffense, float passDefense, float runDefense,
            float specialTeams, float aggression, float pace, float passLean, float discipline)
        {
            PassOffense = passOffense;
            RunOffense = runOffense;
            PassDefense = passDefense;
            RunDefense = runDefense;
            SpecialTeams = specialTeams;
            Aggression = aggression;
            Pace = pace;
            PassLean = passLean;
            Discipline = discipline;
        }

        /// <summary>The passer's arm and his targets' hands.</summary>
        public float PassOffense { get; }

        /// <summary>The backs and the line in front of them.</summary>
        public float RunOffense { get; }

        /// <summary>The secondary, and the rush that helps it.</summary>
        public float PassDefense { get; }

        /// <summary>The front seven against the run.</summary>
        public float RunDefense { get; }

        /// <summary>The kicker and the punter.</summary>
        public float SpecialTeams { get; }

        /// <summary>The coach on fourth down and after a touchdown: +1 goes for it, -1 kicks.</summary>
        public float Aggression { get; }

        /// <summary>How quickly the offense gets back to the line: +1 is a no-huddle team.</summary>
        public float Pace { get; }

        /// <summary>The scripted caller's taste: +1 throws on downs a balanced team would run.</summary>
        public float PassLean { get; }

        /// <summary>How rarely this team beats itself before the snap, added to every player's own discipline.</summary>
        public float Discipline { get; }

        /// <summary>Multiplier on the clock this team's offense burns between snaps.</summary>
        public float HuddleScale => 1f - (Pace * PACE_SPREAD);

        /// <summary>
        /// What playing for this team adds to an athlete at <paramref name="role"/>,
        /// before his own draw: a team with a good run defense has, on average,
        /// stronger linemen who tackle better. Added to the draw and clamped by the
        /// caller, so the best player on a poor unit is still good.
        /// </summary>
        public Systems_PlayerTraits BiasFor(Systems_PlayerRole role)
        {
            float pass = PassOffense * UNIT_TRAIT_BIAS;
            float run = RunOffense * UNIT_TRAIT_BIAS;
            float cover = PassDefense * UNIT_TRAIT_BIAS;
            float front = RunDefense * UNIT_TRAIT_BIAS;
            float team = Discipline * UNIT_TRAIT_BIAS;

            switch (role)
            {
                case Systems_PlayerRole.Quarterback:
                    return new Systems_PlayerTraits(0f, 0f, 0f, team, pass, 0f, 0f);

                case Systems_PlayerRole.WideReceiver:
                case Systems_PlayerRole.TightEnd:
                    return new Systems_PlayerTraits(pass * 0.5f, 0f, 0f, team, 0f, pass, 0f);

                case Systems_PlayerRole.RunningBack:
                case Systems_PlayerRole.Fullback:
                    return new Systems_PlayerTraits(run * 0.5f, run * 0.5f, 0f, team, 0f, 0f, run);

                case Systems_PlayerRole.OffensiveLine:
                    return new Systems_PlayerTraits(0f, run, pass * 0.5f, team, 0f, 0f, 0f);

                case Systems_PlayerRole.DefensiveLine:
                    return new Systems_PlayerTraits(0f, front, cover * 0.5f, team, 0f, 0f, front);

                case Systems_PlayerRole.Linebacker:
                    return new Systems_PlayerTraits(0f, front * 0.5f, 0f, team, 0f, cover * 0.5f, front);

                case Systems_PlayerRole.Cornerback:
                case Systems_PlayerRole.Safety:
                    return new Systems_PlayerTraits(cover * 0.5f, 0f, cover * 0.5f, team, 0f, cover, cover * 0.5f);

                default:
                    return default;
            }
        }

        /// <summary>What it adds to its kicker and its punter: the leg and the line.</summary>
        public Systems_PlayerTraits SpecialistBias()
        {
            float kick = SpecialTeams * UNIT_TRAIT_BIAS;
            return new Systems_PlayerTraits(0f, kick, 0f, Discipline * UNIT_TRAIT_BIAS, kick, 0f, 0f);
        }

        // --- Building one --------------------------------------------------------

        /// <summary>
        /// The team called <paramref name="name"/>, with the form it brings to the
        /// game seeded <paramref name="gameSeed"/>. The same name and seed always
        /// give the same team; a different seed moves each rating by at most
        /// <see cref="FORM_SPREAD"/>.
        /// </summary>
        public static Systems_TeamProfile For(string name, uint gameSeed, Systems_TeamId team)
        {
            uint identity = Hash(name);
            uint form = Mix(gameSeed ^ (identity * 0x9E3779B1u) ^ ((uint)team + 1u) * 0x85EBCA6Bu);

            float[] values = new float[9];

            for (int index = 0; index < values.Length; index++)
            {
                identity = Mix(identity + 0x6D2B79F5u);
                form = Mix(form + 0x6D2B79F5u);

                // Two draws averaged for the identity — triangular, as every
                // athlete's own traits are — and a flat one for the day.
                uint second = Mix(identity ^ 0xA511E9B3u);
                float character = (Unit(identity) + Unit(second)) - 1f;
                float day = ((Unit(form) * 2f) - 1f) * FORM_SPREAD;

                values[index] = Systems_PlayerTraits.Clamp(character + day);
            }

            return new Systems_TeamProfile(
                values[0], values[1], values[2], values[3], values[4],
                values[5], values[6], values[7], values[8]);
        }

        /// <summary>FNV-1a over the upper-cased name: stable on every platform, unlike string.GetHashCode.</summary>
        private static uint Hash(string name)
        {
            uint hash = 2166136261u;

            if (name != null)
            {
                for (int index = 0; index < name.Length; index++)
                {
                    hash ^= char.ToUpperInvariant(name[index]);
                    hash *= 16777619u;
                }
            }

            return Mix(hash);
        }

        private static uint Mix(uint value)
        {
            value ^= value >> 16;
            value *= 0x7FEB352Du;
            value ^= value >> 15;
            value *= 0x846CA68Bu;
            value ^= value >> 16;
            return value;
        }

        private static float Unit(uint value)
        {
            return (value >> 8) / 16777216f;
        }
    }

    /// <summary>
    /// The two teams in this game. Registered in both modes; in training both are
    /// the league-average team, so nothing a policy is fitted against depends on
    /// who is playing.
    ///
    /// HOME FIELD is here too, because it is a fact about the match and not about
    /// either team: the crowd is loud when the visitors have the ball, and loudest
    /// when the down matters (Systems_SeededDisciplineModel).
    /// </summary>
    public sealed class Systems_MatchProfiles
    {
        public Systems_MatchProfiles()
            : this(default, default, false)
        {
        }

        public Systems_MatchProfiles(
            Systems_TeamProfile home, Systems_TeamProfile away, bool hasHomeCrowd)
        {
            Home = home;
            Away = away;
            HasHomeCrowd = hasHomeCrowd;
        }

        public Systems_TeamProfile Home { get; }

        public Systems_TeamProfile Away { get; }

        /// <summary>False in training, where there is no crowd and nobody jumps.</summary>
        public bool HasHomeCrowd { get; }

        public Systems_TeamProfile Of(Systems_TeamId team)
        {
            return team == Systems_TeamId.Home ? Home : Away;
        }

        /// <summary>The match between two named teams on this seed.</summary>
        public static Systems_MatchProfiles ForGame(string homeName, string awayName, uint gameSeed)
        {
            return new Systems_MatchProfiles(
                Systems_TeamProfile.For(homeName, gameSeed, Systems_TeamId.Home),
                Systems_TeamProfile.For(awayName, gameSeed, Systems_TeamId.Away),
                true);
        }
    }
}
