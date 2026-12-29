using Game.Core.Components;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Game.Authoring
{
    /// <summary>
    /// Holder for the mower's grass cutting zone. Supported placements:
    /// 1) On a child object of the mower prefab (recommended): the zone is baked onto that
    ///    child entity with the collider pose stored relative to the prefab root;
    ///    MowerSpawnSystem moves the component to the spawned mower root at runtime.
    ///    The collider on that child must be disabled (enabled=false) and is used only as a
    ///    shape template.
    /// 2) On a standalone object in the Field subscene: the zone is centered on the mower
    ///    (its scene position/rotation are ignored).
    /// Supported colliders: SphereCollider, BoxCollider, CapsuleCollider.
    /// &lt;/summary&gt;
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
                DependsOn(authoring.transform);
                if (authoring.transform.parent != null)
                    DependsOn(authoring.transform.root);

                float3 scale = math.abs((float3)col.transform.lossyScale);
                var zone = new GrassBladeZone
                {
                    Size = Mathf.Max(0.01f, authoring.initialSize),
                    Center = float3.zero,
                    Rotation = quaternion.identity
                };

                float3 centerWorld = float3.zero;
                if (col is SphereCollider sphere)
                {
                    zone.Shape = GrassBladeShape.Sphere;
                    zone.Radius = Mathf.Max(0.01f, sphere.radius * math.cmax(scale));
                    centerWorld = sphere.transform.TransformPoint(sphere.center);
                }
                else if (col is BoxCollider box)
                {
                    zone.Shape = GrassBladeShape.Box;
                    zone.HalfExtents = math.max((float3)box.size * 0.5f * scale, new float3(0.01f));
                    centerWorld = box.transform.TransformPoint(box.center);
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
                    centerWorld = capsule.transform.TransformPoint(capsule.center);
                }
                else
                {
                    Debug.LogWarning($"GrassBladeZoneAuthoring on '{authoring.name}': Collider '{col.name}' is not a Sphere/Box/Capsule collider; the mower will not cut grass.", col);
                    return;
                }

                // Always store the zone pose relative to the hierarchy root (the mower prefab
                // root for a prefab child; the holder itself for a standalone scene object).
                // A baker may only add components to entities belonging to the current authoring
                // component, so bake onto this object's own entity. MowerSpawnSystem moves the
                // component onto the spawned mower root at runtime.
                Transform root = authoring.transform.root;
                Vector3 centerInRoot = root.InverseTransformPoint(new Vector3(centerWorld.x, centerWorld.y, centerWorld.z));
                Quaternion rotationInRoot = Quaternion.Inverse(root.rotation) * col.transform.rotation;
                zone.Center = centerInRoot;
                zone.Rotation = rotationInRoot;

                Entity entity = GetEntity(TransformUsageFlags.Dynamic);
                AddComponent(entity, zone);
            }
        }
    }
}
