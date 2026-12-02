using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Rakip gözden kaybolduğunda botu onun son görüldüğü konuma götüren takip eylemi.
    /// UtilityBrain tarafından seçilir; rota çizmek için BotMover'ı, o yöne bakmak için BotAim'i kullanır.
    /// </summary>
    [CreateAssetMenu(menuName = "Breakpoint/Actions/Chase")]
    public sealed class ChaseAction : BotAction
    {
        /// <summary>Şu an görünür hedef yokken ama hafızada son görülen bir konum varken bu eyleme izin verir.</summary>
        public override bool CanRun(BotContext c) => !c.HasTarget && c.HasLastSeen;

        /// <summary>Botu rakibin son görüldüğü noktaya doğru yürütüp o yöne baktırır; 1 metre mesafeye ulaşınca hafızadaki bu konumu silip durur.</summary>
        public override void Tick(BotContext c, float dt)
        {
            if (!c.HasLastSeen) return;
            Vector3 dest = c.LastSeenPosition.Value;
            Vector3 d = dest - c.Self.transform.position;
            d.y = 0f;
            if (d.sqrMagnitude <= 1f)
            {
                c.LastSeenPosition = null;
                c.Mover.Stop();
                return;
            }

            c.Mover.MoveTo(dest);
            c.Aim.LookTowards(dest, dt);
        }
    }
}
