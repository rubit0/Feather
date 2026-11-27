using System;
using System.Collections.Generic;
using System.Linq;
using Feather.Analysis;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Feather.Editor
{
    [InitializeOnLoad]
    internal sealed class ScriptSchemaUpdater : AssetPostprocessor
    {
        private static readonly HashSet<string> ChangedScripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool _queued;
        private static bool _reloadQueued;

        static ScriptSchemaUpdater()
        {
            EditorSceneManager.sceneOpened += (_, _) => Schedule();
            PrefabStage.prefabStageOpened += _ => Schedule();
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredEditMode)
                    Schedule();
            };
            Schedule();
        }

        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            var scriptsChanged = false;
            foreach (var path in importedAssets.Concat(movedAssets))
            {
                if (IsScriptPath(path) && AssetImporter.GetAtPath(path) is JavaScriptImporter)
                {
                    ChangedScripts.Add(path);
                    scriptsChanged = true;
                }
            }

            if (ChangedScripts.Count > 0)
                Schedule();

            if (EditorApplication.isPlaying && !_reloadQueued &&
                (scriptsChanged || deletedAssets.Any(IsScriptPath) || movedFromAssetPaths.Any(IsScriptPath)))
            {
                _reloadQueued = true;
                EditorApplication.update += ReloadChangedScripts;
            }
        }

        private static bool IsScriptPath(string path) =>
            path.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".jsu", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".jsfeather", StringComparison.OrdinalIgnoreCase);

        private static void ReloadChangedScripts()
        {
            if (EditorApplication.isUpdating || EditorApplication.isCompiling)
                return;

            EditorApplication.update -= ReloadChangedScripts;
            _reloadQueued = false;
            if (EditorApplication.isPlaying && Runtime.Instance != null)
                Runtime.Instance.ReloadAllScripts();
        }

        private static void Schedule()
        {
            if (_queued || EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            _queued = true;
            EditorApplication.delayCall += ProcessPending;
        }

        private static void ProcessPending()
        {
            _queued = false;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            var changedScripts = new HashSet<string>(ChangedScripts, ChangedScripts.Comparer);
            ChangedScripts.Clear();

            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (changedScripts.Count > 0)
                SyncPrefabAssets(changedScripts, stage?.assetPath);

            if (stage != null)
                SyncScene(stage.scene, stage.prefabContentsRoot);

            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && !EditorSceneManager.IsPreviewScene(scene))
                    SyncScene(scene);
            }
        }

        private static void SyncPrefabAssets(HashSet<string> changedScripts, string activeStagePath)
        {
            var affected = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path != activeStagePath && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                .Select(path => (Path: path, Dependencies: AssetDatabase.GetDependencies(path)))
                .Where(prefab => prefab.Dependencies.Any(changedScripts.Contains))
                // Transitive dependencies place source prefabs before their variants and containers.
                .OrderBy(prefab => prefab.Dependencies.Length);

            foreach (var prefab in affected)
            {
                if (!AssetDatabase.IsOpenForEdit(prefab.Path))
                    continue;

                var contents = PrefabUtility.LoadPrefabContents(prefab.Path);
                try
                {
                    if (SyncHierarchy(contents))
                        PrefabUtility.SaveAsPrefabAsset(contents, prefab.Path);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }
        }

        private static void SyncScene(Scene scene, GameObject prefabRoot = null)
        {
            var changed = false;
            if (prefabRoot != null)
                changed = SyncHierarchy(prefabRoot);
            else
                foreach (var root in scene.GetRootGameObjects())
                    changed |= SyncHierarchy(root);

            if (changed)
                EditorSceneManager.MarkSceneDirty(scene);
        }

        private static bool SyncHierarchy(GameObject root)
        {
            var changed = false;
            foreach (var host in root.GetComponentsInChildren<JavaScriptBehaviour>(true))
            {
                var script = host.script;
                if (script == null || !script.TryGetMetadata(out var metadata, out _) ||
                    !Analyzer.HasJSBehaviour(metadata) || !ScriptFieldSync.NeedsSync(host, metadata))
                    continue;

                // Inherited fields are migrated on the source component, keeping instance overrides local.
                var source = PrefabUtility.GetCorrespondingObjectFromSource(host);
                if (source != null && source.script == script)
                    continue;

                if (ScriptFieldSync.Sync(host, script))
                {
                    EditorUtility.SetDirty(host);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(host);
                    changed = true;
                }
            }

            return changed;
        }
    }
}
