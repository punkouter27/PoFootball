using System;

namespace PoFootball.Models
{
    /// <summary>
    /// One validated play entry inside a custom JSON playbook.
    /// </summary>
    [Serializable]
    public sealed class Systems_CustomPlayEntry
    {
        public string Name = string.Empty;
        public string BasePlayCall = "Pass";
        public string Formation = "Shotgun";
        public float AggressionWeight = 1f;
    }
}
