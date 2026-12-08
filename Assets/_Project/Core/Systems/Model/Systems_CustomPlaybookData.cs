using System;
using System.Collections.Generic;

namespace PoFootball.Models
{
    /// <summary>
    /// Schema-validated DTO for importing/exporting custom teams, rosters, and playbooks
    /// from JSON (*.pofootball.json) without touching fixed ML-Agents contract constants.
    /// </summary>
    [Serializable]
    public sealed class Systems_CustomPlaybookData
    {
        public int SchemaVersion = 1;
        public string PlaybookName = "Custom Pro Set";
        public string HomeTeamName = "HOME";
        public string AwayTeamName = "AWAY";
        public string HomeColorHex = "#21538B";
        public string AwayColorHex = "#7A2D27";
        public List<Systems_CustomPlayEntry> Plays = new List<Systems_CustomPlayEntry>();
    }
}
