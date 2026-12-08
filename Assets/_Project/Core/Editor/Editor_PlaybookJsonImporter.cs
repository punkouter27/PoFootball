using System.Collections.Generic;
using System.IO;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace PoFootball.EditorTools
{
    /// <summary>
    /// Custom ScriptedImporter validating *.pofootball JSON playbooks and rosters
    /// at import time against Systems_PlaybookJsonCodec rules.
    /// </summary>
    [ScriptedImporter(1, "pofootball")]
    internal sealed class Editor_PlaybookJsonImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext ctx)
        {
            string rawJson = File.ReadAllText(ctx.assetPath);
            if (!Systems_PlaybookJsonCodec.TryDeserializeAndValidate(
                    rawJson, out Systems_CustomPlaybookData _, out List<string> errors))
            {
                for (int errorIndex = 0; errorIndex < errors.Count; errorIndex++)
                {
                    ctx.LogImportError($"[PoFootball Playbook] {ctx.assetPath}: {errors[errorIndex]}");
                }
            }

            TextAsset asset = new TextAsset(rawJson)
            {
                name = Path.GetFileNameWithoutExtension(ctx.assetPath)
            };
            ctx.AddObjectToAsset("playbook", asset);
            ctx.SetMainObject(asset);
        }

        [MenuItem("Tools/PoFootball/Pipeline/Export Sample Custom Playbook")]
        private static void ExportSamplePlaybook()
        {
            string targetPath = "Assets/_Project/Data/Resources/SamplePlaybook.pofootball";
            string directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            Systems_CustomPlaybookData sample = Systems_PlaybookJsonCodec.CreateDefaultSample();
            File.WriteAllText(targetPath, Systems_PlaybookJsonCodec.Serialize(sample));
            AssetDatabase.Refresh();
            Debug.Log($"[PoFootball] Exported schema-validated sample playbook to {targetPath}.");
        }
    }
}
