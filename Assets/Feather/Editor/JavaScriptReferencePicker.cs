using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Feather.Editor
{
    internal static class JavaScriptReferencePicker
    {
        internal static void Draw(Rect rect, GUIContent label, SerializedProperty property, Analysis.Property metadata)
        {
            var owners = property.serializedObject.targetObjects.OfType<JavaScriptBehaviour>().ToArray();
            var path = property.propertyPath;
            Draw(rect, label, property.objectReferenceValue, property.hasMultipleDifferentValues, metadata, owners,
                selected => WriteReference(owners, path, selected));
        }

        internal static void Draw(Rect rect, GUIContent label, Object current, bool mixed, Analysis.Property metadata,
            JavaScriptBehaviour[] owners, Action<JavaScriptBehaviour> assign)
        {
            var field = EditorGUI.PrefixLabel(rect, label);
            var content = mixed ? new GUIContent("—", "Mixed values") : EditorGUIUtility.ObjectContent(current, typeof(JavaScriptBehaviour));
            if (current == null && !mixed)
                content = new GUIContent($"None ({metadata.JsBehaviourClass})");

            var evt = Event.current;
            if (field.Contains(evt.mousePosition) && evt.type is EventType.DragUpdated or EventType.DragPerform)
            {
                var eligible = DragAndDrop.objectReferences.SelectMany(GetBehaviours).Distinct()
                    .Where(candidate => CanAssign(candidate, owners, metadata)).ToArray();
                DragAndDrop.visualMode = eligible.Length > 0 ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
                if (evt.type == EventType.DragPerform && eligible.Length > 0)
                {
                    DragAndDrop.AcceptDrag();
                    if (eligible.Length == 1)
                        assign(eligible[0]);
                    else
                        Show(field, metadata, owners, eligible, assign);
                }
                evt.Use();
            }

            if (EditorGUI.DropdownButton(field, content, FocusType.Keyboard, EditorStyles.objectField))
                Show(field, metadata, owners, FindCandidates(owners, metadata), assign);
        }

        private static void Show(Rect rect, Analysis.Property metadata, JavaScriptBehaviour[] owners,
            IEnumerable<JavaScriptBehaviour> candidates, Action<JavaScriptBehaviour> assign)
        {
            var items = candidates.Distinct()
                .Select(candidate => (Target: candidate, Name: DisplayPath(candidate)))
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var dropdown = new ReferenceDropdown(metadata.JsBehaviourClass, items, selected =>
            {
                if (owners.Any(owner => owner == null) || (selected != null && !CanAssign(selected, owners, metadata)))
                    return;

                assign(selected);
            });
            dropdown.Show(rect);
        }

        private static void WriteReference(JavaScriptBehaviour[] owners, string path, JavaScriptBehaviour selected)
        {
            using var serialized = new SerializedObject(owners);
            var reference = serialized.FindProperty(path);
            if (reference == null)
                return;
            reference.objectReferenceValue = selected;
            var fieldEnd = path.IndexOf("].", StringComparison.Ordinal);
            if (fieldEnd >= 0)
            {
                var bridge = serialized.FindProperty(path.Substring(0, fieldEnd + 1));
                var authored = bridge?.FindPropertyRelative("hasSerializedValue");
                if (authored != null)
                    authored.boolValue = true;
            }
            serialized.ApplyModifiedProperties();
        }

        private static IEnumerable<JavaScriptBehaviour> FindCandidates(JavaScriptBehaviour[] owners, Analysis.Property metadata)
        {
            if (!metadata.AssetsOnly && owners.All(owner => !EditorUtility.IsPersistent(owner)))
            {
                var scenes = owners.Select(owner => owner.gameObject.scene).ToHashSet();
                if (!EditorSceneManager.preventCrossSceneReferences)
                    for (var i = 0; i < SceneManager.sceneCount; i++)
                        scenes.Add(SceneManager.GetSceneAt(i));

                foreach (var scene in scenes)
                {
                    if (!scene.IsValid() || !scene.isLoaded)
                        continue;
                    foreach (var root in scene.GetRootGameObjects())
                        foreach (var candidate in root.GetComponentsInChildren<JavaScriptBehaviour>(true))
                            if (CanAssign(candidate, owners, metadata))
                                yield return candidate;
                }
            }

            if (metadata.SceneObjectsOnly)
                yield break;

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (root == null)
                    continue;
                foreach (var candidate in root.GetComponentsInChildren<JavaScriptBehaviour>(true))
                    if (CanAssign(candidate, owners, metadata))
                        yield return candidate;
            }
        }

        internal static IEnumerable<JavaScriptBehaviour> GetBehaviours(Object value) =>
            value switch
            {
                JavaScriptBehaviour behaviour => new[] { behaviour },
                GameObject gameObject => gameObject.GetComponents<JavaScriptBehaviour>(),
                _ => Array.Empty<JavaScriptBehaviour>()
            };

        internal static bool CanAssign(JavaScriptBehaviour candidate, JavaScriptBehaviour[] owners, Analysis.Property metadata)
        {
            return candidate != null && string.Equals(candidate.JsClassName, metadata.JsBehaviourClass, StringComparison.Ordinal) &&
                CanAssignObject(candidate, owners, metadata);
        }

        internal static bool CanAssignObject(Object candidate, IEnumerable<Object> owners, Analysis.Property metadata)
        {
            if (candidate == null)
                return true;

            if (EditorUtility.IsPersistent(candidate))
                return metadata is not { SceneObjectsOnly: true };

            var gameObject = candidate is Component component ? component.gameObject : candidate as GameObject;
            if (gameObject == null || metadata is { AssetsOnly: true })
                return false;

            return owners.All(owner => owner is JavaScriptBehaviour behaviour && behaviour != null && !EditorUtility.IsPersistent(behaviour) &&
                StageUtility.GetStageHandle(behaviour.gameObject) == StageUtility.GetStageHandle(gameObject) &&
                (!EditorSceneManager.preventCrossSceneReferences || behaviour.gameObject.scene == gameObject.scene));
        }

        private static string DisplayPath(JavaScriptBehaviour candidate)
        {
            var path = candidate.gameObject.name;
            var parent = candidate.transform.parent;
            while (parent != null)
            {
                path = parent.name + " › " + path;
                parent = parent.parent;
            }
            var location = EditorUtility.IsPersistent(candidate)
                ? AssetDatabase.GetAssetPath(candidate)
                : candidate.gameObject.scene.name;
            return $"{path}   ({location})";
        }

        private sealed class ReferenceDropdown : AdvancedDropdown
        {
            private readonly string _className;
            private readonly (JavaScriptBehaviour Target, string Name)[] _items;
            private readonly Action<JavaScriptBehaviour> _select;

            internal ReferenceDropdown(string className,
                (JavaScriptBehaviour Target, string Name)[] items, Action<JavaScriptBehaviour> select)
                : base(new AdvancedDropdownState())
            {
                _className = className;
                _items = items;
                _select = select;
                minimumSize = new Vector2(320f, 220f);
            }

            protected override AdvancedDropdownItem BuildRoot()
            {
                var root = new AdvancedDropdownItem(_className);
                root.AddChild(new AdvancedDropdownItem("None") { id = 1 });
                for (var i = 0; i < _items.Length; i++)
                    root.AddChild(new AdvancedDropdownItem(_items[i].Name) { id = i + 2 });
                return root;
            }

            protected override void ItemSelected(AdvancedDropdownItem item) =>
                _select(item.id == 1 ? null : _items[item.id - 2].Target);
        }
    }
}
