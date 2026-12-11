using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CustomUtility.PlayUtility.Editor
{
    [InitializeOnLoad]
    internal static class PlayFromHerePlacement
    {
        internal const string HookName = "OnPlayFromHere";
        internal const string NothingUnderMouse = "Play from Here: nothing under the mouse to stand on.";
        private const string PlayerTag = "Player";
        private const string PlayerObjectName = "PlayerCharacter";
        private const string PendingKey = "CustomUtility.PlayFromHere.PendingView";
        private const float GroundSearchDistance = 1000f;
        private const double PlayerWaitSeconds = 5;
        private const int SnapBackFrames = 10;

        private static readonly Type PlayerInputType = Type.GetType("UnityEngine.InputSystem.PlayerInput, Unity.InputSystem");
        private static readonly Type NavMeshAgentType = Type.GetType("UnityEngine.AI.NavMeshAgent, UnityEngine.AIModule");
        private static readonly MethodInfo WarpMethod = NavMeshAgentType?.GetMethod("Warp", new[] { typeof(Vector3) });
        private static readonly Dictionary<Type, MethodInfo> Hooks = new();

        private static ViewPose _pendingView;
        private static double _waitUntil;
        private static int _foundFrame = -1;
        private static GameObject _watched;
        private static Vector3 _watchedFrom, _watchedTo;
        private static int _watchedUntilFrame;

        static PlayFromHerePlacement()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        internal static void PlayFrom(ViewPose view)
        {
            SessionState.SetString(PendingKey, JsonUtility.ToJson(view));
            EditorApplication.isPlaying = true;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode || state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.EraseString(PendingKey);
                EditorApplication.update -= WaitForPlayer;
                EditorApplication.update -= CheckSnapBack;
                return;
            }

            if (state != PlayModeStateChange.EnteredPlayMode) return;
            var pending = SessionState.GetString(PendingKey, "");
            if (pending.Length == 0) return;
            SessionState.EraseString(PendingKey);

            _pendingView = JsonUtility.FromJson<ViewPose>(pending);
            _waitUntil = EditorApplication.timeSinceStartup + PlayerWaitSeconds;
            _foundFrame = -1;
            EditorApplication.update -= WaitForPlayer;
            EditorApplication.update += WaitForPlayer;
        }

        private static void WaitForPlayer()
        {
            if (!EditorApplication.isPlaying)
            {
                EditorApplication.update -= WaitForPlayer;
                return;
            }

            var player = FindPlayer(out _);
            if (player == null)
            {
                if (EditorApplication.timeSinceStartup < _waitUntil) return;
                EditorApplication.update -= WaitForPlayer;
                WarnNotFound();
                return;
            }

            if (_foundFrame < 0) _foundFrame = Time.frameCount;
            if (Time.frameCount <= _foundFrame) return;

            EditorApplication.update -= WaitForPlayer;
            PlacePlayer(_pendingView);
        }

        internal static void PlacePlayer(ViewPose view)
        {
            var playerObj = FindPlayer(out _);
            if (playerObj == null)
            {
                WarnNotFound();
                return;
            }

            var playerTransform = playerObj.transform;
            var from = playerTransform.position;
            var uses2DPhysics = Uses2DPhysics(playerObj);
            var sideView = IsSideView(view, uses2DPhysics);

            Vector3 position;
            Quaternion rotation;
            if (sideView)
            {
                var depthAxis = DepthAxis(view.Forward);
                position = view.AtPoint ? view.PointAtDepth(depthAxis, from[depthAxis]) : view.Pivot;
                position[depthAxis] = from[depthAxis];
                rotation = playerTransform.rotation;
            }
            else if (view.AtPoint)
            {
                if (!view.PointHit)
                {
                    Debug.LogWarning(NothingUnderMouse);
                    return;
                }

                position = view.Point + Vector3.up * PivotHeight(playerObj);
                rotation = FacingRotation(playerTransform.rotation, view.Forward);
            }
            else
            {
                position = view.Position;
                rotation = FacingRotation(playerTransform.rotation, view.Forward);
            }

            if ((sideView || !view.AtPoint) && PlayFromHereSettings.LandOnGround && FallsToGround(playerObj, uses2DPhysics))
            {
                var ground = FindGround(playerObj, position, uses2DPhysics);
                if (ground.HasValue) position = new Vector3(position.x, ground.Value.y + PivotHeight(playerObj), position.z);
                else Debug.LogWarning("Play from Here: no ground below or above, so the player starts in the air.");
            }

            MovePlayer(playerObj, position, rotation);
            WatchForSnapBack(playerObj, from, position);
        }

        internal static GameObject FindPlayer(out string how)
        {
            if (PlayFromHereSettings.PickApplies)
            {
                how = "chosen";
                return PlayFromHereSettings.FindPicked();
            }

            var hooked = Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)
                .FirstOrDefault(behaviour => behaviour != null && Hook(behaviour.GetType()) != null);
            if (hooked != null)
            {
                how = $"has {HookName}";
                return hooked.gameObject;
            }

            var playerComponent = Object.FindAnyObjectByType<PlayerCustomPlay>();
            if (playerComponent != null)
            {
                how = nameof(PlayerCustomPlay);
                return playerComponent.gameObject;
            }

            var tagged = GameObject.FindWithTag(PlayerTag);
            if (tagged != null)
            {
                how = $"{PlayerTag} tag";
                return tagged;
            }

            var named = GameObject.Find(PlayerObjectName);
            if (named != null)
            {
                how = $"named {PlayerObjectName}";
                return named;
            }

            var controllers = Object.FindObjectsByType<CharacterController>(FindObjectsSortMode.None);
            if (controllers.Length == 1)
            {
                how = "only CharacterController";
                return controllers[0].gameObject;
            }

            if (PlayerInputType != null)
            {
                var inputs = Object.FindObjectsByType(PlayerInputType, FindObjectsSortMode.None);
                if (inputs.Length == 1 && inputs[0] is Component input)
                {
                    how = "only PlayerInput";
                    return input.gameObject;
                }
            }

            how = null;
            return null;
        }

        internal static bool IsSideView(ViewPose view, bool uses2DPhysics) => PlayFromHereSettings.View switch
        {
            PlayFromHereView.Camera3D => false,
            PlayFromHereView.SideView => true,
            _ => view.In2DMode || uses2DPhysics
        };

        internal static bool Landing(ViewPose view, GameObject playerObj, out Vector3 feet, out bool sideView)
        {
            if (!EditorApplication.isPlaying)
            {
                Physics.SyncTransforms();
                Physics2D.SyncTransforms();
            }

            var uses2DPhysics = playerObj != null ? Uses2DPhysics(playerObj) : view.In2DMode;
            sideView = IsSideView(view, uses2DPhysics);
            var start = view.Position;
            if (sideView)
            {
                var depthAxis = DepthAxis(view.Forward);
                start = view.Pivot;
                if (playerObj != null) start[depthAxis] = playerObj.transform.position[depthAxis];
            }

            feet = start;
            var lands = PlayFromHereSettings.LandOnGround && (playerObj == null || FallsToGround(playerObj, uses2DPhysics));
            if (!lands) return sideView;
            var ground = FindGround(playerObj, start, uses2DPhysics);
            if (!ground.HasValue) return false;
            feet = ground.Value;
            return true;
        }

        internal static bool Uses2DPhysics(GameObject playerObj) =>
            playerObj.GetComponentInChildren<Rigidbody2D>() != null || playerObj.GetComponentInChildren<Collider2D>() != null;

        internal static bool TryGetBounds(GameObject go, out Bounds bounds)
        {
            var found = false;
            var result = new Bounds();

            void Add(Bounds b)
            {
                if (found) result.Encapsulate(b);
                else result = b;
                found = true;
            }

            foreach (var col in go.GetComponentsInChildren<Collider>())
                if (!col.isTrigger) Add(col.bounds);
            foreach (var col in go.GetComponentsInChildren<Collider2D>())
                if (!col.isTrigger) Add(col.bounds);
            if (!found)
                foreach (var ren in go.GetComponentsInChildren<Renderer>())
                    Add(ren.bounds);

            bounds = result;
            return found;
        }

        internal static float PivotHeight(GameObject playerObj) =>
            TryGetBounds(playerObj, out var bounds) ? playerObj.transform.position.y - bounds.min.y : 0f;

        internal static Vector3? FindGround(GameObject playerObj, Vector3 origin, bool uses2DPhysics)
        {
            var ground = Closest(origin, true, playerObj, uses2DPhysics);
            return ground ?? Closest(origin + Vector3.up * GroundSearchDistance, false, playerObj, uses2DPhysics);
        }

        private static Vector3? Closest(Vector3 from, bool nearest, GameObject playerObj, bool uses2DPhysics)
        {
            bool Better(float distance, float? best) => best == null || (nearest ? distance < best : distance > best);
            bool OnPlayer(Transform t) => playerObj != null && t.IsChildOf(playerObj.transform);

            float? bestDistance = null;
            Vector3? point = null;
            if (uses2DPhysics)
            {
                foreach (var hit in Physics2D.RaycastAll(from, Vector2.down, GroundSearchDistance))
                {
                    if (hit.collider.isTrigger || hit.fraction <= 0f || OnPlayer(hit.transform) || !Better(hit.distance, bestDistance)) continue;
                    bestDistance = hit.distance;
                    point = new Vector3(hit.point.x, hit.point.y, from.z);
                }

                return point;
            }

            foreach (var hit in Physics.RaycastAll(from, Vector3.down, GroundSearchDistance, Physics.DefaultRaycastLayers,
                         QueryTriggerInteraction.Ignore))
            {
                if (OnPlayer(hit.transform) || !Better(hit.distance, bestDistance)) continue;
                bestDistance = hit.distance;
                point = hit.point;
            }

            return point;
        }

        private static void WarnNotFound()
        {
            Debug.LogWarning(PlayFromHereSettings.PickApplies
                ? $"Play from Here: chosen player '{PlayFromHereSettings.PickedName}' not found."
                : $"Play from Here: no player found. Tag it {PlayerTag}, or pick it with Player > Use Selected in the button's menu.");
        }

        private static MethodInfo Hook(Type type)
        {
            if (Hooks.TryGetValue(type, out var method)) return method;
            method = type.GetMethod(HookName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new[] { typeof(Vector3), typeof(Quaternion) }, null);
            Hooks[type] = method;
            return method;
        }

        private static int DepthAxis(Vector3 cameraForward) => Mathf.Abs(cameraForward.x) > Mathf.Abs(cameraForward.z) ? 0 : 2;

        private static Quaternion FacingRotation(Quaternion current, Vector3 cameraForward)
        {
            var flat = Vector3.ProjectOnPlane(cameraForward, Vector3.up);
            return flat.sqrMagnitude < 0.0001f ? current : Quaternion.LookRotation(flat.normalized, Vector3.up);
        }

        private static bool FallsToGround(GameObject playerObj, bool uses2DPhysics)
        {
            if (uses2DPhysics)
            {
                var body2D = playerObj.GetComponent<Rigidbody2D>();
                if (body2D == null || body2D.bodyType != RigidbodyType2D.Dynamic) return Physics2D.gravity.sqrMagnitude > 0f;
                return body2D.gravityScale != 0f && Physics2D.gravity.sqrMagnitude > 0f;
            }

            var body = playerObj.GetComponent<Rigidbody>();
            return body == null || body.isKinematic || body.useGravity;
        }

        private static void MovePlayer(GameObject playerObj, Vector3 position, Quaternion rotation)
        {
            var controller = playerObj.GetComponent<CharacterController>();
            var controllerWasOn = controller != null && controller.enabled;
            if (controllerWasOn) controller.enabled = false;

            playerObj.transform.SetPositionAndRotation(position, rotation);

            if (playerObj.TryGetComponent<Rigidbody>(out var body))
            {
                if (!body.isKinematic)
                {
#if UNITY_6000_0_OR_NEWER
                    body.linearVelocity = Vector3.zero;
#else
                    body.velocity = Vector3.zero;
#endif
                    body.angularVelocity = Vector3.zero;
                }

                body.position = position;
                body.rotation = rotation;
            }

            if (playerObj.TryGetComponent<Rigidbody2D>(out var body2D))
            {
                if (body2D.bodyType == RigidbodyType2D.Dynamic)
                {
#if UNITY_6000_0_OR_NEWER
                    body2D.linearVelocity = Vector2.zero;
#else
                    body2D.velocity = Vector2.zero;
#endif
                    body2D.angularVelocity = 0f;
                }

                body2D.position = position;
                body2D.rotation = rotation.eulerAngles.z;
            }

            if (NavMeshAgentType != null && playerObj.TryGetComponent(NavMeshAgentType, out var agent) && ((Behaviour)agent).enabled)
                WarpMethod?.Invoke(agent, new object[] { position });

            Physics.SyncTransforms();
            Physics2D.SyncTransforms();
            if (controllerWasOn) controller.enabled = true;

            if (playerObj.TryGetComponent<PlayerCustomPlay>(out var playerComponent))
            {
                playerComponent.SetPosition(position);
                playerComponent.SetRotation(rotation);
            }

            foreach (var behaviour in playerObj.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null) continue;
                var hook = Hook(behaviour.GetType());
                if (hook == null) continue;

                try
                {
                    hook.Invoke(behaviour, new object[] { position, rotation });
                }
                catch (TargetInvocationException e)
                {
                    Debug.LogException(e.InnerException ?? e, behaviour);
                }
            }
        }

        private static void WatchForSnapBack(GameObject playerObj, Vector3 from, Vector3 to)
        {
            if (Vector3.Distance(from, to) < 1f) return;

            _watched = playerObj;
            _watchedFrom = from;
            _watchedTo = to;
            _watchedUntilFrame = Time.frameCount + SnapBackFrames;
            EditorApplication.update -= CheckSnapBack;
            EditorApplication.update += CheckSnapBack;
        }

        private static void CheckSnapBack()
        {
            if (!EditorApplication.isPlaying || _watched == null)
            {
                EditorApplication.update -= CheckSnapBack;
                return;
            }

            if (Time.frameCount < _watchedUntilFrame) return;
            EditorApplication.update -= CheckSnapBack;

            var now = _watched.transform.position;
            if (Vector3.Distance(now, _watchedFrom) >= Vector3.Distance(now, _watchedTo) * 0.5f) return;

            Debug.LogWarning($"Play from Here: another script moved '{_watched.name}' back. " +
                             $"Add {HookName}(Vector3 position, Quaternion rotation) to it and set its own position there.", _watched);
        }
    }
}
