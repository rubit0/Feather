using System;
using System.Collections.Generic;
using UnityEngine;

namespace Feather.Analysis
{
    [Serializable]
    public class ClassMeta
    {
        [field: SerializeField]
        public string Name { get; set; }
        [field: SerializeField]
        public bool ExtendsJsBehaviour { get; set; }
        [field: SerializeField]
        public List<string> Methods { get; set; }
        [field: SerializeField]
        public List<string> EventMethods { get; set; } = new List<string>();
        [field: SerializeField]
        public List<Property> Properties { get; set; } = new List<Property>();
    }
}
