using Game.Core.Components;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Game.Authoring
{
    /// <summary>
    /// Holder for the mower's grass cutting zone. Put this component on a scene object in the
    /// Field subscene and assign the object with a Collider (or add the Collider on the same
    /// object). The collider is only used as a size/shape template and is NOT moved by the
    /// baker; at runtime the zone follows the mower.
    /// IMPORTANT: disable the Collider checkbox on that object, otherwise Unity Physics bakes it
    /// as a static obstacle in the field at its scene position.
    /// Supported colliders: SphereCollider, BoxCollider, CapsuleCollider.
    /// </summary>
    public class GrassBladeZoneAuthoring : MonoBehaviour
    {
        [Tooltip("Object with a Sphere/Box/Capsule Collider. Leave empty to use a Collider on this GameObject.")]
        public Collider bladeCollider;

        [Tooltip("Initial size multiplier of the blade zone; upgrades can change GrassBladeZone.Size at runtime.")]
        [Min(0.01f)] public float initialSize = 1f;

        public class GrassBladeZoneBaker : Baker<GrassBladeZoneAuthoring>
        {
            public override void Bake(GrassBladeZoneAuthoring authoring)
            {
                Collider col = authoring.bladeCollider != null ? authoring.bladeCollider : GetComponent<Collider>();
                if (col == null)
                {
                    Debug.LogWarning($"GrassBladeZoneAuthoring on '{authoring.name}' has no Collider assigned and none on the same object; the mower will not cut grass.", authoring);
                    return;
                }

                if (col.enabled)
                {
                    Debug.LogWarning($"GrassBladeZoneAuthoring on '{authoring.name}': disable the Collider component on '{col.name}' so it is only used as a zone template and is not baked as a static physics obstacle.", col);
                }

                DependsOn(col);

                float3 scale = math.abs((float3)col.transform.lossyScale);
                var zone = new GrassBladeZone
                {
                    Size = Mathf.Max(0.01f, authoring.initialSize)
                };

                if (col is SphereCollider sphere)
                {
                    zone.Shape = GrassBladeShape.Sphere;
                    zone.Radius = Mathf.Max(0.01f, sphere.radius * math.cmax(scale));
                }
                else if (col is BoxCollider box)
                {
                    zone.Shape = GrassBladeShape.Box;
                    zone.HalfExtents = math.max((float3)box.size * 0.5f * scale, new float3(0.01f));
                }
                else if (col is CapsuleCollider capsule)
                {
                    zone.Shape = GrassBladeShape.Capsule;
                    zone.Direction = (byte)Mathf.Clamp(capsule.direction, 0, 2);
                    float axisScale = zone.Direction == 0 ? scale.x : zone.Direction == 1 ? scale.y : scale.z;
                    float radiusScale = zone.Direction == 0 ? math.max(scale.y, scale.z)
                        : zone.Direction == 1 ? math.max(scale.x, scale.z)
                        : math.max(scale.x, scale.y);
                    zone.Radius = Mathf.Max(0.01f, capsule.radius * radiusScale);
                    zone.Height = Mathf.Max(zone.Radius * 2f, capsule.height * axisScale);
                }
                else
                {
                    Debug.LogWarning($"GrassBladeZoneAuthoring on '{authoring.name}': Collider '{col.name}' is not a Sphere/Box/Capsule collider; the mower will not cut grass.", col);
                    return;
                }

                Entity entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, zone);
            }
        }
    }
}
