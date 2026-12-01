using UnityEngine;

namespace Breakpoint.Game
{
    // Tunable values live here, not in code (GDD section 14).
    [CreateAssetMenu(menuName = "Breakpoint/Game Settings")]
    public sealed class GameSettings : ScriptableObject
    {
        [Header("Match")]
        public float matchDuration = 600f;
        public float respawnDelay = 3f;
        public int botsPerTeam = 3;
        [Tooltip("0 = random every run")] public int seed;

        [Header("Character")]
        public float maxHealth = 100f;
        public float moveSpeed = 4.5f;

        [Header("Weapon (Rifle, hitscan)")]
        public float damage = 20f;
        public float range = 25f;
        public float fireInterval = 0.25f;

        [Header("Perception")]
        public float viewAngle = 120f;
        public float scanInterval = 0.1f;

        [Header("Aim: x = skill 0, y = skill 1 (GDD 8.4)")]
        public Vector2 reactionTime = new Vector2(0.45f, 0.17f);
        public Vector2 turnSpeed = new Vector2(180f, 540f);
        public Vector2 aimErrorDeg = new Vector2(6f, 1.5f);

        [Header("Regeneration")]
        public float regenDelay = 5f;
        [Tooltip("Health per second, 0 = off")] public float regenRate = 0f;

        [Header("Decision")]
        public float decideInterval = 0.25f;
        public float currentBonus = 0.1f;
        public float memoryDuration = 8f;
    }
}
