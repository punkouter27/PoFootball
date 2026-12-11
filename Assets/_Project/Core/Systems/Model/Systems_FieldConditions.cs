using UnityEngine;

namespace PoFootball.Models
{
    /// <summary>
    /// What the weather does to the football: the wind over the field, how wet the
    /// ball and the turf are, and how cold it is. Read by Systems_BallSystem (a
    /// ball in the air drifts), Systems_ISkillModel (a wet ball is dropped and
    /// fumbled more, a cold one does not carry) and the players' own bodies (a
    /// soaked field is slower).
    ///
    /// WHY THIS EXISTS (revision 19). Systems_WeatherModel said in its own summary
    /// that nothing on the field read it: rain darkened the lights and the ball
    /// flew exactly as on a clear night. It also said what the fix would be — "a
    /// wet ball would be a contract revision, observed and randomised in training
    /// like the roster's traits" — and this is that revision, short of the
    /// observation: the conditions are not in the vector, so to a policy they are
    /// part of the spread in how its throws and kicks come out.
    ///
    /// THE SAME FUNCTION IN BOTH MODES, A DIFFERENT SOURCE. Training draws the
    /// conditions afresh every play from its own seeded stream, so the whole range
    /// is in the distribution; a played game takes them from the sky over the
    /// stadium and keeps them (Systems_IConditionsSource).
    ///
    /// THE WIND IS IN THE FRAME OF THE SNAP. The offense always attacks +Y and a
    /// change of possession mirrors the field (Systems_GameFlowSystem.Mirror), so
    /// the source turns the wind around with it: a team kicking into the wind in
    /// one direction has it at its back in the other.
    ///
    /// The default — calm, dry, mild — changes nothing: every scale below is 1
    /// and both drifts are zero, which is the game every test and every agent
    /// with no lifetime scope plays.
    /// </summary>
    public sealed class Systems_FieldConditions
    {
        /// <summary>Metres a second across the turf at ball height, in the frame of the snap.</summary>
        public Vector2 Wind { get; private set; }

        /// <summary>0 to 1: a dry ball to a downpour or a blizzard.</summary>
        public float Wetness { get; private set; }

        /// <summary>0 to 1: mild to bitter. See COLD_STARTS_CELSIUS and COLD_FULL_CELSIUS.</summary>
        public float Cold { get; private set; }

        /// <summary>Moves on every write, for a reader that caches what it derived.</summary>
        public int Revision { get; private set; }

        public bool IsNeutral => Wetness <= 0f && Cold <= 0f && Wind.sqrMagnitude <= 0f;

        public void Set(Vector2 wind, float wetness, float cold)
        {
            Wind = wind;
            Wetness = Mathf.Clamp01(wetness);
            Cold = Mathf.Clamp01(cold);
            Revision++;
        }

        public void Clear()
        {
            Set(Vector2.zero, 0f, 0f);
        }

        /// <summary>Multiplier on every chance of the ball going through somebody's hands.</summary>
        public float DropScale =>
            1f + (Systems_SimConstants.WET_DROP_GAIN * Wetness)
               + (Systems_SimConstants.COLD_DROP_GAIN * Cold);

        /// <summary>Multiplier on the chance a hit knocks the ball loose.</summary>
        public float FumbleScale => 1f + (Systems_SimConstants.WET_FUMBLE_GAIN * Wetness);

        /// <summary>Multiplier on the width of the throw error.</summary>
        public float ThrowErrorScale => 1f + (Systems_SimConstants.WET_THROW_GAIN * Wetness);

        /// <summary>Multiplier on how far a kick carries.</summary>
        public float KickDistanceScale =>
            1f - (Systems_SimConstants.WET_KICK_LOSS * Wetness)
               - (Systems_SimConstants.COLD_KICK_LOSS * Cold);

        /// <summary>Multiplier on a kick's scatter off its line.</summary>
        public float KickErrorScale => 1f + (Systems_SimConstants.WET_KICK_ERROR_GAIN * Wetness);

        /// <summary>Multiplier on every body's top speed and turn rate.</summary>
        public float TractionScale => 1f - (Systems_SimConstants.WET_TRACTION_LOSS * Wetness);

        /// <summary>Acceleration of a thrown ball, m/s².</summary>
        public Vector2 PassDrift => Wind * Systems_SimConstants.WIND_PASS_DRIFT;

        /// <summary>Acceleration of a kicked ball, m/s². A placekick is aimed into the wind; see WIND_PLACEKICK_DRIFT.</summary>
        public Vector2 KickDrift(bool isPlaceKick)
        {
            return Wind * (isPlaceKick
                ? Systems_SimConstants.WIND_PLACEKICK_DRIFT
                : Systems_SimConstants.WIND_KICK_DRIFT);
        }

        // --- From a sky ---------------------------------------------------------

        /// <summary>
        /// The wind over the field for a forecast, metres a second, for the team
        /// attacking +Y on the stadium's own axis. <paramref name="windFromDegrees"/>
        /// is the meteorological convention Systems_WeatherModel keeps: degrees
        /// clockwise from north that the wind blows FROM, north being +Y.
        /// </summary>
        public static Vector2 WindFor(float windSpeedKmh, float windFromDegrees)
        {
            float toward = (windFromDegrees + 180f) * Mathf.Deg2Rad;
            float speed = Mathf.Max(0f, windSpeedKmh) / 3.6f * Systems_SimConstants.WIND_FIELD_SHARE;

            return new Vector2(Mathf.Sin(toward), Mathf.Cos(toward)) * speed;
        }

        /// <summary>How wet the ball is under this sky.</summary>
        public static float WetnessFor(Systems_WeatherCondition condition, float intensity)
        {
            switch (condition)
            {
                case Systems_WeatherCondition.Rain:
                case Systems_WeatherCondition.Snow:
                    return Mathf.Clamp01(intensity);

                // Fog is damp, not wet: enough to notice on a long afternoon.
                case Systems_WeatherCondition.Fog:
                    return 0.15f;

                default:
                    return 0f;
            }
        }

        /// <summary>How much of the cold's cost this temperature carries.</summary>
        public static float ColdFor(float temperatureCelsius)
        {
            return Mathf.Clamp01(
                (Systems_SimConstants.COLD_STARTS_CELSIUS - temperatureCelsius)
                / (Systems_SimConstants.COLD_STARTS_CELSIUS - Systems_SimConstants.COLD_FULL_CELSIUS));
        }
    }
}
