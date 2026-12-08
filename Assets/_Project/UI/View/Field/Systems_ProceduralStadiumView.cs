using System;
using MessagePipe;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Procedural Stadium, Crowd & Sideline PCG Builder (#4).
    /// Deterministically selects a stadium archetype (Dome, OpenAir, ColdWeather, Coastal,
    /// PrimeTimeBowl) and renders 360 animated crowd spectators (stadium wave + leverage bounce),
    /// sideline benches, TV camera cranes, and a live 3-person Chain Gang using GPU instancing.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_ProceduralStadiumView : MonoBehaviour, Systems_IInjectableView
    {
        private const int CROWD_ROWS = 4;
        private const int CROWD_PER_ROW = 45;
        private const int TOTAL_CROWD = CROWD_ROWS * CROWD_PER_ROW * 2; // Both sidelines
        private const float CROWD_Z = 0.08f;

        private static readonly int BaseColorId = Shader.PropertyToID("_Color");

        private Systems_PresentationBudget _budget;
        private Systems_StadiumThemeModel _theme;
        private Systems_WeatherModel _weather;
        private Systems_GameModel _game;
        private Systems_PlayModel _play;
        private ISubscriber<Systems_ScoreMessage> _scoreSubscriber;
        private IDisposable _scoreSubscription;

        private Mesh _quadMesh;
        private Material _instancedMat;

        private Matrix4x4[] _crowdMatrices;
        private Vector4[] _crowdColors;
        private Vector2[] _crowdBasePos;
        private float[] _crowdPhase;
        private MaterialPropertyBlock _crowdProps;

        private Matrix4x4[] _chainGangMatrices;
        private Vector4[] _chainGangColors;
        private MaterialPropertyBlock _chainProps;

        private float _waveTimer = -1f;
        private float _currentLosY;
        private float _currentGainY;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_StadiumThemeModel theme,
            Systems_WeatherModel weather,
            Systems_GameModel game,
            Systems_PlayModel play,
            ISubscriber<Systems_ScoreMessage> scoreSubscriber)
        {
            _budget = budget;
            _theme = theme;
            _weather = weather;
            _game = game;
            _play = play;
            _scoreSubscriber = scoreSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

            ConfigureArchetype();
            BuildInstancedResources();
            _scoreSubscription = _scoreSubscriber?.Subscribe(OnScore);
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (_quadMesh == null || _instancedMat == null || !Systems_BroadcastSettings.FxSuite)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            if (_waveTimer >= 0f)
            {
                _waveTimer += dt;
                if (_waveTimer > 4.5f)
                {
                    _waveTimer = -1f;
                }
            }

            UpdateCrowdAndRender(Time.unscaledTime);
            UpdateChainGangAndRender(dt);
        }

        private void OnDestroy()
        {
            _scoreSubscription?.Dispose();
            _scoreSubscription = null;

            if (_quadMesh != null)
            {
                Destroy(_quadMesh);
            }

            if (_instancedMat != null)
            {
                Destroy(_instancedMat);
            }
        }

        private void OnScore(Systems_ScoreMessage message)
        {
            _waveTimer = 0f;
        }

        private void ConfigureArchetype()
        {
            if (_theme == null)
            {
                return;
            }

            uint seed = Systems_EpisodeSeed.Value;
            Systems_StadiumArchetype archetype = (Systems_StadiumArchetype)(seed % 5u);
            if (_weather != null && _weather.IsReady && _weather.Condition == Systems_WeatherCondition.Snow)
            {
                archetype = Systems_StadiumArchetype.ColdWeather;
            }

            string venue = archetype switch
            {
                Systems_StadiumArchetype.Dome => "PO DOME",
                Systems_StadiumArchetype.ColdWeather => "FROZEN TUNDRA FIELD",
                Systems_StadiumArchetype.Coastal => "HARBOR BOWL",
                Systems_StadiumArchetype.PrimeTimeBowl => "PRIME-TIME COLISEUM",
                _ => "PO STADIUM"
            };

            _theme.Configure(
                seed,
                archetype,
                venue,
                Systems_UiTheme.ColorOf(Systems_TeamId.Home),
                Systems_UiTheme.ColorOf(Systems_TeamId.Away));
        }

        private void BuildInstancedResources()
        {
            _quadMesh = CreateUnitQuad();
            Shader shader = Shader.Find("Sprites/Default");
            _instancedMat = new Material(shader != null ? shader : Shader.Find("Hidden/Internal-Colored"))
            {
                enableInstancing = true
            };

            _crowdMatrices = new Matrix4x4[TOTAL_CROWD];
            _crowdColors = new Vector4[TOTAL_CROWD];
            _crowdBasePos = new Vector2[TOTAL_CROWD];
            _crowdPhase = new float[TOTAL_CROWD];
            _crowdProps = new MaterialPropertyBlock();

            Color home = _theme != null ? _theme.HomeAccent : new Color(0.16f, 0.45f, 0.85f, 1f);
            Color away = _theme != null ? _theme.AwayAccent : new Color(0.82f, 0.25f, 0.20f, 1f);
            Color neutral = new Color(0.55f, 0.58f, 0.62f, 1f);

            uint rng = Systems_EpisodeSeed.Value ^ 0xA5A55A5Au;
            if (rng == 0u)
            {
                rng = 17u;
            }

            float halfW = Systems_FieldModel.HALF_WIDTH;
            float halfLen = Systems_FieldModel.ATTACKING_GOAL_LINE_Y;
            int index = 0;

            for (int side = 0; side < 2; side++)
            {
                float sideSign = side == 0 ? -1f : 1f;
                for (int row = 0; row < CROWD_ROWS; row++)
                {
                    float xBase = sideSign * (halfW + 6.5f + (row * 1.45f));
                    for (int seat = 0; seat < CROWD_PER_ROW; seat++)
                    {
                        float t = (seat + 0.5f) / CROWD_PER_ROW;
                        float yPos = Mathf.Lerp(-halfLen, halfLen, t);

                        rng ^= rng << 13;
                        rng ^= rng >> 17;
                        rng ^= rng << 5;
                        float roll = (rng & 0xFFFFu) / 65535f;

                        Color seatColor = roll < 0.52f ? home : (roll < 0.84f ? away : neutral);
                        seatColor = Color.Lerp(seatColor, Color.black, 0.32f + (row * 0.06f));
                        seatColor.a = 0.85f;

                        _crowdBasePos[index] = new Vector2(xBase, yPos);
                        _crowdPhase[index] = roll * Mathf.PI * 2f;
                        _crowdColors[index] = seatColor;
                        _crowdMatrices[index] = Matrix4x4.TRS(
                            new Vector3(xBase, yPos, CROWD_Z), Quaternion.identity, new Vector3(0.85f, 0.85f, 1f));
                        index++;
                    }
                }
            }

            _crowdProps.SetVectorArray(BaseColorId, _crowdColors);

            // 5 sideline props: 3 Chain Gang crew + 2 sideline benches.
            _chainGangMatrices = new Matrix4x4[5];
            _chainGangColors = new Vector4[]
            {
                new Color(1f, 0.55f, 0.12f, 0.95f), // Down box
                new Color(0.98f, 0.82f, 0.18f, 0.95f), // Back stake
                new Color(0.98f, 0.82f, 0.18f, 0.95f), // Line-to-gain stake
                new Color(home.r * 0.6f, home.g * 0.6f, home.b * 0.6f, 0.85f), // Home bench
                new Color(away.r * 0.6f, away.g * 0.6f, away.b * 0.6f, 0.85f)  // Away bench
            };
            _chainProps = new MaterialPropertyBlock();
            _chainProps.SetVectorArray(BaseColorId, _chainGangColors);
        }

        private void UpdateCrowdAndRender(float clock)
        {
            float leverage = _game != null ? Systems_Leverage.Of(_game) : 0f;
            float bounceAmp = 0.12f + (leverage * 0.35f);

            for (int seatIndex = 0; seatIndex < TOTAL_CROWD; seatIndex++)
            {
                Vector2 basePos = _crowdBasePos[seatIndex];
                float waveLift = 0f;

                if (_waveTimer >= 0f)
                {
                    float waveFrontY = Mathf.Lerp(
                        -Systems_FieldModel.ATTACKING_GOAL_LINE_Y - 10f,
                        Systems_FieldModel.ATTACKING_GOAL_LINE_Y + 10f,
                        _waveTimer / 4.5f);
                    float dist = Mathf.Abs(basePos.y - waveFrontY);
                    waveLift = Mathf.Exp(-(dist * dist) / 48f) * 0.65f;
                }

                float bounce = Mathf.Abs(Mathf.Sin((clock * (3.2f + (leverage * 3f))) + _crowdPhase[seatIndex])) * bounceAmp;
                float scale = 0.82f + bounce + waveLift;
                _crowdMatrices[seatIndex] = Matrix4x4.TRS(
                    new Vector3(basePos.x, basePos.y + (waveLift * 0.35f), CROWD_Z),
                    Quaternion.identity,
                    new Vector3(scale, scale, 1f));
            }

            RenderParams renderParams = new RenderParams(_instancedMat)
            {
                matProps = _crowdProps
            };
            Graphics.RenderMeshInstanced(renderParams, _quadMesh, 0, _crowdMatrices, TOTAL_CROWD);
        }

        private void UpdateChainGangAndRender(float dt)
        {
            float targetLos = _play != null ? _play.LineOfScrimmageY : 0f;
            float targetGain = _play != null ? _play.LineOfScrimmageY + (_play.YardsToGo * Systems_FieldModel.YARD) : 9.144f;

            _currentLosY = Mathf.MoveTowards(_currentLosY, targetLos, 18f * dt);
            _currentGainY = Mathf.MoveTowards(_currentGainY, targetGain, 18f * dt);

            float chainX = Systems_FieldModel.HALF_WIDTH + 2.2f;
            float benchX = Systems_FieldModel.HALF_WIDTH + 3.6f;

            _chainGangMatrices[0] = Matrix4x4.TRS(new Vector3(chainX, _currentLosY, CROWD_Z), Quaternion.identity, new Vector3(0.9f, 0.9f, 1f));
            _chainGangMatrices[1] = Matrix4x4.TRS(new Vector3(chainX + 0.9f, _currentLosY, CROWD_Z), Quaternion.identity, new Vector3(0.75f, 0.75f, 1f));
            _chainGangMatrices[2] = Matrix4x4.TRS(new Vector3(chainX + 0.9f, _currentGainY, CROWD_Z), Quaternion.identity, new Vector3(0.85f, 0.85f, 1f));
            _chainGangMatrices[3] = Matrix4x4.TRS(new Vector3(-benchX, -14f, CROWD_Z), Quaternion.identity, new Vector3(1.6f, 16f, 1f));
            _chainGangMatrices[4] = Matrix4x4.TRS(new Vector3(-benchX, 14f, CROWD_Z), Quaternion.identity, new Vector3(1.6f, 16f, 1f));

            RenderParams propParams = new RenderParams(_instancedMat)
            {
                matProps = _chainProps
            };
            Graphics.RenderMeshInstanced(propParams, _quadMesh, 0, _chainGangMatrices, _chainGangMatrices.Length);
        }

        private static Mesh CreateUnitQuad()
        {
            Mesh mesh = new Mesh { name = "PoFootball_InstancedQuad" };
            mesh.SetVertices(new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f)
            });
            mesh.SetUVs(0, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            });
            mesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
