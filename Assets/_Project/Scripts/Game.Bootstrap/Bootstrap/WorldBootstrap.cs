using UnityEngine;

namespace Game.Bootstrap
{
    /// <summary>
    /// Scene marker only. The ECS Default World is created by Unity Entities' built-in
    /// <c>AutomaticWorldBootstrap</c> (RuntimeInitializeOnLoadMethod, BeforeSceneLoad), which also
    /// handles proper world cleanup between play sessions. All systems (including custom groups)
    /// are discovered automatically via <c>[UpdateInGroup]</c>. Do not create a world here:
    /// doing so results in duplicate/stale worlds and broken physics across play sessions.
    /// AGENTS.md §2.5.
    /// </summary>
    public class WorldBootstrap : MonoBehaviour
    {
    }
}
