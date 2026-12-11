using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.UIElements;

namespace CustomUtility.PlayUtility.Editor
{
    [Overlay(typeof(SceneView), OverlayId, true)]
    internal class PlayFromHereUtility : ToolbarOverlay
    {
        internal const string OverlayId = "Play from Here";

        internal PlayFromHereUtility() : base(CreatePlayButton.ID, OptionsButton.ID)
        {
        }

        protected override Layout supportedLayouts => Layout.VerticalToolbar;

        [EditorToolbarElement(ID, typeof(SceneView))]
        private class CreatePlayButton : EditorToolbarButton
        {
            public const string ID = "PlayFromHere/PlayButton";
            private const string PlayIcon = "CustomUtility_Play_Icon_Play";
            private const string RePlayIcon = "CustomUtility_Play_Icon_RePlay";

            internal CreatePlayButton()
            {
                clicked += OnClick;
                RegisterCallback<AttachToPanelEvent>(_ =>
                {
                    EditorApplication.playModeStateChanged += OnPlayModeChanged;
                    Refresh(EditorApplication.isPlaying);
                });
                RegisterCallback<DetachFromPanelEvent>(_ => EditorApplication.playModeStateChanged -= OnPlayModeChanged);
                Refresh(EditorApplication.isPlaying);
            }

            private void OnPlayModeChanged(PlayModeStateChange state)
            {
                if (state == PlayModeStateChange.EnteredPlayMode) Refresh(true);
                else if (state == PlayModeStateChange.EnteredEditMode) Refresh(false);
            }

            private void Refresh(bool playing)
            {
                tooltip = playing ? "Move the player here" : "Play from the current Scene view";
                icon = Resources.Load<Texture2D>(playing ? RePlayIcon : PlayIcon);
            }

            private static void OnClick()
            {
                var sceneView = SceneView.lastActiveSceneView;
                if (sceneView == null || sceneView.camera == null)
                {
                    Debug.LogWarning("Play from Here needs an open Scene view.");
                    return;
                }

                var view = ViewPose.From(sceneView);
                if (EditorApplication.isPlaying)
                    PlayFromHerePlacement.PlacePlayer(view);
                else if (!EditorApplication.isPlayingOrWillChangePlaymode)
                    PlayFromHerePlacement.PlayFrom(view);
            }
        }

        [EditorToolbarElement(ID, typeof(SceneView))]
        private class OptionsButton : EditorToolbarDropdown
        {
            public const string ID = "PlayFromHere/Options";

            internal OptionsButton()
            {
                tooltip = "Play from Here options";
                clicked += () => PlayFromHereMenu.Build().DropDown(worldBound);
            }
        }
    }

    internal static class PlayFromHereMenu
    {
        internal static GenericMenu Build()
        {
            var menu = new GenericMenu();

            var player = PlayFromHerePlacement.FindPlayer(out var how);
            var status = player != null
                ? $"Player: {player.name} ({how})"
                : PlayFromHereSettings.PickApplies && PlayFromHereSettings.PickIsPrefab
                    ? $"Player: {PlayFromHereSettings.PickedName} (chosen prefab)"
                    : "Player: not found";
            menu.AddDisabledItem(new GUIContent(status));
            menu.AddSeparator("");

            menu.AddItem(new GUIContent("Player/Find Automatically"), !PlayFromHereSettings.HasPick, PlayFromHereSettings.ClearPick);
            var selected = Selection.activeGameObject;
            if (selected != null)
                menu.AddItem(new GUIContent($"Player/Use Selected ({selected.name})"), false, () => PlayFromHereSettings.PickObject(selected));
            else
                menu.AddDisabledItem(new GUIContent("Player/Use Selected"));

            AddView(menu, "View/Auto", PlayFromHereView.Auto);
            AddView(menu, "View/3D", PlayFromHereView.Camera3D);
            AddView(menu, "View/2D or Side View", PlayFromHereView.SideView);

            menu.AddItem(new GUIContent("Land on Ground"), PlayFromHereSettings.LandOnGround,
                () => PlayFromHereSettings.LandOnGround = !PlayFromHereSettings.LandOnGround);
            return menu;
        }

        private static void AddView(GenericMenu menu, string label, PlayFromHereView view)
        {
            menu.AddItem(new GUIContent(label), PlayFromHereSettings.View == view, () => PlayFromHereSettings.View = view);
        }
    }
}
