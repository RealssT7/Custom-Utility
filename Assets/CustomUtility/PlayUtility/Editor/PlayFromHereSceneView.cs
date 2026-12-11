using UnityEditor;
using UnityEngine;

namespace CustomUtility.PlayUtility.Editor
{
    [InitializeOnLoad]
    internal static class PlayFromHereSceneView
    {
        private const double PickTimeout = 2;
        private const double PlayerCacheSeconds = 1;
        private const double PlayerRecheckSeconds = 0.25;
        private const float DefaultRadius = 0.4f, DefaultHeight = 1.8f;
        private static readonly Color MarkerColor = new(0.35f, 0.8f, 1f, 1f);

        private static SceneView _view;
        private static Vector2 _mouse;
        private static bool _pick;
        private static double _pickedAt;
        private static GameObject _player;
        private static float _radius = DefaultRadius, _height = DefaultHeight;
        private static double _playerFoundAt = double.MinValue;

        static PlayFromHereSceneView()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            EditorApplication.hierarchyChanged += () =>
                _playerFoundAt = System.Math.Min(_playerFoundAt, EditorApplication.timeSinceStartup - PlayerCacheSeconds + PlayerRecheckSeconds);
            EditorApplication.playModeStateChanged += _ =>
            {
                _pick = false;
                _playerFoundAt = double.MinValue;
            };
        }

        [MenuItem("CONTEXT/GameObjectToolContext/Play from Here")]
        private static void PlayFromMouse()
        {
            if (_view == null) return;
            _pick = true;
            _pickedAt = EditorApplication.timeSinceStartup;
            _view.Repaint();
        }

        private static void OnSceneGUI(SceneView view)
        {
            var e = Event.current;
            if (_pick && EditorApplication.timeSinceStartup - _pickedAt > PickTimeout) _pick = false;
            if (!_pick && e.rawType is EventType.MouseDown or EventType.MouseUp or EventType.MouseMove or EventType.MouseDrag or EventType.ContextClick)
            {
                _view = view;
                _mouse = e.mousePosition;
            }

            if (_pick && view == _view && e.type is EventType.Layout or EventType.Repaint)
            {
                _pick = false;
                Start(view, ViewPose.AtMouse(view, _mouse));
            }

            if (e.type == EventType.Repaint) DrawMarker(view);
        }

        private static void Start(SceneView view, ViewPose pose)
        {
            if (EditorApplication.isPlaying)
            {
                PlayFromHerePlacement.PlacePlayer(pose);
                return;
            }

            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var player = PlayFromHerePlacement.FindPlayer(out _);
            var uses2D = player != null ? PlayFromHerePlacement.Uses2DPhysics(player) : pose.In2DMode;
            if (!pose.PointHit && !PlayFromHerePlacement.IsSideView(pose, uses2D))
            {
                view.ShowNotification(new GUIContent("Nothing under the mouse to stand on"));
                return;
            }

            PlayFromHerePlacement.PlayFrom(pose);
        }

        private static void DrawMarker(SceneView view)
        {
            if (!view.TryGetOverlay(PlayFromHereUtility.OverlayId, out var overlay) || !overlay.displayed) return;
            if (!PlayFromHerePlacement.Landing(ViewPose.From(view), Player(), out var feet, out var sideView)) return;

            using (new Handles.DrawingScope(MarkerColor))
            {
                if (sideView)
                {
                    var right = Vector3.Cross(Vector3.up, view.rotation * Vector3.forward).normalized * _radius;
                    Handles.DrawLine(feet - right, feet + right, 2f);
                }
                else
                {
                    Handles.DrawWireDisc(feet, Vector3.up, _radius, 2f);
                }

                Handles.DrawLine(feet, feet + Vector3.up * _height, 2f);
            }
        }

        private static GameObject Player()
        {
            var now = EditorApplication.timeSinceStartup;
            var stillThere = _player != null || ReferenceEquals(_player, null);
            if (stillThere && now - _playerFoundAt < PlayerCacheSeconds) return _player;

            _playerFoundAt = now;
            _player = PlayFromHerePlacement.FindPlayer(out _);
            _radius = DefaultRadius;
            _height = DefaultHeight;
            if (_player != null && PlayFromHerePlacement.TryGetBounds(_player, out var bounds))
            {
                _radius = Mathf.Max(0.1f, Mathf.Max(bounds.extents.x, bounds.extents.z));
                _height = Mathf.Max(0.1f, bounds.size.y);
            }

            return _player;
        }
    }
}
