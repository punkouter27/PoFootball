using System;
using System.Collections.Generic;
using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Strict schema validator and JSON codec for custom teams, jerseys, and playbooks.
    /// Ensures imported playbooks only reference legal Systems_PlayCall and
    /// Systems_OffensiveFormation values and valid hex colors.
    /// </summary>
    public sealed class Systems_PlaybookJsonCodec
    {
        public const int CURRENT_SCHEMA_VERSION = 1;
        public const float MIN_WEIGHT = 0.05f;
        public const float MAX_WEIGHT = 5f;

        public Systems_CustomPlaybookData ActivePlaybook { get; private set; }

        public static bool TryDeserializeAndValidate(
            string json,
            out Systems_CustomPlaybookData data,
            out List<string> errors)
        {
            errors = new List<string>();
            data = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                errors.Add("Playbook JSON is empty.");
                return false;
            }

            try
            {
                data = JsonUtility.FromJson<Systems_CustomPlaybookData>(json);
            }
            catch (Exception exception)
            {
                errors.Add("Invalid JSON syntax: " + exception.Message);
                return false;
            }

            if (data == null)
            {
                errors.Add("JSON did not decode into a custom playbook.");
                return false;
            }

            return Validate(data, errors);
        }

        public static bool Validate(Systems_CustomPlaybookData data, List<string> errors)
        {
            if (data == null)
            {
                errors.Add("Playbook object is null.");
                return false;
            }

            if (data.SchemaVersion != CURRENT_SCHEMA_VERSION)
            {
                errors.Add($"Unsupported schemaVersion {data.SchemaVersion}; expected {CURRENT_SCHEMA_VERSION}.");
            }

            if (string.IsNullOrWhiteSpace(data.PlaybookName))
            {
                errors.Add("PlaybookName is required.");
            }

            if (!ColorUtility.TryParseHtmlString(data.HomeColorHex, out Color _))
            {
                errors.Add($"Invalid HomeColorHex '{data.HomeColorHex}'.");
            }

            if (!ColorUtility.TryParseHtmlString(data.AwayColorHex, out Color _))
            {
                errors.Add($"Invalid AwayColorHex '{data.AwayColorHex}'.");
            }

            if (data.Plays == null || data.Plays.Count == 0)
            {
                errors.Add("Playbook must define at least one play.");
                return false;
            }

            for (int playIndex = 0; playIndex < data.Plays.Count; playIndex++)
            {
                Systems_CustomPlayEntry entry = data.Plays[playIndex];
                if (entry == null)
                {
                    errors.Add($"Plays[{playIndex}] is null.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.Name))
                {
                    errors.Add($"Plays[{playIndex}] is missing a Name.");
                }

                if (!Enum.TryParse(entry.BasePlayCall, ignoreCase: true, out Systems_PlayCall _))
                {
                    errors.Add($"Plays[{playIndex}] has unknown BasePlayCall '{entry.BasePlayCall}'.");
                }

                if (!Enum.TryParse(entry.Formation, ignoreCase: true, out Systems_OffensiveFormation _))
                {
                    errors.Add($"Plays[{playIndex}] has unknown Formation '{entry.Formation}'.");
                }

                if (entry.AggressionWeight < MIN_WEIGHT || entry.AggressionWeight > MAX_WEIGHT)
                {
                    errors.Add(
                        $"Plays[{playIndex}] AggressionWeight {entry.AggressionWeight} outside [{MIN_WEIGHT}, {MAX_WEIGHT}].");
                }
            }

            return errors.Count == 0;
        }

        public static string Serialize(Systems_CustomPlaybookData data)
        {
            return JsonUtility.ToJson(data, prettyPrint: true);
        }

        public static Systems_CustomPlaybookData CreateDefaultSample()
        {
            Systems_CustomPlaybookData sample = new Systems_CustomPlaybookData
            {
                SchemaVersion = CURRENT_SCHEMA_VERSION,
                PlaybookName = "PoFootball Pro Attack",
                HomeTeamName = "COBALT",
                AwayTeamName = "CRIMSON",
                HomeColorHex = "#21538B",
                AwayColorHex = "#7A2D27",
                Plays = new List<Systems_CustomPlayEntry>
                {
                    new Systems_CustomPlayEntry
                    {
                        Name = "Quick Slants",
                        BasePlayCall = Systems_PlayCall.Pass.ToString(),
                        Formation = Systems_OffensiveFormation.Singleback.ToString(),
                        AggressionWeight = 1.2f
                    },
                    new Systems_CustomPlayEntry
                    {
                        Name = "Power Inside",
                        BasePlayCall = Systems_PlayCall.HandoffHalfback.ToString(),
                        Formation = Systems_OffensiveFormation.ProI.ToString(),
                        AggressionWeight = 1.0f
                    },
                    new Systems_CustomPlayEntry
                    {
                        Name = "Deep Post Shot",
                        BasePlayCall = Systems_PlayCall.PassDeep.ToString(),
                        Formation = Systems_OffensiveFormation.Shotgun.ToString(),
                        AggressionWeight = 1.4f
                    }
                }
            };

            return sample;
        }

        public bool TryLoadActive(string json, out List<string> errors)
        {
            if (TryDeserializeAndValidate(json, out Systems_CustomPlaybookData parsed, out errors))
            {
                ActivePlaybook = parsed;
                return true;
            }

            return false;
        }
    }
}
