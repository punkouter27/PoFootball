namespace PoFootball.Views
{
    /// <summary>
    /// Lightweight zero-allocation xorshift32 PRNG shared across presentation VFX
    /// and particle systems (replaces duplicated per-view bit-mixing helpers).
    /// </summary>
    internal struct Systems_FastRng
    {
        private uint _state;

        public Systems_FastRng(uint seed)
        {
            _state = seed == 0u ? 0x6D2B79F5u : seed;
        }

        public uint NextUInt()
        {
            uint value = _state;
            value ^= value << 13;
            value ^= value >> 17;
            value ^= value << 5;
            _state = value == 0u ? 0x9E3779B9u : value;
            return _state;
        }

        public float Next01()
        {
            return (NextUInt() & 0x00FFFFFFu) / 16777216f;
        }

        public float Range(float min, float max)
        {
            return min + (Next01() * (max - min));
        }
    }
}
