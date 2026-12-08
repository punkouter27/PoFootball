using System;
using System.IO;
using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Persists the player's season record, win streak, custom team labels, and
    /// QB Challenge history across sessions on Desktop, Android, and WebGL.
    /// </summary>
    public sealed class Systems_SeasonPersistence
    {
        private const string PREFS_KEY = "PoFootball.SeasonRecord.v1";
        private const string FILE_NAME = "season_record.json";

        private Systems_SeasonRecord _record;
        private bool _loaded;

        public Systems_SeasonRecord Current
        {
            get
            {
                EnsureLoaded();
                return _record;
            }
        }

        public void RecordCompletedGame(int homeScore, int awayScore)
        {
            EnsureLoaded();
            _record.RecordGame(homeScore, awayScore);
            Save();
        }

        public void RecordQbChallenge(int points)
        {
            EnsureLoaded();
            _record.RecordQbChallenge(points);
            Save();
        }

        public void ApplyCustomIdentity(string homeName, string awayName, string playbookName)
        {
            EnsureLoaded();

            if (!string.IsNullOrWhiteSpace(homeName))
            {
                _record.CustomHomeName = homeName.Trim().ToUpperInvariant();
            }

            if (!string.IsNullOrWhiteSpace(awayName))
            {
                _record.CustomAwayName = awayName.Trim().ToUpperInvariant();
            }

            if (!string.IsNullOrWhiteSpace(playbookName))
            {
                _record.ActivePlaybookName = playbookName.Trim();
            }

            Save();
        }

        public void ResetSeason()
        {
            _record = new Systems_SeasonRecord();
            _loaded = true;
            Save();
        }

        public string FormatRecordBadge()
        {
            EnsureLoaded();
            if (_record.GamesPlayed == 0)
            {
                return "SEASON 0-0";
            }

            string baseRecord = _record.Ties > 0
                ? $"SEASON {_record.Wins}-{_record.Losses}-{_record.Ties}"
                : $"SEASON {_record.Wins}-{_record.Losses}";

            if (_record.CurrentStreak >= 2)
            {
                return $"{baseRecord} · W{_record.CurrentStreak}";
            }

            if (_record.CurrentStreak <= -2)
            {
                return $"{baseRecord} · L{-_record.CurrentStreak}";
            }

            return baseRecord;
        }

        private void EnsureLoaded()
        {
            if (_loaded)
            {
                return;
            }

            _loaded = true;
            string json = ReadJson();

            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    Systems_SeasonRecord parsed = JsonUtility.FromJson<Systems_SeasonRecord>(json);
                    if (parsed != null)
                    {
                        _record = parsed;
                        return;
                    }
                }
                catch (Exception)
                {
                    // Corrupted local record falls back cleanly to a fresh season.
                }
            }

            _record = new Systems_SeasonRecord();
        }

        private void Save()
        {
            string json = JsonUtility.ToJson(_record);
            PlayerPrefs.SetString(PREFS_KEY, json);
            PlayerPrefs.Save();

#if !UNITY_WEBGL
            try
            {
                string path = Path.Combine(Application.persistentDataPath, FILE_NAME);
                File.WriteAllText(path, json);
            }
            catch (Exception)
            {
                // PlayerPrefs already persisted the state.
            }
#endif
        }

        private static string ReadJson()
        {
#if !UNITY_WEBGL
            try
            {
                string path = Path.Combine(Application.persistentDataPath, FILE_NAME);
                if (File.Exists(path))
                {
                    return File.ReadAllText(path);
                }
            }
            catch (Exception)
            {
                // Fall back to PlayerPrefs.
            }
#endif
            return PlayerPrefs.GetString(PREFS_KEY, string.Empty);
        }
    }
}
