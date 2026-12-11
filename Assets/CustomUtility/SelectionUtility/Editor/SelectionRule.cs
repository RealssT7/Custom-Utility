using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CustomUtility.SelectionUtility.Editor
{
    public enum RuleKind
    {
        Name,
        Component,
        Tag,
        Layer,
        Prefab,
        Mesh,
        Material,
        Parent,
        MissingScript
    }

    public enum NameTest
    {
        Contains,
        Is,
        StartsWith,
        EndsWith,
        IsIgnoringNumbers
    }

    [Serializable]
    public class SelectionRule
    {
        public RuleKind Kind;
        public bool Not;
        public NameTest Test;
        public string Text = "";
        public bool MatchCase;
        public string TypeName = "";
        public int Layer;
        public Object Target;

        [NonSerialized] private Type _type;
        [NonSerialized] private string _typeFor;

        private static readonly Regex TrailingNumber = new(@"(\s*\(\d+\)|[\s_\-.]*\d+)$");

        public static string BaseName(string name) => TrailingNumber.Replace(name, "");

        public SelectionRule Clone() => (SelectionRule)MemberwiseClone();

        public Type ComponentType
        {
            get
            {
                if (_typeFor != TypeName)
                {
                    _typeFor = TypeName;
                    _type = string.IsNullOrEmpty(TypeName) ? null : Type.GetType(TypeName);
                }

                return _type;
            }
            set => TypeName = value?.AssemblyQualifiedName ?? "";
        }

        public Type TargetType => Kind switch
        {
            RuleKind.Mesh => typeof(Mesh),
            RuleKind.Material => typeof(Material),
            _ => typeof(GameObject)
        };

        public bool IsComplete => Kind switch
        {
            RuleKind.Name => !string.IsNullOrEmpty(Text),
            RuleKind.Component => ComponentType != null,
            RuleKind.Tag => !string.IsNullOrEmpty(Text),
            RuleKind.Layer => true,
            RuleKind.MissingScript => true,
            _ => Target != null
        };

        public static string[] TestLabels(RuleKind kind) => kind switch
        {
            RuleKind.Name => new[]
            {
                "contains", "does not contain", "is", "is not", "starts with", "does not start with", "ends with",
                "does not end with", "is, any number", "is not, any number"
            },
            RuleKind.Component => new[] { "has", "does not have" },
            RuleKind.Prefab => new[] { "is a copy of", "is not a copy of" },
            RuleKind.Mesh or RuleKind.Material => new[] { "uses", "does not use" },
            RuleKind.Parent => new[] { "is under", "is not under" },
            RuleKind.MissingScript => new[] { "on the object", "not on the object" },
            _ => new[] { "is", "is not" }
        };

        public int TestIndex
        {
            get => Kind == RuleKind.Name ? (int)Test * 2 + (Not ? 1 : 0) : Not ? 1 : 0;
            set
            {
                Not = value % 2 == 1;
                if (Kind == RuleKind.Name) Test = (NameTest)(value / 2);
            }
        }

        public bool Matches(GameObject go)
        {
            var hit = Kind switch
            {
                RuleKind.Name => NameMatches(go.name),
                RuleKind.Component => go.GetComponent(ComponentType) != null,
                RuleKind.Tag => go.tag == Text,
                RuleKind.Layer => go.layer == Layer,
                RuleKind.Prefab => IsCopyOf(go, Target as GameObject),
                RuleKind.Mesh => MeshOf(go) == Target,
                RuleKind.Material => go.TryGetComponent<Renderer>(out var r) && r.sharedMaterials.Contains(Target),
                RuleKind.Parent => Target is GameObject p && go != p && go.transform.IsChildOf(p.transform),
                RuleKind.MissingScript => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go) > 0,
                _ => true
            };
            return hit != Not;
        }

        private bool NameMatches(string name)
        {
            var c = MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            return Test switch
            {
                NameTest.Contains => name.IndexOf(Text, c) >= 0,
                NameTest.Is => string.Equals(name, Text, c),
                NameTest.StartsWith => name.StartsWith(Text, c),
                NameTest.EndsWith => name.EndsWith(Text, c),
                NameTest.IsIgnoringNumbers => string.Equals(BaseName(name), BaseName(Text), c),
                _ => false
            };
        }

        public static Mesh MeshOf(GameObject go)
        {
            if (go.TryGetComponent<MeshFilter>(out var f)) return f.sharedMesh;
            return go.TryGetComponent<SkinnedMeshRenderer>(out var s) ? s.sharedMesh : null;
        }

        public static GameObject PrefabOf(GameObject go)
        {
            var root = PrefabUtility.GetNearestPrefabInstanceRoot(go);
            return root ? PrefabUtility.GetCorrespondingObjectFromSource(root) : null;
        }

        private static bool IsCopyOf(GameObject go, GameObject prefab)
        {
            if (prefab == null || !PrefabUtility.IsAnyPrefabInstanceRoot(go)) return false;
            var source = PrefabUtility.GetCorrespondingObjectFromSource(go);
            for (var i = 0; source != null && i < 16; i++)
            {
                if (source == prefab) return true;
                source = PrefabUtility.GetCorrespondingObjectFromSource(source);
            }

            return false;
        }
    }

    public static class SelectionFinder
    {
        public static IEnumerable<GameObject> AllObjects(bool includeInactive)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null)
                return stage.prefabContentsRoot.GetComponentsInChildren<Transform>(includeInactive)
                    .Select(t => t.gameObject);

            var mode = includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude;
            return Object.FindObjectsByType<Transform>(mode, FindObjectsSortMode.None)
                .Select(t => t.gameObject)
                .Where(go => go.scene.IsValid() && (go.hideFlags & HideFlags.HideInHierarchy) == 0);
        }

        public static List<GameObject> Find(IList<SelectionRule> rules, bool matchAny, bool includeInactive)
        {
            var active = rules.Where(r => r.IsComplete).ToList();
            var objects = AllObjects(includeInactive);
            if (active.Count > 0)
                objects = objects.Where(go => matchAny ? active.Any(r => r.Matches(go)) : active.All(r => r.Matches(go)));
            return InHierarchyOrder(objects);
        }

        public static List<GameObject> SelectedInScene() =>
            InHierarchyOrder(Selection.gameObjects.Where(go => go != null && go.scene.IsValid()));

        public static List<GameObject> InHierarchyOrder(IEnumerable<GameObject> objects) =>
            objects.Distinct()
                .Select(go => (go, path: HierarchyPath(go.transform)))
                .OrderBy(x => x.go.scene.handle)
                .ThenBy(x => x.path, Comparer<int[]>.Create(ComparePaths))
                .Select(x => x.go)
                .ToList();

        private static int[] HierarchyPath(Transform t)
        {
            var path = new List<int>();
            for (; t != null; t = t.parent) path.Add(t.GetSiblingIndex());
            path.Reverse();
            return path.ToArray();
        }

        private static int ComparePaths(int[] a, int[] b)
        {
            for (var i = 0; i < Mathf.Min(a.Length, b.Length); i++)
                if (a[i] != b[i])
                    return a[i].CompareTo(b[i]);
            return a.Length.CompareTo(b.Length);
        }
    }
}
