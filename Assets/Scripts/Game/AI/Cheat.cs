using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Bir bota insanüstü tepki, dönüş, nişan veya hareket hızı kazandıran ScriptableObject hile profili.
    /// MatchManager bunu tek bir bota atar; BotAim ve BotMover her kare IsOn ile hilenin açık olup olmadığını sorar.
    /// </summary>
    [CreateAssetMenu(menuName = "Breakpoint/Cheat")]
    public sealed class Cheat : ScriptableObject
    {
        /// <summary>Tepki süresi çarpanı; 1'den küçük değerler botun rakibi görünce daha çabuk ateş etmesini sağlar.</summary>
        public float reactionScale = 1f;
        /// <summary>Dönüş hızı çarpanı; 1'den büyük değerler botun hedefe daha seri kilitlenmesini sağlar.</summary>
        public float turnScale = 1f;
        /// <summary>Nişan sapma çarpanı; 0'a yaklaştıkça atışlar neredeyse kusursuz isabetli olur.</summary>
        public float errorScale = 1f;
        /// <summary>Hareket hızı çarpanı; 1'den büyük değerler botun arenada normalden hızlı koşmasını sağlar.</summary>
        public float speedScale = 1f;
        /// <summary>Hilenin 10 saniyelik döngünün yüzde kaçında açık kalacağını belirler; 1 sürekli açık, 0.5 yarı zamanlı demektir.</summary>
        [Range(0f, 1f)] public float duty = 1f;

        /// <summary>Verilen oyun zamanının 10 saniyelik döngü içinde duty oranının altında kalıp kalmadığına bakarak hilenin o an açık olup olmadığını döndürür.</summary>
        public bool IsOn(float time) => (time % 10f) / 10f < duty;
    }
}
