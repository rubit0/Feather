using System.Collections.Generic;
using System.Linq;
using Feather.Analysis;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;

namespace Feather.Editor
{
    public static class ScriptFieldSync
    {
        internal static bool NeedsSync(JavaScriptBehaviour behaviour, ScriptMeta metadata)
        {
            foreach (var field in metadata.Class.Properties)
            {
                if (behaviour.properties == null || !behaviour.properties.Any(property => JavaScriptBehaviour.MatchesFieldSlot(property, field)))
                    return true;
            }

            return false;
        }

        public static bool Sync(JavaScriptBehaviour behaviour, JavaScript scriptAsset, bool applyDefaults = true)
        {
            if (behaviour == null || scriptAsset == null)
                return false;

            if (!scriptAsset.TryGetMetadata(out var meta, out var error))
            {
                Debug.LogWarning($"[Feather] Cannot sync fields for {scriptAsset.name}: {error}");
                return false;
            }

            if (!Analyzer.HasJSBehaviour(meta))
            {
                Debug.LogWarning($"[Feather] {scriptAsset.name} must extend jsBehaviour");
                return false;
            }

            // Prefab overrides use array indices. Keep existing slots, including removed fields.
            var updated = behaviour.properties?.ToList() ?? new List<JavaScriptBehaviour.BridgeProperties>();

            foreach (var prop in meta.Class.Properties)
            {
                var bridge = updated.FirstOrDefault(slot => JavaScriptBehaviour.MatchesFieldSlot(slot, prop));
                var kind = JavaScriptBehaviour.KindFromAnalysis(prop);
                if (bridge == null && prop.FormerNames != null)
                {
                    foreach (var formerName in prop.FormerNames)
                    {
                        bridge = updated.FirstOrDefault(ep => ep?.name == formerName && ep.kind == kind && ep.isList == prop.IsArray);
                        if (bridge != null)
                        {
                            bridge.name = prop.Name;
                            break;
                        }
                    }
                }
                if (bridge == null)
                {
                    updated.Add(CreateBridge(prop, applyDefaults));
                }
                else
                {
                    if (prop.IsArray)
                    {
                        bridge.gameObjectList ??= new List<Object>();
                        bridge.componentList ??= new List<Component>();
                        bridge.unityEventList ??= new List<UnityEvent>();
                    }
                    if (bridge.kind == JavaScriptBehaviour.BridgeKind.UnityEvent && bridge.unityEvent == null)
                        bridge.unityEvent = new UnityEvent();
                }
            }

            behaviour.properties = updated.ToArray();
            return true;
        }

        [MenuItem("CONTEXT/JavaScriptBehaviour/Reset JavaScript Fields", true)]
        private static bool CanResetFields(MenuCommand command) =>
            command.context is JavaScriptBehaviour behaviour && behaviour.script != null &&
            behaviour.script.TryGetMetadata(out var metadata, out _) && Analyzer.HasJSBehaviour(metadata);

        [MenuItem("CONTEXT/JavaScriptBehaviour/Reset JavaScript Fields")]
        private static void ResetFields(MenuCommand command)
        {
            if (!CanResetFields(command))
                return;

            var behaviour = (JavaScriptBehaviour)command.context;
            behaviour.script.TryGetMetadata(out var metadata, out _);
            Undo.RecordObject(behaviour, "Reset JavaScript Fields");
            Sync(behaviour, behaviour.script);
            foreach (var field in metadata.Class.Properties)
            {
                var index = System.Array.FindIndex(behaviour.properties,
                    slot => JavaScriptBehaviour.MatchesFieldSlot(slot, field));
                behaviour.properties[index] = CreateBridge(field, applyDefaults: true);
            }

            EditorUtility.SetDirty(behaviour);
            PrefabUtility.RecordPrefabInstancePropertyModifications(behaviour);
        }

        private static JavaScriptBehaviour.BridgeProperties CreateBridge(Property field, bool applyDefaults)
        {
            var bridge = new JavaScriptBehaviour.BridgeProperties
            {
                name = field.Name,
                kind = JavaScriptBehaviour.KindFromAnalysis(field),
                isList = field.IsArray,
                gameObjectList = field.IsArray ? new List<Object>() : null,
                componentList = field.IsArray ? new List<Component>() : null,
                unityEventList = field.IsArray ? new List<UnityEvent>() : null
            };
            if (applyDefaults)
                JavaScriptBehaviour.ApplyDefaults(bridge, field);
            return bridge;
        }
    }
}
