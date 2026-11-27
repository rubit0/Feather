using System;
using System.Collections.Generic;
using UnityEngine;

namespace Feather.Analysis
{
    public enum FieldKind
    {
        Unknown = 0,
        UnityObject,
        Float,
        Int,
        Bool,
        String,
        Vector2,
        Vector3,
        Vector4,
        Color,
        UnityEvent
    }

    [Serializable]
    public class Property
    {
        [field: SerializeField]
        public string Decorator { get; set; }
        [field: SerializeField]
        public string Name { get; set; }
        [field: SerializeField]
        public bool IsArray { get; set; }
        [field: SerializeField]
        public FieldKind Kind { get; set; } = FieldKind.Unknown;
        public bool HasDecorator => !string.IsNullOrEmpty(Decorator);
        [field: SerializeField]
        public List<string> FormerNames { get; set; } = new List<string>();

        // Default values inferred from JS initializers (used on first attach)
        [field: SerializeField]
        public float DefaultFloat { get; set; }
        [field: SerializeField]
        public int DefaultInt { get; set; }
        [field: SerializeField]
        public bool DefaultBool { get; set; }
        [field: SerializeField]
        public string DefaultString { get; set; }
        [field: SerializeField]
        public float DefaultX { get; set; }
        [field: SerializeField]
        public float DefaultY { get; set; }
        [field: SerializeField]
        public float DefaultZ { get; set; }
        [field: SerializeField]
        public float DefaultW { get; set; }
        [field: SerializeField]
        public bool HasDefault { get; set; }

        // Inspector metadata from @Range / @Tooltip / @Header / …
        [field: SerializeField]
        public string Tooltip { get; set; }
        [field: SerializeField]
        public string Header { get; set; }
        [field: SerializeField]
        public bool HasSpace { get; set; }
        [field: SerializeField]
        public float SpacePixels { get; set; } = 8f;
        [field: SerializeField]
        public bool HasRange { get; set; }
        [field: SerializeField]
        public float RangeMin { get; set; }
        [field: SerializeField]
        public float RangeMax { get; set; }
        [field: SerializeField]
        public bool HasMin { get; set; }
        [field: SerializeField]
        public float MinValue { get; set; }
        [field: SerializeField]
        public bool HasMax { get; set; }
        [field: SerializeField]
        public float MaxValue { get; set; }
        [field: SerializeField]
        public bool TextArea { get; set; }
        [field: SerializeField]
        public bool Multiline { get; set; }
        [field: SerializeField]
        public int MultilineLines { get; set; } = 3;
        [field: SerializeField]
        public bool Required { get; set; }
        [field: SerializeField]
        public bool SceneObjectsOnly { get; set; }
        [field: SerializeField]
        public bool AssetsOnly { get; set; }
        [field: SerializeField]
        public bool LayerField { get; set; }
        [field: SerializeField]
        public bool TagField { get; set; }
        [field: SerializeField]
        public bool HasColorUsage { get; set; }
        [field: SerializeField]
        public bool ColorUsageHdr { get; set; }
        [field: SerializeField]
        public bool ColorUsageShowAlpha { get; set; } = true;

        /// <summary>
        /// When Decorator is JavaScriptBehaviour, optional JS class filter
        /// (e.g. <c>other = scriptTest</c> → <c>scriptTest</c>).
        /// </summary>
        [field: SerializeField]
        public string JsBehaviourClass { get; set; }
    }
}
