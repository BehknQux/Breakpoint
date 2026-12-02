using System;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Botun oyun tarzını (örneğin agresif ya da temkinli) belirleyen ScriptableObject kişilik profili.
    /// MatchManager her bota bir profil atar ve UtilityBrain karar puanlarını hesaplarken buradaki ağırlıklarla gürültüyü uygular.
    /// </summary>
    [CreateAssetMenu(menuName = "Breakpoint/Bot Profile")]
    public sealed class BotProfile : ScriptableObject
    {
        /// <summary>Bir BotAction ile ona özel kişilik ağırlığı çarpanını eşleştiren küçük kayıt yapısı.</summary>
        [Serializable]
        public struct ActionWeight
        {
            /// <summary>Ağırlığı özelleştirilecek eylem varlığı.</summary>
            public BotAction action;
            /// <summary>Bu profilin söz konusu eyleme uygulayacağı öncelik çarpanı.</summary>
            public float weight;
        }

        /// <summary>Bu profilin belirli eylemlere verdiği özel öncelik ağırlıkları listesi.</summary>
        public ActionWeight[] weights;
        /// <summary>Karar puanlarına eklenen ± rastgele sapma miktarı; botların hep robot gibi aynı seçimi yapmasını kırar.</summary>
        public float noise = 0.05f;

        /// <summary>Verilen eylem için profilde tanımlı ağırlık çarpanını bulur; listede yoksa etkisiz çarpan olan 1 döndürür.</summary>
        public float WeightOf(BotAction action)
        {
            if (weights == null) return 1f;
            for (int i = 0; i < weights.Length; i++)
                if (weights[i].action == action) return weights[i].weight;
            return 1f;
        }
    }
}
