using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CustomUtility.SelectionUtility.Editor
{
    public enum SimilarBy
    {
        Name,
        Prefab,
        Mesh,
        Material,
        Components,
        Tag,
        Layer
    }

    public static class SelectSimilar
    {
        private const string Menu = "GameObject/Select Similar/";
        private const int Priority = -20;

        public static List<SelectionRule> RulesFor(SimilarBy by, GameObject go)
        {
            if (go == null) return null;
            switch (by)
            {
                case SimilarBy.Name:
                    return One(new SelectionRule { Kind = RuleKind.Name, Test = NameTest.IsIgnoringNumbers, Text = SelectionRule.BaseName(go.name) });
                case SimilarBy.Prefab:
                    var prefab = SelectionRule.PrefabOf(go);
                    return prefab ? One(new SelectionRule { Kind = RuleKind.Prefab, Target = prefab }) : null;
                case SimilarBy.Mesh:
                    var mesh = SelectionRule.MeshOf(go);
                    return mesh ? One(new SelectionRule { Kind = RuleKind.Mesh, Target = mesh }) : null;
                case SimilarBy.Material:
                    if (!go.TryGetComponent<Renderer>(out var renderer)) return null;
                    var materials = renderer.sharedMaterials.Where(m => m != null).Distinct()
                        .Select(m => new SelectionRule { Kind = RuleKind.Material, Target = m }).ToList();
                    return materials.Count > 0 ? materials : null;
                case SimilarBy.Components:
                    var types = go.GetComponents<Component>()
                        .Where(c => c != null && c is not Transform)
                        .Select(c => c.GetType()).Distinct()
                        .Select(t => new SelectionRule { Kind = RuleKind.Component, ComponentType = t }).ToList();
                    return types.Count > 0 ? types : null;
                case SimilarBy.Tag:
                    return One(new SelectionRule { Kind = RuleKind.Tag, Text = go.tag });
                case SimilarBy.Layer:
                    return One(new SelectionRule { Kind = RuleKind.Layer, Layer = go.layer });
            }

            return null;
        }

        public static void Run(SimilarBy by)
        {
            var rules = RulesFor(by, Selection.activeGameObject);
            if (rules == null) return;
            var windows = Resources.FindObjectsOfTypeAll<SelectionUtility>();
            var inactive = windows.Length > 0 && windows[0].IncludeInactive;
            Selection.objects = SelectionFinder.Find(rules, false, inactive).ToArray<Object>();
            foreach (var window in windows) window.LoadRules(rules);
        }

        private static bool Can(SimilarBy by) =>
            Selection.activeGameObject != null && Selection.activeGameObject.scene.IsValid() &&
            RulesFor(by, Selection.activeGameObject) != null;

        private static List<SelectionRule> One(SelectionRule rule) => new() { rule };

        [MenuItem(Menu + "Name", false, Priority)] private static void ByName() => Run(SimilarBy.Name);
        [MenuItem(Menu + "Name", true)] private static bool CanName() => Can(SimilarBy.Name);
        [MenuItem(Menu + "Prefab", false, Priority)] private static void ByPrefab() => Run(SimilarBy.Prefab);
        [MenuItem(Menu + "Prefab", true)] private static bool CanPrefab() => Can(SimilarBy.Prefab);
        [MenuItem(Menu + "Mesh", false, Priority)] private static void ByMesh() => Run(SimilarBy.Mesh);
        [MenuItem(Menu + "Mesh", true)] private static bool CanMesh() => Can(SimilarBy.Mesh);
        [MenuItem(Menu + "Material", false, Priority)] private static void ByMaterial() => Run(SimilarBy.Material);
        [MenuItem(Menu + "Material", true)] private static bool CanMaterial() => Can(SimilarBy.Material);
        [MenuItem(Menu + "Components", false, Priority)] private static void ByComponents() => Run(SimilarBy.Components);
        [MenuItem(Menu + "Components", true)] private static bool CanComponents() => Can(SimilarBy.Components);
        [MenuItem(Menu + "Tag", false, Priority)] private static void ByTag() => Run(SimilarBy.Tag);
        [MenuItem(Menu + "Tag", true)] private static bool CanTag() => Can(SimilarBy.Tag);
        [MenuItem(Menu + "Layer", false, Priority)] private static void ByLayer() => Run(SimilarBy.Layer);
        [MenuItem(Menu + "Layer", true)] private static bool CanLayer() => Can(SimilarBy.Layer);
    }
}
