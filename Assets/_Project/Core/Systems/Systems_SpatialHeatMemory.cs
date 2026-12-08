using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Compressed 8x4 (32-float = 128-byte) decayed spatial coverage & sack heat memory (#15).
    /// Records where completions and defensive stops occur across the field so AI
    /// play-calling and scouting reports recognize vulnerable zones at near-zero RAM cost.
    /// Equivalent to UE 5.8 TStaticArray&lt;float, 32&gt; &amp; .NET 10 float[32] JSInterop grid.
    /// </summary>
    public sealed class Systems_SpatialHeatMemory
    {
        public const int COLUMNS = 4;
        public const int ROWS = 8;
        public const int CELLS = COLUMNS * ROWS;

        private readonly float[] _cells = new float[CELLS];

        public void Clear()
        {
            for (int index = 0; index < CELLS; index++)
            {
                _cells[index] = 0f;
            }
        }

        public void Decay(float factor = 0.88f)
        {
            float clamped = Mathf.Clamp01(factor);
            for (int index = 0; index < CELLS; index++)
            {
                _cells[index] *= clamped;
            }
        }

        public void StampWorld(Vector2 worldPosition, float deltaHeat)
        {
            int idx = WorldToCell(worldPosition);
            _cells[idx] = Mathf.Clamp(_cells[idx] + deltaHeat, -1f, 1f);
        }

        public float SampleWorld(Vector2 worldPosition)
        {
            return _cells[WorldToCell(worldPosition)];
        }

        public int FindWeakestDefenseCell(out float peakHeat)
        {
            peakHeat = float.MinValue;
            int best = 0;
            for (int index = 0; index < CELLS; index++)
            {
                if (_cells[index] > peakHeat)
                {
                    peakHeat = _cells[index];
                    best = index;
                }
            }

            return best;
        }

        private static int WorldToCell(Vector2 world)
        {
            float nx = Mathf.Clamp01((world.x + Systems_FieldModel.HALF_WIDTH) / Systems_FieldModel.FIELD_WIDTH);
            float ny = Mathf.Clamp01((world.y + Systems_FieldModel.ATTACKING_GOAL_LINE_Y) / Systems_FieldModel.PLAYING_LENGTH);

            int col = Mathf.Clamp((int)(nx * COLUMNS), 0, COLUMNS - 1);
            int row = Mathf.Clamp((int)(ny * ROWS), 0, ROWS - 1);
            return (row * COLUMNS) + col;
        }
    }
}
