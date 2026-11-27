using System.IO;
using Feather.Analysis;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace Feather.Editor
{
    [ScriptedImporter(7, new[] { "js", "jsu", "jsfeather" }, overrideExts: new[] { "js" }, importQueueOffset: -1000)]
    public class JavaScriptImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext ctx)
        {
            var scriptContent = File.ReadAllText(ctx.assetPath);
            var jsAsset = ScriptableObject.CreateInstance<JavaScript>();

            string className = Path.GetFileNameWithoutExtension(ctx.assetPath);
            var extends = false;
            string importError = null;

            if (!Analyzer.TryAnalyze(scriptContent, out var meta, out var error, allowHelpers: true))
            {
                importError = error;
                Debug.LogWarning($"[Feather] {ctx.assetPath}: {error}");
            }
            else if (!Analyzer.HasJSBehaviour(meta))
            {
                className = meta.Class?.Name ?? className;
            }
            else
            {
                className = meta.Class.Name;
                extends = true;
                var fileName = Path.GetFileNameWithoutExtension(ctx.assetPath);
                if (!Analyzer.ClassNameMatchesAsset(meta, fileName))
                {
                    Debug.LogWarning(
                        $"[Feather] {ctx.assetPath}: class '{meta.Class.Name}' does not match file name '{fileName}'.");
                }
            }

            jsAsset.SetImportData(scriptContent, className, extends, importError, meta);
            jsAsset.name = Path.GetFileNameWithoutExtension(ctx.assetPath);

            var icon = FeatherEditorIcons.JsScriptIcon;
            ctx.AddObjectToAsset("JavaScript", jsAsset, icon);
            ctx.SetMainObject(jsAsset);
        }
    }
}
