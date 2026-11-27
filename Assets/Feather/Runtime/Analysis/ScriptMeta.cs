using System;
using System.Collections.Generic;
using UnityEngine;

namespace Feather.Analysis
{
    [Serializable]
    public class ScriptMeta
    {
        [field: SerializeField]
        public List<string> Imports { get; set; } = new List<string>();
        [field: SerializeField]
        public ClassMeta Class { get; set; }
    }
}
