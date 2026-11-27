using System.Collections.Generic;
using System.Linq;
using Feather.Analysis;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Feather.Editor
{
    [CustomEditor(typeof(JavaScriptBehaviour))]
    [CanEditMultipleObjects]
    public partial class JavaScriptBehaviourEditor : UnityEditor.Editor
    {
        private ScriptMeta _cachedScriptMeta;
        private readonly JavaScriptEventDrawer _eventDrawer = new JavaScriptEventDrawer();
        private string _analyzeError;
        private bool _nameMismatch;

        public override void OnInspectorGUI()
        {
            var behaviour = (JavaScriptBehaviour)target;
            var hosts = targets.Cast<JavaScriptBehaviour>().ToArray();
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("script"));
            }

            if (hosts.Any(host => host.script != behaviour.script))
            {
                EditorGUILayout.HelpBox("Select behaviours that use the same script to edit their fields together.", MessageType.Info);
                return;
            }

            if (behaviour.script == null)
            {
                EditorGUILayout.HelpBox("No JavaScript file assigned. Drag a .js file onto this GameObject, or use Component → Feather → Add JavaScript…", MessageType.Info);
                return;
            }

            EnsureCache(behaviour);

            if (!string.IsNullOrEmpty(_analyzeError))
            {
                EditorGUILayout.HelpBox(_analyzeError, MessageType.Error);
                return;
            }

            if (_nameMismatch)
            {
                EditorGUILayout.HelpBox(
                    $"Class name '{_cachedScriptMeta?.Class?.Name}' does not match file name '{behaviour.script.name}'. Prefer matching names (C# convention).",
                    MessageType.Warning);
            }

            if (GUILayout.Button($"Open {_cachedScriptMeta.Class.Name}"))
                FeatherOpenAssetHandler.TryOpenJavaScript(behaviour.script);

            var outOfDate = hosts.Where(host => ScriptFieldSync.NeedsSync(host, _cachedScriptMeta)).ToArray();
            if (outOfDate.Length > 0 && GUILayout.Button("Synchronize Fields"))
            {
                Undo.RecordObjects(outOfDate, "Synchronize JavaScript Fields");
                foreach (var host in outOfDate)
                {
                    ScriptFieldSync.Sync(host, host.script);
                    EditorUtility.SetDirty(host);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(host);
                }
            }

            DrawNativePropertyFields(hosts);
        }

        private void EnsureCache(JavaScriptBehaviour behaviour)
        {
            _analyzeError = null;
            _nameMismatch = false;

            if (!behaviour.script.TryGetMetadata(out _cachedScriptMeta, out _analyzeError))
            {
                _cachedScriptMeta = null;
                return;
            }

            if (!Analyzer.HasJSBehaviour(_cachedScriptMeta))
            {
                _analyzeError = "Class must extend jsBehaviour";
                return;
            }

            _nameMismatch = !Analyzer.ClassNameMatchesAsset(_cachedScriptMeta, behaviour.script.name);
        }

        private void DrawNativePropertyFields(JavaScriptBehaviour[] hosts)
        {
            var so = serializedObject;
            so.Update();
            var propertiesProperty = so.FindProperty("properties");
            if (propertiesProperty == null)
                return;

            var slots = new Dictionary<(string Name, int Kind, bool IsList), int>();
            for (var i = 0; i < propertiesProperty.arraySize; i++)
            {
                var element = propertiesProperty.GetArrayElementAtIndex(i);
                var name = element.FindPropertyRelative("name");
                var kind = element.FindPropertyRelative("kind");
                var isList = element.FindPropertyRelative("isList");
                if (!name.hasMultipleDifferentValues && !string.IsNullOrEmpty(name.stringValue) &&
                    !kind.hasMultipleDifferentValues && !isList.hasMultipleDifferentValues)
                    slots.TryAdd((name.stringValue, kind.enumValueIndex, isList.boolValue), i);
            }

            foreach (var meta in _cachedScriptMeta.Class.Properties)
            {
                var key = (meta.Name, (int)JavaScriptBehaviour.KindFromAnalysis(meta), meta.IsArray);
                if (so.isEditingMultipleObjects && (!slots.ContainsKey(key) || (meta.IsArray && meta.Decorator != "UnityEvent")))
                {
                    DrawFieldAcrossLayouts(hosts, meta);
                    continue;
                }

                if (!slots.TryGetValue(key, out var index))
                    continue;

                var element = propertiesProperty.GetArrayElementAtIndex(index);
                var kind = (JavaScriptBehaviour.BridgeKind)element.FindPropertyRelative("kind").enumValueIndex;
                var isList = element.FindPropertyRelative("isList").boolValue;
                var display = MakeDisplayName(meta.Name);
                var label = new GUIContent(display, meta.Tooltip);
                var decorator = meta.Decorator;

                DrawFieldSpacing(meta);

                EditorGUI.BeginChangeCheck();

                if (isList)
                {
                    DrawListPropertyField(element, label, decorator, meta, index);
                }
                else
                {
                    switch (kind)
                    {
                        case JavaScriptBehaviour.BridgeKind.Float:
                        case JavaScriptBehaviour.BridgeKind.Int:
                        case JavaScriptBehaviour.BridgeKind.String:
                        case JavaScriptBehaviour.BridgeKind.Color:
                            DrawCustomValue(element, label, kind, meta);
                            break;
                        case JavaScriptBehaviour.BridgeKind.Bool:
                            EditorGUILayout.PropertyField(element.FindPropertyRelative("boolValue"), label);
                            break;
                        case JavaScriptBehaviour.BridgeKind.Vector2:
                            EditorGUILayout.PropertyField(element.FindPropertyRelative("vector2Value"), label);
                            break;
                        case JavaScriptBehaviour.BridgeKind.Vector3:
                            EditorGUILayout.PropertyField(element.FindPropertyRelative("vector3Value"), label);
                            break;
                        case JavaScriptBehaviour.BridgeKind.Vector4:
                            EditorGUILayout.PropertyField(element.FindPropertyRelative("vector4Value"), label);
                            break;
                        case JavaScriptBehaviour.BridgeKind.UnityEvent:
                            _eventDrawer.Draw(element.FindPropertyRelative("unityEvent"), label, index);
                            break;
                        default:
                            DrawUnityObjectField(element, label, decorator, meta);
                            break;
                    }
                }

                if (EditorGUI.EndChangeCheck())
                {
                    element.FindPropertyRelative("hasSerializedValue").boolValue = true;
                }

                if (!so.isEditingMultipleObjects && meta is { Required: true } && IsRequiredMissing(element, kind, isList, decorator))
                {
                    EditorGUILayout.HelpBox($"{display} is required.", MessageType.Warning);
                }
            }

            so.ApplyModifiedProperties();
        }

        private static void DrawFieldSpacing(Analysis.Property meta)
        {
            if (meta.HasSpace)
                EditorGUILayout.Space(meta.SpacePixels);
            if (!string.IsNullOrEmpty(meta.Header))
                EditorGUILayout.LabelField(meta.Header, EditorStyles.boldLabel);
        }

        private static void DrawCustomValue(SerializedProperty element, GUIContent label,
            JavaScriptBehaviour.BridgeKind kind, Analysis.Property field)
        {
            var property = element.FindPropertyRelative(GetValueMember(kind, false, null));
            if (kind == JavaScriptBehaviour.BridgeKind.Color && !field.HasColorUsage)
            {
                EditorGUILayout.PropertyField(property, label);
                return;
            }

            var rect = EditorGUILayout.GetControlRect(true, GetControlHeight(kind, field));
            using var scope = new EditorGUI.PropertyScope(rect, label, property);
            EditorGUI.BeginChangeCheck();
            var value = DrawValue(rect, scope.content, property, kind, field);
            if (EditorGUI.EndChangeCheck())
                property.boxedValue = value;
        }

        private void DrawUnityObjectField(SerializedProperty element, GUIContent label, string decorator, Analysis.Property meta)
        {
            var expectedType = GetUnityTypeFromDecorator(decorator);
            var isComponent = typeof(Component).IsAssignableFrom(expectedType);
            var value = element.FindPropertyRelative(isComponent ? "component" : "gameObject");
            DrawObjectReference(value, label, expectedType, meta);
        }

        private static void DrawObjectReference(SerializedProperty property, GUIContent label, System.Type expectedType, Analysis.Property meta)
        {
            var classFilter = meta?.JsBehaviourClass;
            if (!string.IsNullOrEmpty(classFilter) && string.IsNullOrEmpty(label.tooltip))
                label = new GUIContent(label.text, $"JavaScript behaviour: {classFilter}");

            var allowScene = meta is not { AssetsOnly: true } &&
                !property.serializedObject.targetObjects.Any(EditorUtility.IsPersistent);
            var rect = EditorGUILayout.GetControlRect();
            using var scope = new EditorGUI.PropertyScope(rect, label, property);
            if (!string.IsNullOrEmpty(classFilter))
            {
                JavaScriptReferencePicker.Draw(rect, scope.content, property, meta);
                return;
            }

            EditorGUI.BeginChangeCheck();
            var next = EditorGUI.ObjectField(rect, scope.content, property.objectReferenceValue, expectedType, allowScene);
            if (!EditorGUI.EndChangeCheck())
                return;

            if (!JavaScriptReferencePicker.CanAssignObject(next, property.serializedObject.targetObjects, meta))
            {
                WarnInvalidReference(label, property.serializedObject.targetObject);
                return;
            }

            property.objectReferenceValue = next;
        }

        private static void WarnInvalidReference(GUIContent label, UnityEngine.Object owner) =>
            Debug.LogWarning($"[Feather] '{label.text}' cannot reference that object in the current scene, prefab stage, or asset context.", owner);

        private void DrawListPropertyField(SerializedProperty propertyElement, GUIContent label, string decoratorType,
            Analysis.Property meta, int slot)
        {
            var expectedType = GetUnityTypeFromDecorator(decoratorType) ?? typeof(UnityEngine.Object);
            SerializedProperty listProperty;
            if (decoratorType == "GameObject")
                listProperty = propertyElement.FindPropertyRelative("gameObjectList");
            else if (decoratorType == "UnityEvent")
                listProperty = propertyElement.FindPropertyRelative("unityEventList");
            else if (!typeof(Component).IsAssignableFrom(expectedType))
                listProperty = propertyElement.FindPropertyRelative("gameObjectList");
            else
                listProperty = propertyElement.FindPropertyRelative("componentList");

            listProperty.isExpanded = EditorGUILayout.Foldout(listProperty.isExpanded, label, true);
            if (!listProperty.isExpanded) return;

            EditorGUI.indentLevel++;
            EditorGUILayout.PropertyField(listProperty.FindPropertyRelative("Array.size"), new GUIContent("Size"));

            for (var j = 0; j < listProperty.arraySize; j++)
            {
                var element = listProperty.GetArrayElementAtIndex(j);
                if (decoratorType == "UnityEvent")
                {
                    _eventDrawer.Draw(element, new GUIContent($"Element {j}"), slot, j);
                }
                else
                {
                    DrawObjectReference(element, new GUIContent($"Element {j}"), expectedType, meta);
                }
            }
            EditorGUI.indentLevel--;
        }

        private static float ClampFloat(float value, Analysis.Property meta)
        {
            if (meta == null) return value;
            if (meta.HasMin) value = Mathf.Max(meta.MinValue, value);
            if (meta.HasMax) value = Mathf.Min(meta.MaxValue, value);
            return value;
        }

        private static int ClampInt(int value, Analysis.Property meta)
        {
            if (meta == null) return value;
            if (meta.HasMin) value = Mathf.Max(Mathf.RoundToInt(meta.MinValue), value);
            if (meta.HasMax) value = Mathf.Min(Mathf.RoundToInt(meta.MaxValue), value);
            return value;
        }

        private static bool IsRequiredMissing(SerializedProperty element, JavaScriptBehaviour.BridgeKind kind, bool isList, string decorator)
        {
            if (isList)
            {
                // Required on lists: at least one assigned element
                var list = decorator == "GameObject" || !IsComponentDecorator(decorator)
                    ? element.FindPropertyRelative("gameObjectList")
                    : element.FindPropertyRelative("componentList");
                if (decorator == "UnityEvent")
                    list = element.FindPropertyRelative("unityEventList");
                if (list == null || list.arraySize == 0) return true;
                for (var i = 0; i < list.arraySize; i++)
                {
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue != null)
                        return false;
                }
                return true;
            }

            if (kind != JavaScriptBehaviour.BridgeKind.UnityObject)
                return false;

            if (decorator == "GameObject")
                return element.FindPropertyRelative("gameObject").objectReferenceValue == null;

            var expected = GetUnityTypeFromDecorator(decorator);
            if (expected != null && typeof(Component).IsAssignableFrom(expected))
                return element.FindPropertyRelative("component").objectReferenceValue == null;
            return element.FindPropertyRelative("gameObject").objectReferenceValue == null;
        }

        private static bool IsComponentDecorator(string decorator)
        {
            var t = GetUnityTypeFromDecorator(decorator);
            return t != null && typeof(Component).IsAssignableFrom(t);
        }

        private static string MakeDisplayName(string propertyName)
        {
            if (string.IsNullOrEmpty(propertyName)) return propertyName;
            var result = System.Text.RegularExpressions.Regex.Replace(propertyName, @"(\B[A-Z])", " $1");
            return char.ToUpper(result[0]) + result.Substring(1);
        }

        private static System.Type GetUnityTypeFromDecorator(string decorator)
        {
            if (string.IsNullOrEmpty(decorator))
                return typeof(Component);

            var builtIn = decorator switch
            {
                "GameObject" => typeof(GameObject),
                "Transform" => typeof(Transform),
                "Rigidbody" => typeof(Rigidbody),
                "Light" => typeof(Light),
                "Camera" => typeof(Camera),
                "AudioSource" => typeof(AudioSource),
                "AudioClip" => typeof(AudioClip),
                "Text" => typeof(Text),
                "Button" => typeof(Button),
                "Image" => typeof(Image),
                "Slider" => typeof(Slider),
                "Toggle" => typeof(Toggle),
                "Renderer" => typeof(Renderer),
                "MeshRenderer" => typeof(MeshRenderer),
                "Collider" => typeof(Collider),
                "BoxCollider" => typeof(BoxCollider),
                "SphereCollider" => typeof(SphereCollider),
                "CapsuleCollider" => typeof(CapsuleCollider),
                "MeshCollider" => typeof(MeshCollider),
                "UnityEvent" => typeof(UnityEvent),
                "JavaScriptBehaviour" => typeof(JavaScriptBehaviour),
                "Texture2D" => typeof(Texture2D),
                "Texture" => typeof(Texture),
                "Material" => typeof(Material),
                "Mesh" => typeof(Mesh),
                "Sprite" => typeof(Sprite),
                _ => null
            };
            if (builtIn != null) return builtIn;

            try
            {
                foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    var type = assembly.GetType(decorator);
                    if (type != null && typeof(UnityEngine.Object).IsAssignableFrom(type))
                        return type;
                    var types = assembly.GetTypes().Where(t =>
                        t.Name == decorator && typeof(UnityEngine.Object).IsAssignableFrom(t)).ToArray();
                    if (types.Length > 0) return types[0];
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[Feather] Could not resolve type '{decorator}': {ex.Message}");
            }

            return typeof(Component);
        }
    }
}
