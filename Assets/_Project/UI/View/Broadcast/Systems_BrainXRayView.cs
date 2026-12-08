using System.Collections.Generic;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Interactive "Brain X-Ray" RL policy visualizer (#17).
    /// Draws the inspected player's 7 perception ray cones directly on the turf and
    /// presents a compact non-scrolling runtime UI Toolkit card in the lower thumb zone
    /// showing Brain (ONNX vs. HEURISTIC), Role, and live action distribution bars.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_BrainXRayView : Systems_ScreenView, Systems_IInjectableView
    {
        private const float PANEL_SORT_ORDER = -5f;
        private const float LAYER_Z = -0.10f;

        private Systems_PresentationBudget _budget;
        private Systems_BrainXRayModel _xray;
        private Systems_BallModel _ball;
        private Systems_PlayerRegistry _registry;

        private VisualElement _card;
        private Label _titleLabel;
        private Label _brainLabel;
        private readonly Label[] _barLabels = new Label[Systems_BrainXRayModel.MAX_ACTION_BARS];
        private readonly VisualElement[] _barFills = new VisualElement[Systems_BrainXRayModel.MAX_ACTION_BARS];

        private Mesh _rayMesh;
        private MeshRenderer _rayRenderer;
        private Material _rayMaterial;
        private readonly List<Vector3> _verts = new List<Vector3>(128);
        private readonly List<Color> _cols = new List<Color>(128);
        private readonly List<int> _tris = new List<int>(256);

        private int _lastRevision = -1;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_BrainXRayModel xray,
            Systems_BallModel ball,
            Systems_PlayerRegistry registry)
        {
            _budget = budget;
            _xray = xray;
            _ball = ball;
            _registry = registry;
        }

        protected override void Awake()
        {
            base.Awake();
            if (TryGetComponent(out UIDocument document))
            {
                document.sortingOrder = PANEL_SORT_ORDER;
            }
        }

        protected override void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled || _xray == null)
            {
                enabled = false;
                return;
            }

            BuildRayRenderer();
            base.Start();
        }

        protected override void BuildUi()
        {
            VisualElement layer = Systems_UiTheme.Layer();
            Root.Add(layer);

            _card = Systems_UiTheme.Column();
            _card.name = "BrainXRayCard";
            _card.style.position = Position.Absolute;
            _card.style.left = Systems_UiTheme.SPACE_M;
            _card.style.bottom = Systems_HudLayout.CARD_DOCK_BOTTOM + 76;
            _card.style.width = 290;
            _card.style.backgroundColor = Systems_UiTheme.SurfaceOverField;
            Systems_UiTheme.SetPadding(_card, Systems_UiTheme.SPACE_S, Systems_UiTheme.SPACE_M);
            Systems_UiTheme.SetRadius(_card, Systems_UiTheme.RADIUS);
            Systems_UiTheme.ApplyElevation(_card);

            VisualElement header = Systems_UiTheme.Row();
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.alignItems = Align.Center;

            _titleLabel = Systems_UiTheme.Text(
                "BRAIN X-RAY", Systems_UiTheme.TEXT_CAPTION, Systems_UiTheme.Accent, FontStyle.Bold);
            header.Add(_titleLabel);

            Button nextBtn = Systems_UiTheme.Button("NEXT", Systems_UiTheme.SurfaceRaised, CycleSlot);
            nextBtn.style.color = Systems_UiTheme.TextPrimary;
            nextBtn.style.fontSize = Systems_UiTheme.TEXT_CAPTION - 2;
            nextBtn.style.minHeight = 32;
            nextBtn.style.height = 32;
            Systems_UiTheme.SetPadding(nextBtn, 2, Systems_UiTheme.SPACE_S);
            header.Add(nextBtn);

            _card.Add(header);

            _brainLabel = Systems_UiTheme.Text(
                "HEURISTIC", Systems_UiTheme.TEXT_CAPTION - 2, Systems_UiTheme.TextMuted);
            _brainLabel.style.marginBottom = Systems_UiTheme.SPACE_XS;
            _card.Add(_brainLabel);

            for (int index = 0; index < Systems_BrainXRayModel.MAX_ACTION_BARS; index++)
            {
                VisualElement row = Systems_UiTheme.Row();
                row.style.alignItems = Align.Center;
                row.style.marginBottom = 3;
                row.pickingMode = PickingMode.Ignore;

                Label lbl = Systems_UiTheme.Text(
                    string.Empty, Systems_UiTheme.TEXT_CAPTION - 3, Systems_UiTheme.TextPrimary);
                lbl.style.width = 96;
                lbl.pickingMode = PickingMode.Ignore;
                _barLabels[index] = lbl;

                VisualElement track = new VisualElement();
                track.style.flexGrow = 1f;
                track.style.height = 8;
                track.style.backgroundColor = Systems_UiTheme.SurfaceScrim;
                Systems_UiTheme.SetRadius(track, 3);
                track.pickingMode = PickingMode.Ignore;

                VisualElement fill = new VisualElement();
                fill.style.height = Length.Percent(100f);
                fill.style.backgroundColor = Systems_UiTheme.Accent;
                Systems_UiTheme.SetRadius(fill, 3);
                fill.pickingMode = PickingMode.Ignore;
                Systems_UiMotion.ConfigureScaleXBar(fill);
                Systems_UiMotion.SetScaleX(fill, 0f);
                _barFills[index] = fill;

                track.Add(fill);
                row.Add(lbl);
                row.Add(track);
                _card.Add(row);
            }

            _card.style.display = DisplayStyle.None;
            layer.Add(_card);
        }

        protected override void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();
            base.Update();

            if (!IsBuilt || _xray == null)
            {
                return;
            }

            bool active = Systems_BroadcastSettings.BrainXRay;
            if (!active)
            {
                if (_xray.InspectedSlot >= 0)
                {
                    _xray.SelectSlot(-1);
                }

                _card.style.display = DisplayStyle.None;
                if (_rayRenderer != null)
                {
                    _rayRenderer.enabled = false;
                }

                return;
            }

            if (_xray.InspectedSlot < 0)
            {
                int initialSlot = (_ball != null && _ball.CarrierId >= 0) ? _ball.CarrierId : 8;
                _xray.SelectSlot(initialSlot);
            }

            _card.style.display = DisplayStyle.Flex;

            if (_xray.HasSnapshot && _xray.Revision != _lastRevision)
            {
                _lastRevision = _xray.Revision;
                RefreshCard();
                RebuildRays();
            }
        }

        private void OnDestroy()
        {
            if (_rayMesh != null)
            {
                Destroy(_rayMesh);
            }

            if (_rayMaterial != null)
            {
                Destroy(_rayMaterial);
            }
        }

        private void CycleSlot()
        {
            if (_xray == null)
            {
                return;
            }

            int next = (_xray.InspectedSlot + 1) % Systems_PlayerRegistry.CAPACITY;
            _xray.SelectSlot(next);
        }

        private void RefreshCard()
        {
            _titleLabel.text = $"X-RAY · {_xray.Role.ToString().ToUpperInvariant()}";
            _brainLabel.text = _xray.IsNeuralPolicy
                ? "ONNX · " + _xray.BrainLabel
                : _xray.BrainLabel;

            for (int index = 0; index < Systems_BrainXRayModel.MAX_ACTION_BARS; index++)
            {
                if (index < _xray.ActionCount)
                {
                    _barLabels[index].text = _xray.GetActionLabel(index);
                    Systems_UiMotion.SetScaleX(_barFills[index], _xray.GetActionProbability(index));
                }
                else
                {
                    _barLabels[index].text = string.Empty;
                    Systems_UiMotion.SetScaleX(_barFills[index], 0f);
                }
            }
        }

        private void RebuildRays()
        {
            if (_rayMesh == null || _rayRenderer == null)
            {
                return;
            }

            _verts.Clear();
            _cols.Clear();
            _tris.Clear();

            Vector2 origin = _xray.PlayerPosition;
            for (int rayIndex = 0; rayIndex < _xray.RayCount; rayIndex++)
            {
                Vector2 dir = _xray.GetRayDirection(rayIndex);
                float dist = _xray.GetRayHitDistance(rayIndex);
                bool hitClose = dist < 6.5f;
                Color rayColor = hitClose
                    ? new Color(1f, 0.32f, 0.24f, 0.65f)
                    : new Color(0.24f, 0.92f, 0.88f, 0.35f);

                AppendRay(origin, origin + (dir * dist), 0.08f, rayColor);
            }

            _rayRenderer.enabled = _verts.Count > 0;
            if (_verts.Count > 0)
            {
                _rayMesh.Clear();
                _rayMesh.SetVertices(_verts);
                _rayMesh.SetColors(_cols);
                _rayMesh.SetTriangles(_tris, 0);
            }
        }

        private void AppendRay(Vector2 start, Vector2 end, float halfWidth, Color color)
        {
            Vector2 delta = end - start;
            if (delta.sqrMagnitude < 1e-4f)
            {
                return;
            }

            Vector2 perp = new Vector2(-delta.y, delta.x).normalized * halfWidth;
            int v = _verts.Count;

            _verts.Add(new Vector3(start.x - perp.x, start.y - perp.y, LAYER_Z));
            _verts.Add(new Vector3(start.x + perp.x, start.y + perp.y, LAYER_Z));
            _verts.Add(new Vector3(end.x + perp.x, end.y + perp.y, LAYER_Z));
            _verts.Add(new Vector3(end.x - perp.x, end.y - perp.y, LAYER_Z));

            Color tipColor = color;
            tipColor.a *= 0.25f;
            _cols.Add(color);
            _cols.Add(color);
            _cols.Add(tipColor);
            _cols.Add(tipColor);

            _tris.Add(v);
            _tris.Add(v + 2);
            _tris.Add(v + 1);
            _tris.Add(v);
            _tris.Add(v + 3);
            _tris.Add(v + 2);
        }

        private void BuildRayRenderer()
        {
            Systems_OverlayMeshFactory.CreateDynamicLayer(
                transform,
                "BrainXRayRays",
                "PoFootball_BrainXRayMesh",
                5,
                out _rayMesh,
                out _rayRenderer,
                out _rayMaterial);
            _rayRenderer.enabled = false;
        }
    }
}
