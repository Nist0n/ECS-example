using Unity.Entities;
using Unity.Mathematics;

namespace Game.Core.Components
{
    public enum GrassBladeShape : byte
    {
        Sphere = 0,
        Box = 1,
        Capsule = 2
    }

    /// <summary>
    /// Singleton baked from <c>GrassBladeZoneAuthoring</c>. Describes the mower's blade cutting
    /// zone. If the authoring sits on a child of the mower prefab, <see cref="Center"/> and
    /// <see cref="Rotation"/> store the collider pose relative to the prefab root; if it sits
    /// on a standalone scene holder they are zero/identity and the zone is centered on the
    /// mower. Dimensions are in the mower's local space. <see cref="Size"/> is a runtime
    /// multiplier so a future blade-size upgrade can change the zone
    /// (e.g. <c>zone.Size = newSize</c>).
    /// </summary>
    public struct GrassBladeZone : IComponentData
    {
        public GrassBladeShape Shape;
        public float Radius;
        public float3 HalfExtents;
        public float Height;

        /// <summary>Capsule axis: 0 = X, 1 = Y, 2 = Z.</summary>
        public byte Direction;

        /// <summary>Collider center in mower-root local space.</summary>
        public float3 Center;

        /// <summary>Collider rotation in mower-root local space.</summary>
        public quaternion Rotation;

        /// <summary>Size multiplier of the authored collider shape (initialized from authoring).</summary>
        public float Size;

        public bool Contains(float2 point, float3 mowerPosition, quaternion mowerRotation)
        {
            float size = Size;
            if (size <= 0f)
                return false;

            float3 delta = new float3(point.x - mowerPosition.x, 0f, point.y - mowerPosition.z);
            float3 rootLocal = math.mul(math.conjugate(mowerRotation), delta);
            float3 zoneLocal = math.mul(math.conjugate(Rotation), rootLocal - Center);
            float2 local = zoneLocal.xz;

            switch (Shape)
            {
                case GrassBladeShape.Box:
                {
                    float2 half = HalfExtents.xz * size;
                    return math.all(math.abs(local) <= half);
                }
                case GrassBladeShape.Capsule:
                {
                    float r = Radius * size;
                    if (Direction == 1)
                        return math.lengthsq(local) <= r * r;

                    float halfSegment = math.max(0f, Height * 0.5f * size - r);
                    float axis = Direction == 0 ? local.x : local.y;
                    float perpendicular = Direction == 0 ? local.y : local.x;
                    float clamped = math.clamp(axis, -halfSegment, halfSegment);
                    float along = axis - clamped;
                    return along * along + perpendicular * perpendicular <= r * r;
                }
                default:
                {
                    float r = Radius * size;
                    return math.lengthsq(local) <= r * r;
                }
            }
        }
    }
}
