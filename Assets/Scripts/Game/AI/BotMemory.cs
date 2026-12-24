using System;
using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Bir bilginin hangi duyudan geldiği (GDD 8.3.1).</summary>
    public enum SenseKind { Sight, Hearing, Hit, NearMiss, Team }

    /// <summary>Botun o an hangi önceliği izlediği (GDD 8.3.6). Faz 3'e kadar eski eylemden türetilir.</summary>
    public enum Priority { Survive, Fight, Objective }

    /// <summary>Bilinen bir düşman hakkında botun aklındaki kart (GDD 8.3.3).</summary>
    public sealed class EnemyCard
    {
        /// <summary>Kartın ait olduğu düşman; sadece aynı kişiyi iki kez saymamak için tutulur.</summary>
        public Character Enemy;
        /// <summary>Son bilinen yer (olası alanın ortası).</summary>
        public Vector3 Position;
        /// <summary>Bakış yönü; sadece görmede bilinir.</summary>
        public Vector3? Facing;
        /// <summary>Son güncellemedeki eminlik (0-1); solmuş değer için Confidence(now).</summary>
        public float BaseConfidence;
        /// <summary>Son güncellemedeki olası alan yarıçapı (metre); büyümüş değer için Radius(now).</summary>
        public float BaseRadius;
        /// <summary>Son güncelleme zamanı.</summary>
        public float UpdatedAt;
        /// <summary>Son bilginin kaynağı.</summary>
        public SenseKind Source;

        /// <summary>Güncellemeden bu yana üstel olarak solan eminliği hesaplar.</summary>
        public float Confidence(float now, float fadeTime) => BaseConfidence * Mathf.Exp(-(now - UpdatedAt) / fadeTime);

        /// <summary>Güncellemeden bu yana doğrusal olarak büyüyen olası alan yarıçapını hesaplar.</summary>
        public float Radius(float now, float areaGrowth) => BaseRadius + areaGrowth * (now - UpdatedAt);
    }

    /// <summary>
    /// Botun düşman kartları (GDD 8.3.3). Bütün duyular bilgiyi Report ile yazar; kartlar zamanla solar ve unutulur.
    /// </summary>
    public sealed class BotMemory
    {
        /// <summary>Bot kendi gözüyle bir düşmanı fark ettiğinde ya da görmeye devam ederken (Sight raporu) çalar. Takım paylaşımı bunu dinler.</summary>
        public event Action<EnemyCard> SightReported;
        /// <summary>Kart unutulduğunda çalar (eminlik eşik altı ya da düşman öldü).</summary>
        public event Action<EnemyCard> Forgotten;

        /// <summary>Duyulardan gelen her ham bilgide çalar (düşman, yer, eminlik, yarıçap, kaynak); insan kaydı dinler.</summary>
        internal event Action<Character, Vector3, float, float, SenseKind> Reported;

        /// <summary>Şu an bilinen kartlar.</summary>
        public IReadOnlyList<EnemyCard> Cards => cards;
        readonly List<EnemyCard> cards = new List<EnemyCard>();
        readonly GameSettings settings;

        /// <summary>Kartların solma, alan büyümesi ve unutma ayarlarını saklar.</summary>
        public BotMemory(GameSettings settings)
        {
            this.settings = settings;
        }

        /// <summary>Bir duyudan gelen bilgiyi hafızaya yazar. Aynı düşmanın kartı varsa günceller, yoksa yeni kart açar.</summary>
        /// <akış>Hafızaya yaz</akış>
        public void Report(Character enemy, Vector3 position, Vector3? facing, float confidence, float radius, SenseKind source, float now)
        {
            Reported?.Invoke(enemy, position, confidence, radius, source);
            // akış: Bu düşmanın mevcut kartını ara
            EnemyCard card = null;
            foreach (var known in cards)
            {
                if (known.Enemy != enemy) continue;
                card = known;
                break;
            }

            // akış soru: Elimizdekinden daha eski bir haber mi? | Gecikmeli takım haberi yeni bilgiyi ezmesin
            if (card != null && now < card.UpdatedAt) return;
            bool replace = card == null || confidence >= card.Confidence(now, settings.memoryFadeTime);
            // akış soru: Yeni kart mı açılacak?
            if (card == null)
            {
                card = new EnemyCard { Enemy = enemy };
                cards.Add(card);
            }
            // akış soru: Yeni bilgi mevcut karttan daha mı güvenilir?
            if (replace)
            {
                // akış: Kartı daha güçlü bilgiyle yenile | Bakış yönü yalnızca görmeden gelir
                card.Position = position;
                card.Facing = source == SenseKind.Sight ? facing ?? card.Facing : null;
                card.BaseConfidence = confidence;
                card.BaseRadius = radius;
                card.UpdatedAt = now;
                card.Source = source;
            }
            else if (radius < card.Radius(now, settings.memoryAreaGrowth))
            {
                // akış: Daha dar alanı işle | Eminliğin solmaya başladığı anı koru, yarıçapı o ana göre yaz
                card.Position = position;
                card.Facing = null; // the old facing belonged to the old spot
                card.BaseRadius = radius - settings.memoryAreaGrowth * (now - card.UpdatedAt);
            }
            // akış soru: Bilgi görerek mi geldi?
            if (source == SenseKind.Sight) SightReported?.Invoke(card);
        }

        /// <summary>Ölü düşmanların ve eminliği eşik altına düşen düşmanların kartlarını silip unutma olayını bildirir.</summary>
        /// <akış>Unut</akış>
        public void Update(float now)
        {
            // akış tekrar: Her düşman kartı için
            for (int i = cards.Count - 1; i >= 0; i--)
            {
                EnemyCard card = cards[i];
                // akış soru: Düşman canlı mı ve kart yeterince güvenilir mi?
                if (card.Enemy != null && card.Enemy.Alive && card.Confidence(now, settings.memoryFadeTime) >= settings.memoryForgetBelow)
                    continue;

                cards.RemoveAt(i);
                Forgotten?.Invoke(card);
            }
        }

        /// <summary>Verilen noktanın yakınındaki kartları siler (bot oraya gidip kimseyi bulamadı); unutma olayını bildirir.</summary>
        public void ForgetNear(Vector3 position, float distance)
        {
            for (int i = cards.Count - 1; i >= 0; i--)
            {
                EnemyCard card = cards[i];
                Vector3 d = card.Position - position;
                d.y = 0f;
                if (d.sqrMagnitude > distance * distance) continue;
                cards.RemoveAt(i);
                Forgotten?.Invoke(card);
            }
        }

        /// <summary>Bütün düşman kartlarını olay göndermeden temizler.</summary>
        public void Clear() => cards.Clear();
    }
}
