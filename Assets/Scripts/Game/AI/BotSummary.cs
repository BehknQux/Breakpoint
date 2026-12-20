using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Görüş taramasından ve düşman kartlarından çıkarılan tehdit ve takım dengesi özetleri (GDD 8.3.4).</summary>
    public sealed class BotSummary
    {
        const float FacingAngle = 30f;
        const float HitWindow = 1f;
        const float FacingDangerFactor = 1.5f;
        const float FacingAwayDangerFactor = 0.7f;
        const float BalanceDistance = 15f;
        const float BalancePadding = 0.01f;
        const float MaxBalance = 5f;

        /// <summary>Düşman kartlarının solmuş eminlik toplamı.</summary>
        public float EnemyAmount { get; private set; }
        /// <summary>Görünür, fark edilmiş ve bota bakan düşmanların sayısı.</summary>
        public int WatchingMe { get; private set; }
        /// <summary>Botun son bir saniye içinde vurulup vurulmadığı.</summary>
        public bool UnderFire { get; private set; }
        /// <summary>En yakın düşman kartına olan mesafe; kart yoksa görüş menzili.</summary>
        public float NearestThreat { get; private set; }
        /// <summary>Kartların eminlik, yakınlık ve bakış yönüyle ağırlıklandırılmış tehlike toplamı.</summary>
        public float TotalDanger { get; private set; }
        /// <summary>Yakındaki canlı dostların, yakındaki düşman eminliğine oranı.</summary>
        public float NumbersBalance { get; private set; }
        /// <summary>Düşmanların botu farklı yönlerden kuşatma derecesi (0–1).</summary>
        public float Surrounded { get; private set; }

        /// <summary>Son görüş taramasını ve güncel kartları kullanarak tehdit ve takım dengesi değerlerini hesaplar.</summary>
        /// <akış>Durumu özetle</akış>
        public void Compute(BotContext context, float now)
        {
            Clear(context.Range);
            Character self = context.Self;
            Vector3 position = self.transform.position;
            var cards = context.Memory.Cards;

            // akış: Yalnızca görünür ve fark edilmiş rakiplerin bakışını say, en son vurulma zamanına bak
            foreach (var enemy in context.VisibleEnemies)
            {
                if (FacesBot(enemy.transform.forward, position - enemy.transform.position))
                    WatchingMe++;
            }
            float lastHitAt = self.LastHitAt;
            UnderFire = lastHitAt > 0f && now - lastHitAt <= HitWindow;

            float closest = float.PositiveInfinity;
            float nearbyEnemyAmount = 0f;
            Vector3 weightedDirections = Vector3.zero;
            // akış: Kartların eminliğini, tehlikesini ve geliş yönlerini biriktir
            foreach (var card in cards)
            {
                float confidence = card.Confidence(now, context.Settings.memoryFadeTime);
                Vector3 offset = card.Position - position;
                float distance = offset.magnitude;
                float proximity = context.Range > 0f ? Mathf.Clamp01(1f - distance / context.Range) : 0f;
                float facingFactor = 1f;
                if (card.Facing.HasValue)
                    facingFactor = FacesBot(card.Facing.Value, -offset) ? FacingDangerFactor : FacingAwayDangerFactor;

                EnemyAmount += confidence;
                closest = Mathf.Min(closest, distance);
                TotalDanger += confidence * proximity * facingFactor;
                weightedDirections += offset.normalized * confidence;
                if (distance <= BalanceDistance)
                    nearbyEnemyAmount += confidence;
            }
            if (cards.Count > 0) NearestThreat = closest;
            if (cards.Count >= 2 && EnemyAmount > 0f)
                Surrounded = 1f - Mathf.Clamp01(weightedDirections.magnitude / EnemyAmount);

            // akış: Botu da sayarak yakındaki canlı dostların sayı dengesini hesapla
            int nearbyAllies = self.Alive ? 1 : 0;
            foreach (var ally in context.Match.Characters)
            {
                if (ally == self || !ally.Alive || ally.Team != self.Team) continue;
                if ((ally.transform.position - position).sqrMagnitude <= BalanceDistance * BalanceDistance)
                    nearbyAllies++;
            }
            NumbersBalance = Mathf.Min(MaxBalance, nearbyAllies / (nearbyEnemyAmount + BalancePadding));
        }

        /// <summary>Bakış yönü ile bota giden yön arasındaki açının eşik altında olup olmadığını sınar.</summary>
        static bool FacesBot(Vector3 facing, Vector3 toBot)
        {
            // Düşmanın bakışı bota dönük mü?
            return Vector3.Angle(facing, toBot) < FacingAngle;
        }

        /// <summary>Özetleri temizler ve en yakın tehdit mesafesini görüş menziline döndürür.</summary>
        internal void Clear(float range)
        {
            // Önceki taramanın değerlerini sıfırla
            EnemyAmount = 0f;
            WatchingMe = 0;
            UnderFire = false;
            NearestThreat = range;
            TotalDanger = 0f;
            NumbersBalance = 0f;
            Surrounded = 0f;
        }
    }
}
