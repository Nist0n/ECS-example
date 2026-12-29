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
    /// zone, centered on the mower and aligned with its rotation. Dimensions are stored in the
    /// mower's local XZ space. <see cref="Size"/> is an initial/runtime multiplier so a future
    /// blade-size upgrade can change the cutting zone (e.g. <c>zone.Size = newSize</c>).
    /// </summary>
    public struct GrassBladeZone : IComponentData
    {
        public GrassBladeShape Shape;
        public float Radius;
        public float3 HalfExtents;
        public float Height;

        /// <summary>Capsule axis: 0 = X, 1 = Y, 2 = Z.</summary>
        public byte Direction;

        /// <summary>Size multiplier of the authored collider shape (initialized from authoring).</summary>
        public float Size;

        public bool Contains(float2 point, float2 center, quaternion rotation)
        {
            float size = Size;
            if (size <= 0f)
                return false;

            float3 delta = new float3(point.x - center.x, 0f, point.y - center.y);
            float3 local3 = math.mul(math.conjugate(rotation), delta);
            float2 local = local3.xz;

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
