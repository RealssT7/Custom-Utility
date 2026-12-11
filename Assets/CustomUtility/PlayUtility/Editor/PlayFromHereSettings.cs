using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace CustomUtility.PlayUtility.Editor
{
    internal enum PlayFromHereView
    {
        Auto,
        Camera3D,
        SideView
    }

    internal static class PlayFromHereSettings
    {
        private const string PickKey = "CustomUtility.PlayFromHere.Player";
        private const string ViewKey = "CustomUtility.PlayFromHere.View";
        private const string GroundKey = "CustomUtility.PlayFromHere.LandOnGround";
        private const char Separator = '|';
        private const string SceneKind = "scene";
        private const string PrefabKind = "prefab";

        internal static PlayFromHereView View
        {
            get => Enum.TryParse(EditorUserSettings.GetConfigValue(ViewKey), out PlayFromHereView view) ? view : PlayFromHereView.Auto;
            set => EditorUserSettings.SetConfigValue(ViewKey, value.ToString());
        }

        internal static bool LandOnGround
        {
            get => EditorUserSettings.GetConfigValue(GroundKey) != "false";
            set => EditorUserSettings.SetConfigValue(GroundKey, value ? "true" : "false");
        }

        private static string Pick => EditorUserSettings.GetConfigValue(PickKey) ?? "";

        internal static bool HasPick => Pick.Length > 0;

        internal static bool PickIsPrefab => PickedPrefab(out _);

        internal static void ClearPick() => EditorUserSettings.SetConfigValue(PickKey, "");

        internal static void PickObject(GameObject go)
        {
            if (go.scene.IsValid())
            {
                EditorUserSettings.SetConfigValue(PickKey, string.Join(Separator, SceneKind, go.scene.path, HierarchyPath(go.transform)));
                return;
            }

            var path = AssetDatabase.GetAssetPath(go.transform.root.gameObject);
            if (!string.IsNullOrEmpty(path))
                EditorUserSettings.SetConfigValue(PickKey, string.Join(Separator, PrefabKind, AssetDatabase.AssetPathToGUID(path)));
        }

        internal static string PickedName
        {
            get
            {
                if (PickedInScene(out _, out var path)) return path.Split('/').Last();
                return PickedPrefab(out var guid) ? PrefabName(guid) : null;
            }
        }

        internal static bool PickApplies
        {
            get
            {
                if (PickedPrefab(out var guid)) return PrefabName(guid) != null;
                return PickedInScene(out var scenePath, out _) && (scenePath.Length == 0 || SceneManager.GetSceneByPath(scenePath).isLoaded);
            }
        }

        internal static GameObject FindPicked()
        {
            if (PickedPrefab(out var guid))
            {
                var name = PrefabName(guid);
                if (name == null) return null;
                var matches = Object.FindObjectsByType<Transform>(FindObjectsSortMode.None)
                    .Where(t => t.name == name || t.name == name + "(Clone)").ToList();
                return (matches.FirstOrDefault(t => t.parent == null) ?? matches.FirstOrDefault())?.gameObject;
            }

            if (!PickedInScene(out var scenePath, out var path)) return null;
            var scene = scenePath.Length == 0 ? SceneManager.GetActiveScene() : SceneManager.GetSceneByPath(scenePath);
            var found = scene.isLoaded ? FindInScene(scene, path) : null;
            if (found != null) return found;

            var leaf = path.Split('/').Last();
            return Object.FindObjectsByType<Transform>(FindObjectsSortMode.None)
                .FirstOrDefault(t => t.name == leaf && HierarchyPath(t) == path)?.gameObject;
        }

        private static GameObject FindInScene(Scene scene, string path)
        {
            var slash = path.IndexOf('/');
            var rootName = slash < 0 ? path : path.Substring(0, slash);
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != rootName) continue;
                var found = slash < 0 ? root.transform : root.transform.Find(path.Substring(slash + 1));
                if (found != null && found.gameObject.activeInHierarchy) return found.gameObject;
            }

            return null;
        }

        private static bool PickedInScene(out string scenePath, out string path)
        {
            var parts = Pick.Split(Separator);
            var ok = parts.Length == 3 && parts[0] == SceneKind;
            scenePath = ok ? parts[1] : null;
            path = ok ? parts[2] : null;
            return ok;
        }

        private static bool PickedPrefab(out string guid)
        {
            var parts = Pick.Split(Separator);
            var ok = parts.Length == 2 && parts[0] == PrefabKind;
            guid = ok ? parts[1] : null;
            return ok;
        }

        private static string PrefabName(string guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path)?.name;
        }

        private static string HierarchyPath(Transform t)
        {
            var names = new List<string>();
            for (; t != null; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names);
        }
    }
}
