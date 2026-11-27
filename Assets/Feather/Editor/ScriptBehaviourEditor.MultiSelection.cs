using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Feather.Editor
{
    public partial class JavaScriptBehaviourEditor
    {
        private readonly HashSet<string> _expandedMultiLists = new HashSet<string>();

        private void DrawFieldAcrossLayouts(JavaScriptBehaviour[] hosts, Analysis.Property field)
        {
            var kind = JavaScriptBehaviour.KindFromAnalysis(field);
            var label = new GUIContent(MakeDisplayName(field.Name), field.Tooltip);
            var bridgePaths = FindBridgePaths(hosts, field);

            DrawFieldSpacing(field);
            if (bridgePaths == null)
            {
                EditorGUILayout.LabelField(label, new GUIContent("Synchronize the selected behaviours to edit."));
                return;
            }

            if (field.Decorator == "UnityEvent")
            {
                EditorGUILayout.LabelField(label, new GUIContent("Select one behaviour to edit these listeners."));
                return;
            }

            var targetType = kind == JavaScriptBehaviour.BridgeKind.UnityObject ? GetUnityTypeFromDecorator(field.Decorator) : null;
            var valueMember = GetValueMember(kind, field.IsArray, targetType);
            var valuePaths = bridgePaths.Select(path => path + "." + valueMember).ToArray();
            var serializedHosts = hosts.Select(host => new SerializedObject(host)).ToArray();
            try
            {
                var values = valuePaths.Select((path, index) => serializedHosts[index].FindProperty(path)).ToArray();
                if (field.IsArray)
                {
                    DrawListAcrossLayouts(hosts, field, label, targetType, bridgePaths, valuePaths, values);
                    return;
                }

                if (targetType != null)
                {
                    DrawReferenceAcrossLayouts(hosts, field, label, targetType, bridgePaths, valuePaths, values);
                    return;
                }

                var rect = EditorGUILayout.GetControlRect(true, GetControlHeight(kind, field));
                var mixed = values.Skip(1).Any(value => !SerializedProperty.DataEquals(values[0], value));
                var wasMixed = EditorGUI.showMixedValue;
                try
                {
                    EditorGUI.showMixedValue = mixed;
                    EditorGUI.BeginChangeCheck();
                    var value = DrawValue(rect, label, values[0], kind, field);
                    if (EditorGUI.EndChangeCheck())
                        WriteFields(hosts, bridgePaths, valuePaths, field.Name, property => property.boxedValue = value);
                }
                finally
                {
                    EditorGUI.showMixedValue = wasMixed;
                }
            }
            finally
            {
                foreach (var serialized in serializedHosts)
                    serialized.Dispose();
            }
        }

        private void DrawListAcrossLayouts(JavaScriptBehaviour[] hosts, Analysis.Property field, GUIContent label, Type targetType,
            string[] bridgePaths, string[] valuePaths, SerializedProperty[] lists)
        {
            if (!EditorGUILayout.Foldout(_expandedMultiLists.Contains(field.Name), label, true))
            {
                _expandedMultiLists.Remove(field.Name);
                return;
            }
            _expandedMultiLists.Add(field.Name);

            using var indent = new EditorGUI.IndentLevelScope();
            var count = lists.Min(list => list.arraySize);
            var wasMixed = EditorGUI.showMixedValue;
            try
            {
                EditorGUI.showMixedValue = lists.Any(list => list.arraySize != count);
                EditorGUI.BeginChangeCheck();
                var size = EditorGUILayout.DelayedIntField("Size", count);
                if (EditorGUI.EndChangeCheck())
                {
                    ResizeLists(hosts, bridgePaths, valuePaths, field.Name, Mathf.Max(0, size));
                    return;
                }
            }
            finally
            {
                EditorGUI.showMixedValue = wasMixed;
            }

            for (var i = 0; i < count; i++)
            {
                var values = lists.Select(list => list.GetArrayElementAtIndex(i)).ToArray();
                var paths = values.Select(value => value.propertyPath).ToArray();
                DrawReferenceAcrossLayouts(hosts, field, new GUIContent($"Element {i}"), targetType, bridgePaths, paths, values);
            }
        }

        private static void DrawReferenceAcrossLayouts(JavaScriptBehaviour[] hosts, Analysis.Property field, GUIContent label,
            Type targetType, string[] bridgePaths, string[] valuePaths, SerializedProperty[] values)
        {
            var current = values[0].objectReferenceValue;
            var mixed = values.Skip(1).Any(value => value.objectReferenceValue != current);
            var rect = EditorGUILayout.GetControlRect();
            if (!string.IsNullOrEmpty(field.JsBehaviourClass))
            {
                JavaScriptReferencePicker.Draw(rect, label, current, mixed, field, hosts,
                    reference => WriteFields(hosts, bridgePaths, valuePaths, field.Name, property => property.objectReferenceValue = reference));
                return;
            }

            var wasMixed = EditorGUI.showMixedValue;
            try
            {
                EditorGUI.showMixedValue = mixed;
                var allowScene = !field.AssetsOnly && !hosts.Any(EditorUtility.IsPersistent);
                EditorGUI.BeginChangeCheck();
                var reference = EditorGUI.ObjectField(rect, label, current, targetType, allowScene);
                if (EditorGUI.EndChangeCheck())
                {
                    if (!JavaScriptReferencePicker.CanAssignObject(reference, hosts, field))
                    {
                        WarnInvalidReference(label, hosts[0]);
                        return;
                    }

                    WriteFields(hosts, bridgePaths, valuePaths, field.Name, property => property.objectReferenceValue = reference);
                }
            }
            finally
            {
                EditorGUI.showMixedValue = wasMixed;
            }
        }

        private static float GetControlHeight(JavaScriptBehaviour.BridgeKind kind, Analysis.Property field)
        {
            if (kind != JavaScriptBehaviour.BridgeKind.String || field.TagField)
                return EditorGUIUtility.singleLineHeight;
            if (field.TextArea)
                return 60f;
            if (field.Multiline)
                return EditorGUIUtility.singleLineHeight * Mathf.Max(2, field.MultilineLines);
            return EditorGUIUtility.singleLineHeight;
        }

        private static object DrawValue(Rect rect, GUIContent label, SerializedProperty value, JavaScriptBehaviour.BridgeKind kind,
            Analysis.Property field)
        {
            switch (kind)
            {
                case JavaScriptBehaviour.BridgeKind.Float:
                    return ClampFloat(field.HasRange
                        ? EditorGUI.Slider(rect, label, value.floatValue, field.RangeMin, field.RangeMax)
                        : EditorGUI.FloatField(rect, label, value.floatValue), field);
                case JavaScriptBehaviour.BridgeKind.Int:
                    if (field.LayerField)
                        return ClampInt(EditorGUI.LayerField(rect, label, value.intValue), field);
                    return ClampInt(field.HasRange
                        ? EditorGUI.IntSlider(rect, label, value.intValue, Mathf.RoundToInt(field.RangeMin), Mathf.RoundToInt(field.RangeMax))
                        : EditorGUI.IntField(rect, label, value.intValue), field);
                case JavaScriptBehaviour.BridgeKind.Bool:
                    return EditorGUI.Toggle(rect, label, value.boolValue);
                case JavaScriptBehaviour.BridgeKind.String:
                    if (field.TagField)
                        return EditorGUI.TagField(rect, label, value.stringValue);
                    return field.TextArea || field.Multiline
                        ? EditorGUI.TextArea(EditorGUI.PrefixLabel(rect, label), value.stringValue)
                        : EditorGUI.TextField(rect, label, value.stringValue);
                case JavaScriptBehaviour.BridgeKind.Vector2:
                    return EditorGUI.Vector2Field(rect, label, value.vector2Value);
                case JavaScriptBehaviour.BridgeKind.Vector3:
                    return EditorGUI.Vector3Field(rect, label, value.vector3Value);
                case JavaScriptBehaviour.BridgeKind.Vector4:
                    return EditorGUI.Vector4Field(rect, label, value.vector4Value);
                case JavaScriptBehaviour.BridgeKind.Color:
                    return EditorGUI.ColorField(rect, label, value.colorValue, true, !field.HasColorUsage || field.ColorUsageShowAlpha, field.HasColorUsage && field.ColorUsageHdr);
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private static string GetValueMember(JavaScriptBehaviour.BridgeKind kind, bool list, Type objectType)
        {
            if (kind == JavaScriptBehaviour.BridgeKind.UnityObject)
            {
                var component = typeof(Component).IsAssignableFrom(objectType);
                if (list)
                    return component ? "componentList" : "gameObjectList";
                return component ? "component" : "gameObject";
            }

            return kind switch
            {
                JavaScriptBehaviour.BridgeKind.Float => "floatValue",
                JavaScriptBehaviour.BridgeKind.Int => "intValue",
                JavaScriptBehaviour.BridgeKind.Bool => "boolValue",
                JavaScriptBehaviour.BridgeKind.String => "stringValue",
                JavaScriptBehaviour.BridgeKind.Vector2 => "vector2Value",
                JavaScriptBehaviour.BridgeKind.Vector3 => "vector3Value",
                JavaScriptBehaviour.BridgeKind.Vector4 => "vector4Value",
                JavaScriptBehaviour.BridgeKind.Color => "colorValue",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
        }

        internal static string[] FindBridgePaths(JavaScriptBehaviour[] hosts, Analysis.Property field)
        {
            var paths = new string[hosts.Length];
            for (var i = 0; i < hosts.Length; i++)
            {
                var fields = hosts[i].properties;
                if (fields == null)
                    return null;
                var index = Array.FindIndex(fields, slot => JavaScriptBehaviour.MatchesFieldSlot(slot, field));
                if (index < 0)
                    return null;
                paths[i] = $"properties.Array.data[{index}]";
            }
            return paths;
        }

        internal static void ResizeLists(JavaScriptBehaviour[] hosts, string[] bridgePaths, string[] valuePaths,
            string fieldName, int size)
        {
            WriteFields(hosts, bridgePaths, valuePaths, fieldName, list =>
            {
                var oldSize = list.arraySize;
                list.arraySize = size;
                for (var i = oldSize; i < size; i++)
                    list.GetArrayElementAtIndex(i).objectReferenceValue = null;
            });
        }

        internal static void WriteFields(JavaScriptBehaviour[] hosts, string[] bridgePaths, string[] valuePaths,
            string fieldName, Action<SerializedProperty> edit)
        {
            var serializedHosts = new SerializedObject[hosts.Length];
            try
            {
                var fields = new SerializedProperty[hosts.Length];
                var authored = new SerializedProperty[hosts.Length];
                for (var i = 0; i < hosts.Length; i++)
                {
                    if (hosts[i] == null)
                        return;
                    var serialized = serializedHosts[i] = new SerializedObject(hosts[i]);
                    var bridge = serialized.FindProperty(bridgePaths[i]);
                    fields[i] = serialized.FindProperty(valuePaths[i]);
                    if (bridge == null || fields[i] == null || bridge.FindPropertyRelative("name").stringValue != fieldName)
                        return;
                    authored[i] = bridge.FindPropertyRelative("hasSerializedValue");
                }

                Undo.IncrementCurrentGroup();
                var group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName($"Edit JavaScript Field {fieldName}");
                for (var i = 0; i < fields.Length; i++)
                {
                    edit(fields[i]);
                    authored[i].boolValue = true;
                    serializedHosts[i].ApplyModifiedProperties();
                }
                Undo.CollapseUndoOperations(group);
            }
            finally
            {
                foreach (var serialized in serializedHosts)
                    serialized?.Dispose();
            }
        }
    }
}
