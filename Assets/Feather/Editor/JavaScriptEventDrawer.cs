using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Feather.Editor
{
    internal sealed class JavaScriptEventDrawer
    {
        private readonly Dictionary<string, Object> _targets = new Dictionary<string, Object>();
        private readonly HashSet<string> _expanded = new HashSet<string>();

        public void Draw(SerializedProperty property, GUIContent label, int slot, int listIndex = -1)
        {
            EditorGUILayout.PropertyField(property, label);
            if (property.serializedObject.isEditingMultipleObjects ||
                property.serializedObject.targetObject is not JavaScriptBehaviour owner)
                return;

            DrawMissingMethods(property);
            var path = property.propertyPath;
            if (!EditorGUILayout.Foldout(_expanded.Contains(path), "Add JavaScript Listener", true))
            {
                _expanded.Remove(path);
                return;
            }

            _expanded.Add(path);
            if (!_targets.TryGetValue(path, out var target))
                target = owner.gameObject;

            using (new EditorGUI.IndentLevelScope())
            {
                target = EditorGUILayout.ObjectField("Target", target, typeof(GameObject), !EditorUtility.IsPersistent(owner));
                _targets[path] = target;
                if (target is not GameObject gameObject)
                    return;

                var choices = gameObject.GetComponents<JavaScriptBehaviour>()
                    .Where(receiver => CanReference(owner, receiver))
                    .SelectMany(receiver => GetEventMethods(receiver).Select(method => (Receiver: receiver, Method: method)))
                    .ToArray();
                if (choices.Length == 0)
                {
                    EditorGUILayout.HelpBox("Choose a GameObject with a JavaScript behaviour that has a parameterless method.", MessageType.Info);
                    return;
                }

                var field = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent("Method"));
                if (!EditorGUI.DropdownButton(field, new GUIContent("Select Method…"), FocusType.Keyboard))
                    return;

                var options = choices.Select(choice => $"{choice.Receiver.JsClassName}.{choice.Method}").ToArray();
                var dropdown = new MethodDropdown(options, index =>
                {
                    if (owner == null)
                        return;
                    using var serialized = new SerializedObject(owner);
                    var choice = choices[index];
                    if (TryAddListener(serialized, slot, listIndex, choice.Receiver, choice.Method))
                        _expanded.Remove(path);
                });
                dropdown.Show(field);
            }
        }

        internal static bool TryAddListener(SerializedObject serialized, int slot, int listIndex,
            JavaScriptBehaviour receiver, string method)
        {
            if (serialized.isEditingMultipleObjects || serialized.targetObject is not JavaScriptBehaviour owner ||
                !CanReference(owner, receiver) || !GetEventMethods(receiver).Contains(method))
                return false;

            serialized.ApplyModifiedProperties();
            if (owner.properties == null || slot < 0 || slot >= owner.properties.Length)
                return false;
            var bridge = owner.properties[slot];
            var unityEvent = listIndex < 0 ? bridge.unityEvent :
                (listIndex < bridge.unityEventList?.Count ? bridge.unityEventList[listIndex] : null);
            if (unityEvent == null)
                return false;

            Undo.RecordObject(owner, "Add JavaScript Listener");
            UnityEventTools.AddStringPersistentListener(unityEvent, receiver.CallJsMethod, method);
            bridge.hasSerializedValue = true;
            PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
            EditorUtility.SetDirty(owner);
            serialized.Update();
            return true;
        }

        private static void DrawMissingMethods(SerializedProperty property)
        {
            // UnityEvent exposes target and CLR method publicly, but its preset string is serialized.
            var calls = property.FindPropertyRelative("m_PersistentCalls.m_Calls");
            if (calls == null)
                return;

            for (var i = 0; i < calls.arraySize; i++)
            {
                var call = calls.GetArrayElementAtIndex(i);
                if (call.FindPropertyRelative("m_Target").objectReferenceValue is not JavaScriptBehaviour receiver ||
                    receiver.script == null || !receiver.script.TryGetMetadata(out var metadata, out _) ||
                    metadata.Class?.Methods == null)
                    continue;

                var method = call.FindPropertyRelative("m_MethodName").stringValue switch
                {
                    nameof(JavaScriptBehaviour.CallJsMethod) or nameof(JavaScriptBehaviour.InvokeJs) =>
                        call.FindPropertyRelative("m_Arguments.m_StringArgument").stringValue,
                    nameof(JavaScriptBehaviour.InvokeJs0) => "OnJsEvent",
                    nameof(JavaScriptBehaviour.InvokeJs1) => "OnJsEvent1",
                    nameof(JavaScriptBehaviour.InvokeJs2) => "OnJsEvent2",
                    nameof(JavaScriptBehaviour.InvokeJs3) => "OnJsEvent3",
                    _ => null
                };
                if (method != null && !metadata.Class.Methods.Contains(method))
                    EditorGUILayout.HelpBox($"Listener {i + 1} refers to a missing method on {receiver.JsClassName}: {method}", MessageType.Warning);
            }
        }

        private static IEnumerable<string> GetEventMethods(JavaScriptBehaviour receiver)
        {
            if (receiver.script != null && receiver.script.TryGetMetadata(out var metadata, out _) &&
                metadata.Class?.EventMethods != null)
                return metadata.Class.EventMethods;

            return Enumerable.Empty<string>();
        }

        private static bool CanReference(JavaScriptBehaviour owner, JavaScriptBehaviour receiver) =>
            receiver != null && JavaScriptReferencePicker.CanAssignObject(receiver, new Object[] { owner }, null);

        private sealed class MethodDropdown : AdvancedDropdown
        {
            private readonly string[] _methods;
            private readonly Action<int> _select;

            internal MethodDropdown(string[] methods, Action<int> select) : base(new AdvancedDropdownState())
            {
                _methods = methods;
                _select = select;
                minimumSize = new Vector2(280f, 180f);
            }

            protected override AdvancedDropdownItem BuildRoot()
            {
                var root = new AdvancedDropdownItem("JavaScript Methods");
                for (var i = 0; i < _methods.Length; i++)
                    root.AddChild(new AdvancedDropdownItem(_methods[i]) { id = i + 1 });
                return root;
            }

            protected override void ItemSelected(AdvancedDropdownItem item) => _select(item.id - 1);
        }
    }
}
