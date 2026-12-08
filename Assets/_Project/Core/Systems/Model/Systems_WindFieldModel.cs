using UnityEngine;

namespace PoFootball.Models
{
    /// <summary>
    /// Live 2D Eulerian wind and player-wake velocity field across the stadium.
    /// Pure presentation state: sampled by VFX, Verlet cloth ribbons, and DSP wind audio.
    /// Never read by physics or ML-Agents policies.
    /// </summary>
    public sealed class Systems_WindFieldModel
    {
        public const int GRID_WIDTH = 32;
        public const int GRID_HEIGHT = 64;

        private readonly Vector2[] _velocity = new Vector2[GRID_WIDTH * GRID_HEIGHT];

        public Vector2 AmbientWind { get; private set; }
        public float GustFactor { get; private set; }
        public int Revision { get; private set; }

        public Vector2[] VelocityGrid => _velocity;

        public void SetAmbientWind(Vector2 ambientWind, float gustFactor)
        {
            AmbientWind = ambientWind;
            GustFactor = Mathf.Max(0f, gustFactor);
            Revision++;
        }

        public Vector2 SampleWorld(Vector2 worldPosition)
        {
            float normalizedX = Mathf.Clamp01(
                (worldPosition.x + Systems_FieldModel.HALF_WIDTH) / Systems_FieldModel.FIELD_WIDTH);
            float normalizedY = Mathf.Clamp01(
                (worldPosition.y + (Systems_FieldModel.TOTAL_LENGTH * 0.5f)) / Systems_FieldModel.TOTAL_LENGTH);

            float gridX = normalizedX * (GRID_WIDTH - 1);
            float gridY = normalizedY * (GRID_HEIGHT - 1);

            int x0 = Mathf.Clamp((int)gridX, 0, GRID_WIDTH - 1);
            int y0 = Mathf.Clamp((int)gridY, 0, GRID_HEIGHT - 1);
            int x1 = Mathf.Min(x0 + 1, GRID_WIDTH - 1);
            int y1 = Mathf.Min(y0 + 1, GRID_HEIGHT - 1);

            float fracX = gridX - x0;
            float fracY = gridY - y0;

            Vector2 v00 = _velocity[(y0 * GRID_WIDTH) + x0];
            Vector2 v10 = _velocity[(y0 * GRID_WIDTH) + x1];
            Vector2 v01 = _velocity[(y1 * GRID_WIDTH) + x0];
            Vector2 v11 = _velocity[(y1 * GRID_WIDTH) + x1];

            Vector2 bottom = Vector2.Lerp(v00, v10, fracX);
            Vector2 top = Vector2.Lerp(v01, v11, fracX);
            return Vector2.Lerp(bottom, top, fracY);
        }
    }
}
