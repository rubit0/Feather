using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Feather.Editor
{
    public class ScriptBuildCollector : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        private const string ResourcesFolder = "Assets/Feather/Resources/Feather";
        private const string ScriptsFolder = ResourcesFolder + "/Scripts";
        private const string ManifestPath = ResourcesFolder + "/ScriptManifest.asset";

        public void OnPreprocessBuild(BuildReport report)
        {
            CollectScriptsForPlayer();
        }

        public static void CollectScriptsForPlayer()
        {
            EnsureFolders();

            var guids = AssetDatabase.FindAssets("t:JavaScript", new[] { "Assets" });
            var originals = new List<JavaScript>();
            var collectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!(path.EndsWith(".js") || path.EndsWith(".jsu") || path.EndsWith(".jsfeather")))
                    continue;
                if (path.StartsWith(ScriptsFolder)) continue;

                var asset = AssetDatabase.LoadAssetAtPath<JavaScript>(path);
                if (asset == null || !asset.ExtendsJsBehaviour || !asset.TryGetMetadata(out var metadata, out _)) continue;
                originals.Add(asset);

                // Also write a Resources copy as JavaScript for player loading by name
                var destPath = $"{ScriptsFolder}/{asset.name}.asset";
                collectedPaths.Add(destPath);
                var copy = AssetDatabase.LoadAssetAtPath<JavaScript>(destPath);
                var isNew = copy == null;
                if (isNew)
                    copy = ScriptableObject.CreateInstance<JavaScript>();
                copy.SetImportData(asset.text, asset.ClassName, asset.ExtendsJsBehaviour, asset.ImportError, metadata);
                copy.name = asset.name;

                if (isNew)
                    AssetDatabase.CreateAsset(copy, destPath);
                else
                    EditorUtility.SetDirty(copy);
            }

            foreach (var guid in AssetDatabase.FindAssets(string.Empty, new[] { ScriptsFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var isGeneratedCopy =
                    (path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) &&
                     AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(JavaScript)) ||
                    path.EndsWith(".js.txt", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".jsu.txt", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".jsfeather.txt", StringComparison.OrdinalIgnoreCase);
                if (isGeneratedCopy && !collectedPaths.Contains(path) && !AssetDatabase.DeleteAsset(path))
                    throw new BuildFailedException($"[Feather] Could not remove obsolete player script: {path}");
            }

            var manifest = AssetDatabase.LoadAssetAtPath<ScriptManifest>(ManifestPath);
            if (manifest == null)
            {
                manifest = ScriptableObject.CreateInstance<ScriptManifest>();
                AssetDatabase.CreateAsset(manifest, ManifestPath);
            }

            manifest.scripts = originals.ToArray();
            EditorUtility.SetDirty(manifest);
            AssetDatabase.SaveAssets();

            Debug.Log($"[Feather] Collected {manifest.scripts.Length} JavaScript assets for player builds → {ManifestPath}");
        }

        private static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Feather"))
                AssetDatabase.CreateFolder("Assets", "Feather");
            if (!AssetDatabase.IsValidFolder("Assets/Feather/Resources"))
                AssetDatabase.CreateFolder("Assets/Feather", "Resources");
            if (!AssetDatabase.IsValidFolder(ResourcesFolder))
                AssetDatabase.CreateFolder("Assets/Feather/Resources", "Feather");
            if (!AssetDatabase.IsValidFolder(ScriptsFolder))
                AssetDatabase.CreateFolder(ResourcesFolder, "Scripts");
        }
    }
}
