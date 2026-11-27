using System.Linq;
using UnityEditor;
using UnityEngine;
#if UNITY_6000_5_OR_NEWER
using HierarchyObjectId = UnityEngine.EntityId;
#else
using HierarchyObjectId = System.Int32;
#endif

namespace Feather.Editor
{
    [InitializeOnLoad]
    public static class JavaScriptDragDropHandler
    {
        static JavaScriptDragDropHandler()
        {
#if UNITY_6000_5_OR_NEWER
            EditorApplication.hierarchyWindowItemByEntityIdOnGUI += OnHierarchyGUI;
#else
            EditorApplication.hierarchyWindowItemOnGUI += OnHierarchyGUI;
#endif
#if UNITY_6000_3_OR_NEWER
            DragAndDrop.AddDropHandlerV2(OnInspectorDrop);
            DragAndDrop.AddDropHandlerV2(OnSceneDrop);
#else
            DragAndDrop.AddDropHandler(OnInspectorDrop);
            DragAndDrop.AddDropHandler(OnSceneDrop);
#endif
        }

        private static void OnHierarchyGUI(HierarchyObjectId instanceID, Rect selectionRect)
        {
            HandleHierarchyDragDrop(instanceID, selectionRect);
        }

        private static DragAndDropVisualMode OnSceneDrop(Object dropUpon, Vector3 worldPosition,
            Vector2 viewportPosition, Transform parentForDraggedObjects, bool perform)
        {
            return dropUpon is GameObject gameObject
                ? DropOnGameObjects(new[] { gameObject }, GetDraggedJavaScriptFiles(), perform)
                : DragAndDropVisualMode.None;
        }

        private static DragAndDropVisualMode OnInspectorDrop(Object[] targets, bool perform) =>
            DropOnGameObjects(ResolveDropGameObjects(targets), GetDraggedJavaScriptFiles(), perform);

        private static DragAndDropVisualMode DropOnGameObjects(GameObject[] gameObjects, JavaScript[] jsFiles, bool perform)
        {
            if (!gameObjects.Any(gameObject => jsFiles.Any(script => CanAttach(gameObject, script))))
                return DragAndDropVisualMode.None;

            if (perform)
                AddJavaScriptComponents(gameObjects, jsFiles);

            return DragAndDropVisualMode.Copy;
        }

        private static GameObject[] ResolveDropGameObjects(Object[] targets) =>
            (targets ?? System.Array.Empty<Object>())
            .Select(target => target as GameObject ?? (target is Component component && component != null ? component.gameObject : null))
            .Where(gameObject => gameObject != null)
            .Distinct()
            .ToArray();

        private static void HandleHierarchyDragDrop(HierarchyObjectId instanceID, Rect selectionRect)
        {
            var currentEvent = Event.current;
            if (currentEvent == null) return;

            if (currentEvent.type == EventType.DragUpdated || currentEvent.type == EventType.DragPerform)
            {
                if (!selectionRect.Contains(currentEvent.mousePosition)) return;

#if UNITY_6000_5_OR_NEWER
                var gameObject = EditorUtility.EntityIdToObject(instanceID) as GameObject;
#else
                var gameObject = EditorUtility.InstanceIDToObject(instanceID) as GameObject;
#endif
                if (gameObject == null) return;

                var mode = DropOnGameObjects(new[] { gameObject }, GetDraggedJavaScriptFiles(), currentEvent.type == EventType.DragPerform);
                if (mode == DragAndDropVisualMode.None)
                    return;

                DragAndDrop.visualMode = mode;
                if (currentEvent.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    currentEvent.Use();
                }
            }
        }

        private static JavaScript[] GetDraggedJavaScriptFiles()
        {
            return DragAndDrop.objectReferences
                .OfType<JavaScript>()
                .Where(asset => asset.ExtendsJsBehaviour && !asset.HasError && IsJavaScriptFile(asset))
                .ToArray();
        }

        private static bool IsJavaScriptFile(JavaScript asset)
        {
            if (asset == null) return false;
            var assetPath = AssetDatabase.GetAssetPath(asset);
            var extension = System.IO.Path.GetExtension(assetPath).ToLowerInvariant();
            return extension is ".js" or ".jsu" or ".jsfeather";
        }

        public static void AddJavaScriptComponent(GameObject gameObject, JavaScript jsFile)
        {
            AddJavaScriptComponents(new[] { gameObject }, new[] { jsFile });
        }

        internal static bool CanAttach(GameObject gameObject, JavaScript script) =>
            gameObject != null && !EditorUtility.IsPersistent(gameObject) &&
            script != null && script.ExtendsJsBehaviour && !script.HasError &&
            !gameObject.GetComponents<JavaScriptBehaviour>().Any(behaviour => behaviour.script == script);

        internal static void AddJavaScriptComponents(GameObject[] gameObjects, JavaScript[] jsFiles)
        {
            if (!gameObjects.Any(gameObject => jsFiles.Any(script => CanAttach(gameObject, script))))
                return;

            Undo.IncrementCurrentGroup();
            var undoGroup = Undo.GetCurrentGroup();
            var undoName = gameObjects.Length == 1 && jsFiles.Length == 1
                ? $"Add JavaScript '{jsFiles[0].name}'"
                : "Add JavaScript Behaviours";
            Undo.SetCurrentGroupName(undoName);
            foreach (var gameObject in gameObjects)
            {
                foreach (var jsFile in jsFiles)
                    Attach(gameObject, jsFile, undoName);
            }
            Undo.CollapseUndoOperations(undoGroup);

            if (gameObjects.Length == 1)
                Selection.activeGameObject = gameObjects[0];
        }

        private static void Attach(GameObject gameObject, JavaScript jsFile, string undoName)
        {
            if (!CanAttach(gameObject, jsFile))
                return;

            var scriptBehaviour = Undo.AddComponent<JavaScriptBehaviour>(gameObject);
            Undo.RecordObject(scriptBehaviour, undoName);
            scriptBehaviour.script = jsFile;
            ScriptFieldSync.Sync(scriptBehaviour, jsFile);
            PrefabUtility.RecordPrefabInstancePropertyModifications(scriptBehaviour);

            EditorUtility.SetDirty(gameObject);
            EditorUtility.SetDirty(scriptBehaviour);
            FeatherSettings.LogComponentAdd($"Added '{jsFile.name}' to '{gameObject.name}'");
        }
    }
}
