using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace CustomUtility.SelectionUtility.Editor
{
    public class ComponentTypeDropdown : AdvancedDropdown
    {
        private static Type[] _types;
        private readonly Action<Type> _picked;
        private readonly List<Type> _lookup = new();

        public ComponentTypeDropdown(Action<Type> picked) : base(new AdvancedDropdownState())
        {
            _picked = picked;
            minimumSize = new Vector2(240, 320);
        }

        public static Type[] Types => _types ??= TypeCache.GetTypesDerivedFrom<Component>()
            .Where(t => !t.IsGenericTypeDefinition && !IsEditorOnly(t))
            .OrderBy(t => t.Name)
            .ToArray();

        private static bool IsEditorOnly(Type t)
        {
            var assembly = t.Assembly.GetName().Name;
            return assembly.StartsWith("UnityEditor") || assembly.EndsWith("-Editor") || assembly.EndsWith(".Editor");
        }

        private static bool IsUnity(Type t) => t.Assembly.GetName().Name.StartsWith("Unity");

        protected override AdvancedDropdownItem BuildRoot()
        {
            _lookup.Clear();
            var root = new AdvancedDropdownItem("Component");
            var unity = new AdvancedDropdownItem("Unity");
            var names = Types.GroupBy(t => t.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();

            foreach (var type in Types.Where(t => !IsUnity(t))) root.AddChild(Item(type, names));
            root.AddChild(unity);
            foreach (var type in Types.Where(IsUnity)) unity.AddChild(Item(type, names));
            return root;
        }

        private AdvancedDropdownItem Item(Type type, HashSet<string> ambiguous)
        {
            var label = ambiguous.Contains(type.Name) && !string.IsNullOrEmpty(type.Namespace)
                ? $"{type.Name} ({type.Namespace})"
                : type.Name;
            _lookup.Add(type);
            return new AdvancedDropdownItem(label) { id = _lookup.Count - 1 };
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item.id >= 0 && item.id < _lookup.Count) _picked(_lookup[item.id]);
        }
    }
}
