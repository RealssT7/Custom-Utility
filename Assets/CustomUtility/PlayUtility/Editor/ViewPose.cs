using System;
using UnityEditor;
using UnityEngine;

namespace CustomUtility.PlayUtility.Editor
{
    [Serializable]
    internal struct ViewPose
    {
        public Vector3 Position;
        public Vector3 Forward;
        public Vector3 Pivot;
        public bool In2DMode;

        public bool AtPoint;
        public bool PointHit;
        public Vector3 Point;
        public Vector3 RayOrigin;
        public Vector3 RayDirection;

        public static ViewPose From(SceneView sceneView)
        {
            var forward = sceneView.rotation * Vector3.forward;
            return new ViewPose
            {
                Position = sceneView.pivot - forward * sceneView.cameraDistance,
                Forward = forward,
                Pivot = sceneView.pivot,
                In2DMode = sceneView.in2DMode,
                RayDirection = Vector3.forward
            };
        }

        public static ViewPose AtMouse(SceneView sceneView, Vector2 mouse)
        {
            var pose = From(sceneView);
            var ray = HandleUtility.GUIPointToWorldRay(mouse);
            pose.AtPoint = true;
            pose.RayOrigin = ray.origin;
            pose.RayDirection = ray.direction;
            pose.PointHit = HandleUtility.PlaceObject(mouse, out pose.Point, out _);
            return pose;
        }

        public Vector3 PointAtDepth(int axis, float depth)
        {
            if (Mathf.Abs(RayDirection[axis]) < 0.0001f) return RayOrigin;
            return RayOrigin + RayDirection * ((depth - RayOrigin[axis]) / RayDirection[axis]);
        }
    }
}
