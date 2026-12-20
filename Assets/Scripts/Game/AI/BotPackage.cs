using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Paketin kime ateş etmeye izin verdiği (GDD 8.3.7).</summary>
    public enum FireRule { Free, ThreatOnly, PathBlocker, ExpectedSpot, None }

    /// <summary>Paketin mover'a verdiği yol tarzı (GDD 8.3.9). Faz 4'e kadar mover hepsini en kısa yol gibi yürür.</summary>
    public enum RouteStyle { Shortest, Covered, Stay, Backpedal }

    /// <summary>
    /// Bir paket = hareket + yol tarzı + ateş kuralı (GDD 8.3.7). Bütün botlar aynı örneği paylaşır: bot durumu BotContext'te tutulur.
    /// Paket sadece bacakları (mover) ve boştaki bakışı (BotContext.LookPoint) yönetir; ateşi BotHands paketin FireRule'una göre yapar.
    /// </summary>
    public abstract class BotPackage
    {
        /// <summary>Kısa kimlik, tasarım sitesindeki id ile aynı (ör. "flee").</summary>
        public abstract string Id { get; }
        /// <summary>Bot başı yazısında görünen Türkçe ad.</summary>
        public abstract string Label { get; }
        /// <summary>Paketin ait olduğu öncelik.</summary>
        public abstract Priority Priority { get; }
        /// <summary>Paket çalışırken kime ateş edilebileceği.</summary>
        public abstract FireRule FireRule { get; }
        /// <summary>Mover'a verilen yol tarzı.</summary>
        public abstract RouteStyle Route { get; }

        /// <summary>Paket şu an yapılabilir mi (kesin koşul). Yapılamayan paket puanlanmaz.</summary>
        public virtual bool CanRun(BotContext c) => true;
        /// <summary>Paketin duruma uygunluğu, 0-1. Amaç ve yöntem ağırlıklarını beyin ekler.</summary>
        public abstract float Score(BotContext c);
        /// <summary>Pakete geçildiğinde bir kez.</summary>
        public virtual void Enter(BotContext c) { }
        /// <summary>Her kare: mover'ı yönet ve boştayken bakılacak yeri c.LookPoint'e yaz.</summary>
        public abstract void Tick(BotContext c, float dt);
        /// <summary>Paketten çıkılırken; varsayılan yürümeyi keser.</summary>
        public virtual void Exit(BotContext c) => c.Mover.Stop();
        /// <summary>Paket işini bitirdi mi (hedefe varıldı, kanal bitti ya da bozuldu). Doğruysa beyin paketi yeniden seçer.</summary>
        public virtual bool Finished(BotContext c) => false;
        /// <summary>ExpectedSpot kuralı için: bu düşman paketin beklediği yerde mi belirdi (kule içi, tutulan köşe).</summary>
        public virtual bool IsExpectedSpot(BotContext c, Character enemy) => false;
    }
}
