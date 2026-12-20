using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Paketin yaklaşım biçimi; yürüme ve bakış katmanları buna göre davranır.</summary>
    public enum Approach { Travel, Cautious, HoldAngle, Engage, Evade }

    /// <summary>
    /// Paketin her kare bildirdiği niyet: nereye, nasıl yaklaşarak, neye dikkat ederek.
    /// Yürümeyi UtilityBrain.ApplyLocomotion, bakışı BotHands uygular; paket kendisi yürümez ve bakmaz.
    /// </summary>
    public struct BotIntent
    {
        public Approach Approach;
        /// <summary>Gidilecek yer; null ise yerinde durur.</summary>
        public Vector3? MoveGoal;
        /// <summary>Paketin önerdiği bakış noktası; bakış katmanı görüş hattına ve yaklaşıma göre süzer.</summary>
        public Vector3? WatchPoint;
        /// <summary>Çatışılan ana düşman, varsa.</summary>
        public Character FocusEnemy;
        public RouteStyle Route;
        /// <summary>True ise niyet katmanı aktif; false ise eski paket LookPoint ve doğrudan Mover çağrılarıyla çalışıyor.</summary>
        public bool HasIntent;
    }
}
