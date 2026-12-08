using System;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using UnityEngine.Networking;

namespace PoFootball.Views
{
    /// <summary>
    /// Tiered Post-Game AI Scouting Report service (#20).
    /// Always generates a zero-latency, zero-cost local tactical breakdown first from
    /// tendency memory, matchup confidence, spatial heat, and Next-Gen Stats.
    /// Optionally supports an opt-in seed-cached Azure AI Foundry / Azure OpenAI
    /// mini endpoint (strictly off unless configured — zero surprise cloud API spend).
    /// Equivalent to UE 5.8 local Phi-4 ONNX + FHttpModule &amp; .NET 10 WebLLM + Azure Fn.
    /// </summary>
    public sealed class Systems_ScoutingReportService
    {
        private const string AZURE_ENDPOINT_PREF = "PoFootball.Azure.ScoutingEndpoint";

        public string BuildLocalReport(
            int homeScore,
            int awayScore,
            Systems_PlayTendencyMemory tendencies,
            Systems_MatchupConfidenceLedger matchups,
            Systems_SpatialHeatMemory heat,
            Systems_NextGenStatsModel nextGen,
            Systems_DriveGoalPlanner drivePlanner)
        {
            StringBuilder sb = new StringBuilder(180);

            string verdict = homeScore == awayScore
                ? "Deadlock finish."
                : (homeScore > awayScore
                    ? $"Home took control ({homeScore}-{awayScore})."
                    : $"Away dictated tempo ({awayScore}-{homeScore}).");
            sb.Append(verdict);

            if (tendencies != null && tendencies.Count > 0)
            {
                int runPct = Mathf.RoundToInt(tendencies.RecentRunRate(12) * 100f);
                sb.Append($" Run/Pass mix: {runPct}% run.");
            }

            if (nextGen != null && nextGen.PassAttempts > 0)
            {
                sb.Append($" CPOE {nextGen.Cpoe:+0.0;-0.0;0.0}% · RYOE {nextGen.Ryoe:+0.0;-0.0;0.0} yd.");
            }

            if (matchups != null)
            {
                int hotSlot = matchups.FindHottestSlot(0, 11, out float conf);
                if (hotSlot >= 0 && conf >= 0.60f)
                {
                    sb.Append($" Hot mismatch: slot #{hotSlot} ({Mathf.RoundToInt(conf * 100f)}%).");
                }
            }

            if (heat != null)
            {
                int softZone = heat.FindWeakestDefenseCell(out float peak);
                if (peak > 0.2f)
                {
                    sb.Append($" Vulnerable zone #{softZone}.");
                }
            }

            if (drivePlanner != null)
            {
                sb.Append($" Closing posture: {drivePlanner.CurrentGoal}.");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Optional opt-in Azure AI Foundry / Azure Static Web Apps managed Function call,
        /// cached by game seed so cloud spend is bounded to at most one mini completion.
        /// Returns null immediately when no Azure endpoint is configured.
        /// </summary>
        public async UniTask<string> TryRequestAzureSummaryAsync(
            uint gameSeed,
            string localSummary,
            CancellationToken cancellationToken)
        {
            string endpoint = PlayerPrefs.GetString(AZURE_ENDPOINT_PREF, string.Empty);
            if (string.IsNullOrWhiteSpace(endpoint) || !endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string payload = JsonUtility.ToJson(new AzureScoutRequest
            {
                seed = gameSeed,
                summary = localSummary
            });

            using (UnityWebRequest request = new UnityWebRequest(endpoint, UnityWebRequest.kHttpVerbPOST))
            {
                byte[] body = Encoding.UTF8.GetBytes(payload);
                request.uploadHandler = new UploadHandlerRaw(body);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.timeout = 5;

                try
                {
                    await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken);
                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        return request.downloadHandler.text;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    // Local report already rendered — never interrupt the player on network error.
                }
            }

            return null;
        }

        [Serializable]
        private struct AzureScoutRequest
        {
            public uint seed;
            public string summary;
        }
    }
}
