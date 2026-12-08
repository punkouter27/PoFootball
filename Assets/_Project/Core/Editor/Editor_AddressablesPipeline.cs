using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace PoFootball.EditorTools
{
    /// <summary>
    /// Automated Unity Addressables pipeline for promoted ML-Agents brain packs
    /// and stadium theme assets, plus an audit for unreferenced art textures.
    /// </summary>
    internal static class Editor_AddressablesPipeline
    {
        private const string RL_MODELS_ROOT = "Assets/_Project/RL_Models";
        private const string BRAIN_PACK_GROUP = "PoFootball_BrainPacks";
        private const string THEME_PACK_GROUP = "PoFootball_ThemePacks";

        [MenuItem("Tools/PoFootball/Pipeline/Sync Addressables Brain Packs")]
        internal static void SyncBrainPacks()
        {
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                settings = AddressableAssetSettingsDefaultObject.GetSettings(create: true);
            }

            if (settings == null)
            {
                Debug.LogWarning("[PoFootball] Addressables settings unavailable.");
                return;
            }

            AddressableAssetGroup brainGroup = EnsureGroup(settings, BRAIN_PACK_GROUP);
            EnsureGroup(settings, THEME_PACK_GROUP);

            int syncedCount = 0;
            if (Directory.Exists(RL_MODELS_ROOT))
            {
                string[] onnxFiles = Directory.GetFiles(RL_MODELS_ROOT, "*.onnx", SearchOption.AllDirectories);
                for (int fileIndex = 0; fileIndex < onnxFiles.Length; fileIndex++)
                {
                    string assetPath = onnxFiles[fileIndex].Replace('\\', '/');
                    string guid = AssetDatabase.AssetPathToGUID(assetPath);
                    if (string.IsNullOrEmpty(guid))
                    {
                        continue;
                    }

                    AddressableAssetEntry entry = settings.CreateOrMoveEntry(guid, brainGroup, readOnly: false, postEvent: false);
                    string relative = assetPath.Substring(RL_MODELS_ROOT.Length).TrimStart('/');
                    entry.address = "brains/" + Path.ChangeExtension(relative, null);
                    entry.SetLabel("brain-pack", enable: true, postEvent: false);
                    syncedCount++;
                }
            }

            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, true);
            AssetDatabase.SaveAssets();
            Debug.Log($"[PoFootball] Synced {syncedCount} ONNX brain(s) into Addressables group '{BRAIN_PACK_GROUP}'.");
        }

        [MenuItem("Tools/PoFootball/Pipeline/Audit Unreferenced Art Assets")]
        internal static void AuditUnreferencedArt()
        {
            string[] textureGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" });
            HashSet<string> referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string[] scenePaths =
            {
                "Assets/_Project/Scenes/SCN_MENU.unity",
                "Assets/_Project/Scenes/SCN_GAME.unity",
                "Assets/_Project/Scenes/SCN_TRAIN_FOOTBALL.unity"
            };

            string[] dependencies = AssetDatabase.GetDependencies(scenePaths, recursive: true);
            for (int depIndex = 0; depIndex < dependencies.Length; depIndex++)
            {
                referenced.Add(dependencies[depIndex]);
            }

            int unusedCount = 0;
            for (int texIndex = 0; texIndex < textureGuids.Length; texIndex++)
            {
                string path = AssetDatabase.GUIDToAssetPath(textureGuids[texIndex]);
                if (path.Contains("/Resources/") || path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!referenced.Contains(path))
                {
                    unusedCount++;
                }
            }

            Debug.Log(
                $"[PoFootball] Art audit complete: {textureGuids.Length} textures scanned, "
                + $"{unusedCount} unreferenced outside Resources (safe candidates for Addressables or pruning).");
        }

        private static AddressableAssetGroup EnsureGroup(AddressableAssetSettings settings, string groupName)
        {
            AddressableAssetGroup group = settings.FindGroup(groupName);
            if (group != null)
            {
                return group;
            }

            group = settings.CreateGroup(
                groupName,
                setAsDefaultGroup: false,
                readOnly: false,
                postEvent: false,
                schemasToCopy: null,
                typeof(BundledAssetGroupSchema),
                typeof(ContentUpdateGroupSchema));

            return group;
        }
    }
}
