using System;
using Feather.Analysis;
using UnityEngine;

namespace Feather
{
    /// <summary>
    /// Imported JavaScript behaviour asset (Project window shows as "Java Script", like MonoScript for C#).
    /// </summary>
    public class JavaScript : ScriptableObject
    {
        [SerializeField] [TextArea(8, 32)]
        private string m_ScriptText = string.Empty;

        [SerializeField]
        private string m_ClassName = string.Empty;

        [SerializeField]
        private bool m_ExtendsJsBehaviour;

        [SerializeField]
        private string m_ImportError = string.Empty;

        [SerializeReference]
        private ScriptMeta m_Metadata;

        [NonSerialized] private ScriptMeta _fallbackMetadata;
        [NonSerialized] private string _fallbackError;
        [NonSerialized] private bool _analyzedFallback;

        public string text => m_ScriptText;
        public string ClassName => m_ClassName;
        public bool ExtendsJsBehaviour => m_ExtendsJsBehaviour;
        public string ImportError => m_ImportError;
        public bool HasError => !string.IsNullOrEmpty(m_ImportError);

        public void SetImportData(string scriptText, string className, bool extendsJsBehaviour, string importError = null)
        {
            SetImportData(scriptText, className, extendsJsBehaviour, importError, null);
        }

        public void SetImportData(string scriptText, string className, bool extendsJsBehaviour, string importError, ScriptMeta metadata)
        {
            m_ScriptText = scriptText ?? string.Empty;
            m_ClassName = className ?? string.Empty;
            m_ExtendsJsBehaviour = extendsJsBehaviour;
            m_ImportError = importError ?? string.Empty;
            m_Metadata = metadata;
            _fallbackMetadata = null;
            _fallbackError = null;
            _analyzedFallback = false;
        }

        public bool TryGetMetadata(out ScriptMeta metadata, out string error)
        {
            if (m_Metadata != null || HasError)
            {
                metadata = m_Metadata;
                error = m_Metadata == null ? m_ImportError : null;
                return metadata != null;
            }

            if (!_analyzedFallback)
            {
                Analyzer.TryAnalyze(m_ScriptText, out _fallbackMetadata, out _fallbackError);
                _analyzedFallback = true;
            }

            metadata = _fallbackMetadata;
            error = _fallbackError;
            return metadata != null;
        }
    }
}
