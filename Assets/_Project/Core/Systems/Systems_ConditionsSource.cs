using PoFootball.Models;
using UnityEngine;
using Random = Unity.Mathematics.Random;

namespace PoFootball.Systems
{
    /// <summary>
    /// Sets <see cref="Systems_FieldConditions"/> for the next snap — the wind in
    /// the snap's frame, how wet the ball and the turf are, how cold. Called by
    /// Systems_EpisodeDirector once per snap, before the bodies form up.
    ///
    /// WHY BOTH MODES (revision 19). Weather changes the dynamics — a pass drifts,
    /// a kick dies, a ball squirts out — so a brain that never saw it in training
    /// would meet different football in a game. Training draws a sky every snap,
    /// most of them mild; a game takes the stadium's sky for the whole afternoon.
    /// </summary>
    public interface Systems_IConditionsSource
    {
        void NextSnap(in Systems_PlaySituation situation);
    }

    /// <summary>
    /// One seeded draw of a sky, shared by training (every snap) and by a game
    /// whose stadium sky is not ready (once).
    /// </summary>
    internal static class Systems_SkyDraw
    {
        /// <summary>Share of skies with any wind worth the name.</summary>
        private const float WINDY_SHARE = 0.55f;

        /// <summary>Wind along the field, m/s, at the top of the draw.</summary>
        private const float MAX_FIELD_WIND = 6f;

        private const float WET_SHARE = 0.2f;

        private const float COLD_SHARE = 0.2f;

        /// <summary>Seven draws, always, in this order, so a pinned seed stays aligned.</summary>
        public static void Draw(ref Random rng, out Vector2 wind, out float wetness, out float cold)
        {
            float windy = rng.NextFloat();
            float speed = rng.NextFloat();
            float angle = rng.NextFloat() * 2f * Mathf.PI;
            float wet = rng.NextFloat();
            float wetAmount = rng.NextFloat();
            float chill = rng.NextFloat();
            float chillAmount = rng.NextFloat();

            wind = windy < WINDY_SHARE
                ? new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * (speed * MAX_FIELD_WIND)
                : Vector2.zero;
            wetness = wet < WET_SHARE ? Mathf.Lerp(0.2f, 1f, wetAmount) : 0f;
            cold = chill < COLD_SHARE ? chillAmount : 0f;
        }
    }

    /// <summary>Training: a new sky every snap, from a seeded stream of its own.</summary>
    public sealed class Systems_SeededConditionsSource : Systems_IConditionsSource
    {
        private const uint STREAM_OFFSET = 0x9E3779B9u;

        private readonly Systems_FieldConditions _conditions;
        private Random _rng;

        public Systems_SeededConditionsSource(Systems_FieldConditions conditions)
        {
            _conditions = conditions;
            uint seed = Systems_EpisodeSeed.Value ^ STREAM_OFFSET;
            _rng = new Random(seed == 0u ? 1u : seed);
        }

        public void NextSnap(in Systems_PlaySituation situation)
        {
            Systems_SkyDraw.Draw(ref _rng, out Vector2 wind, out float wetness, out float cold);
            _conditions.Set(wind, wetness, cold);
        }
    }

    /// <summary>
    /// A game: the stadium's sky (Systems_WeatherModel) once the weather system has
    /// one — live or seeded, as the broadcast settings say — and until then a sky
    /// drawn once from the game's seed, so a headless game plays in weather too.
    ///
    /// The wind is the stadium's: fixed to the ground, so the team with the ball
    /// has it at its back in one quarter and in its face in the next, and the two
    /// teams take turns. In the snap's frame — the offense always attacks +Y — that
    /// is a sign on its Y component.
    /// </summary>
    public sealed class Systems_WeatherConditionsSource : Systems_IConditionsSource
    {
        private const uint STREAM_OFFSET = 0x9E3779B9u;

        private readonly Systems_FieldConditions _conditions;
        private readonly Systems_GameModel _game;
        private readonly Systems_WeatherModel _weather;

        private readonly Vector2 _fallbackWind;
        private readonly float _fallbackWetness;
        private readonly float _fallbackCold;

        public Systems_WeatherConditionsSource(
            Systems_FieldConditions conditions, Systems_GameModel game, Systems_WeatherModel weather)
        {
            _conditions = conditions;
            _game = game;
            _weather = weather;

            uint seed = Systems_EpisodeSeed.Value ^ STREAM_OFFSET;
            Random rng = new Random(seed == 0u ? 1u : seed);
            Systems_SkyDraw.Draw(ref rng, out _fallbackWind, out _fallbackWetness, out _fallbackCold);
        }

        public void NextSnap(in Systems_PlaySituation situation)
        {
            Vector2 wind = _fallbackWind;
            float wetness = _fallbackWetness;
            float cold = _fallbackCold;

            if (_weather != null && _weather.IsReady)
            {
                wind = Systems_FieldConditions.WindFor(_weather.WindSpeedKmh, _weather.WindFromDegrees);
                wetness = Systems_FieldConditions.WetnessFor(_weather.Condition, _weather.Intensity);
                cold = Systems_FieldConditions.ColdFor(_weather.TemperatureCelsius);
            }

            // Home attacks the stadium's +Y end in odd quarters; the ends swap every
            // quarter, and the Away team attacks the other end.
            bool homeAttacksPlusY = (_game.Quarter % 2) == 1;
            bool offenseAttacksPlusY = (situation.Offense == Systems_TeamId.Home) == homeAttacksPlusY;

            if (!offenseAttacksPlusY)
            {
                wind = new Vector2(wind.x, -wind.y);
            }

            _conditions.Set(wind, wetness, cold);
        }
    }
}
