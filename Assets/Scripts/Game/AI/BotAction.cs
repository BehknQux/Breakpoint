using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Tüm bot eylemlerinin (saldır, kovala, kaç, görev) ortak ScriptableObject taban sınıfı; tüm botlar tarafından paylaşıldığı için kendi içinde bot durumu tutmaz.
    /// UtilityBrain her karar anında buradaki Consideration puanlarını hesaplar ve kazanan eylemin Enter, Tick, Exit metotlarını çağırır.
    /// </summary>
    // Shared ScriptableObject asset; must hold no per-bot state.
    public abstract class BotAction : ScriptableObject
    {
        /// <summary>Eylemin temel öncelik ağırlığı; UtilityBrain puanı hesaplarken bunu BotProfile ağırlığıyla çarpar.</summary>
        [SerializeField] float weight = 1f;
        /// <summary>Bu eylemin o an ne kadar mantıklı olduğunu 0 ile 1 arasında puanlayan değerlendirme kriterleri listesi.</summary>
        [SerializeField] Consideration[] considerations;

        /// <summary>Eylemin editörde ayarlanan temel ağırlığını dışarıya okutur.</summary>
        public float Weight => weight;
        /// <summary>Eyleme bağlı Consideration dizisini UtilityScoringCheck gibi dış sınıflara açar.</summary>
        public Consideration[] Considerations => considerations;

        /// <summary>Tüm Consideration puanlarını telafi formülünden geçirip çarparak eylemin ham uygunluk skorunu üretir; herhangi biri 0 ise erken çıkarak 0 döndürür.</summary>
        /// <akış>İşi puanla</akış>
        public float Product(BotContext c)
        {
            float prod = 1f;
            // akış soru: Ölçüt listesi boş mu? | Boşsa tam puanla başla
            if (considerations == null || considerations.Length == 0) return prod;
            int n = considerations.Length;
            // akış tekrar: Her ölçüt için
            for (int i = 0; i < n; i++)
            {
                // akış: Ölçütü puanla, dengeli çarpıma kat
                float s = considerations[i].Score(c);
                prod *= Compensate(s, n);
                // akış soru: Puan sıfıra düştü mü?
                if (prod <= 0f) return 0f;
            }
            return prod;
        }

        /// <summary>Çok sayıda kriteri olan eylemlerin çarpım yüzünden haksız yere düşük puan almasını önlemek için tek bir puanı kriter sayısına göre yukarı dengeler.</summary>
        // Prevents actions with more considerations from being systematically scored lower.
        public static float Compensate(float s, int n) => s + (1f - s) * (1f - 1f / n) * s;

        /// <summary>Ham çarpım skorunu ağırlık, mevcut eylem bonusu ve rastgele gürültüyle birleştirip nihai karar puanını hesaplar; çarpım 0 veya altındaysa doğrudan 0 döndürür.</summary>
        public static float FinalScore(float product, float weight, bool isCurrent, float currentBonus, float noise)
            => product <= 0f ? 0f : product * weight + (isCurrent ? currentBonus : 0f) + noise;

        /// <summary>Bu eylemin mevcut durumda başlatılıp sürdürülebilmesi için gereken ön koşulu denetler.</summary>
        public abstract bool CanRun(BotContext c);
        /// <summary>UtilityBrain bu eyleme yeni geçtiğinde bir kez çağrılır; alt sınıflar kendi başlangıç ayarını burada yapabilir.</summary>
        public virtual void Enter(BotContext c) { }
        /// <summary>Eylem aktifken UtilityBrain tarafından her kare çağrılır ve botun o anki davranışını uygular.</summary>
        public abstract void Tick(BotContext c, float dt);
        /// <summary>Başka bir eyleme geçilirken veya bot durdurulurken çağrılır; varsayılan olarak BotMover'ı durdurur.</summary>
        public virtual void Exit(BotContext c) => c.Mover.Stop();
    }
}
