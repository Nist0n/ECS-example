using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    /// <summary>
    /// Singleton. The part of the ground plane (y = 0) that the perspective camera sees,
    /// stored as the four ground corners of the screen frustum. Written by <c>CameraSystem</c>
    /// once per frame and read by gameplay systems that need "is this point visible?":
    /// grass animation culling, rock spawn placement, chunk loading priority.
    /// </summary>
    public struct CameraViewState : IComponentData
    {
        /// <summary>Average of the four ground corners.</summary>
        public float2 Center;

        /// <summary>Ground corners in screen order: near-left, near-right, far-right, far-left.</summary>
        public float2 Corner0;
        public float2 Corner1;
        public float2 Corner2;
        public float2 Corner3;

        /// <summary>Axis aligned bounds of the ground quad.</summary>
        public float2 BoundsMin;
        public float2 BoundsMax;

        /// <summary>Largest distance from <see cref="Center"/> to any ground corner.</summary>
        public float MaxRadius;

        /// <summary>0 until the first camera update (or degenerate view); sees everything then.</summary>
        public byte Valid;
    }

    /// <summary>Burst-friendly math shared by all <see cref="CameraViewState"/> consumers.</summary>
    public static class CameraViewMath
    {
        /// <summary>
        /// Projects the four screen corners of a perspective camera onto the ground plane.
        /// Returns an invalid view if any corner ray does not hit the ground below the camera.
        /// </summary>
        public static CameraViewState Build(
            float3 cameraPosition,
            quaternion cameraRotation,
            float verticalFieldOfViewDegrees,
            float aspect,
            float groundY)
        {
            var view = new CameraViewState { Valid = 0 };

            float tanY = math.tan(math.radians(verticalFieldOfViewDegrees) * 0.5f);
            float tanX = tanY * math.max(aspect, 0.01f);
            float3 forward = math.mul(cameraRotation, new float3(0f, 0f, 1f));
            float3 right = math.mul(cameraRotation, new float3(1f, 0f, 0f));
            float3 up = math.mul(cameraRotation, new float3(0f, 1f, 0f));

            if (!Project(cameraPosition, forward, right, up, tanX, tanY, -1f, -1f, groundY, out view.Corner0) ||
                !Project(cameraPosition, forward, right, up, tanX, tanY, 1f, -1f, groundY, out view.Corner1) ||
                !Project(cameraPosition, forward, right, up, tanX, tanY, 1f, 1f, groundY, out view.Corner2) ||
                !Project(cameraPosition, forward, right, up, tanX, tanY, -1f, 1f, groundY, out view.Corner3))
                return view;

            view.Center = (view.Corner0 + view.Corner1 + view.Corner2 + view.Corner3) * 0.25f;
            view.BoundsMin = math.min(math.min(view.Corner0, view.Corner1), math.min(view.Corner2, view.Corner3));
            view.BoundsMax = math.max(math.max(view.Corner0, view.Corner1), math.max(view.Corner2, view.Corner3));
            view.MaxRadius = math.max(
                math.max(math.distance(view.Center, view.Corner0), math.distance(view.Center, view.Corner1)),
                math.max(math.distance(view.Center, view.Corner2), math.distance(view.Center, view.Corner3)));
            view.Valid = 1;
            return view;
        }

        static bool Project(
            float3 cameraPosition, float3 forward, float3 right, float3 up,
            float tanX, float tanY, float ndcX, float ndcY, float groundY, out float2 xz)
        {
            xz = default;
            float3 dir = forward + right * (ndcX * tanX) + up * (ndcY * tanY);
            if (dir.y > -1e-4f)
                return false;

            float t = (groundY - cameraPosition.y) / dir.y;
            if (t <= 0f)
                return false;

            xz = (cameraPosition + dir * t).xz;
            return true;
        }

        /// <summary>
        /// True when <paramref name="point"/> lies inside the ground quad, grown outward by
        /// <paramref name="margin"/> metres. An invalid view reports everything as inside, so
        /// callers without a camera yet keep processing (never cull what they cannot see).
        /// </summary>
        public static bool Contains(in CameraViewState view, float2 point, float margin = 0f)
        {
            if (view.Valid == 0)
                return true;

            float2 a = view.Corner0, b = view.Corner1, c = view.Corner2, d = view.Corner3;
            float area = Cross(b - a, c - a) + Cross(c - a, d - a);
            float sign = area >= 0f ? 1f : -1f;

            return EdgeInside(a, b, point, sign, margin) &&
                   EdgeInside(b, c, point, sign, margin) &&
                   EdgeInside(c, d, point, sign, margin) &&
                   EdgeInside(d, a, point, sign, margin);
        }

        static bool EdgeInside(float2 a, float2 b, float2 point, float sign, float margin)
        {
            float2 edge = b - a;
            float length = math.length(edge);
            float cross = Cross(edge, point - a);
            return sign * cross >= -margin * length;
        }

        static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;
    }
}
