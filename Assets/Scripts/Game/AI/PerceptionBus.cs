using System;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Botların duyabildiği ses türleri (GDD 8.3.1).</summary>
    public enum SoundKind { Gunfire, Footstep, Channel }

    /// <summary>
    /// Oyun içi algı olaylarını (ses, yakından geçen mermi, isabet) botların işitme sistemine taşıyan statik olay veri yolu.
    /// </summary>
    public static class PerceptionBus
    {
        /// <summary>Bir karakter ateş ettiğinde, yürüdüğünde veya kanal açtığında tetiklenir.</summary>
        public static event Action<Character, Vector3, SoundKind> Sound;
        /// <summary>Bir mermi canlı bir rakibin yakından geçtiğinde tetiklenir.</summary>
        public static event Action<Character, Character, Vector3> NearMiss;
        /// <summary>Bir mermi bir karaktere isabet ettiğinde tetiklenir.</summary>
        public static event Action<Character, Character, Vector3> Hit;

        /// <summary>Ses olayını tüm dinleyicilere iletir.</summary>
        public static void RaiseSound(Character source, Vector3 position, SoundKind kind) => Sound?.Invoke(source, position, kind);

        /// <summary>Yakından geçen mermi olayını tüm dinleyicilere iletir.</summary>
        public static void RaiseNearMiss(Character shooter, Character victim, Vector3 bulletDir) => NearMiss?.Invoke(shooter, victim, bulletDir);

        /// <summary>İsabet olayını tüm dinleyicilere iletir.</summary>
        public static void RaiseHit(Character attacker, Character victim, Vector3 bulletDir) => Hit?.Invoke(attacker, victim, bulletDir);

        /// <summary>Maç yeniden başladığında eski olay aboneliklerini temizler.</summary>
        public static void Clear()
        {
            Sound = null;
            NearMiss = null;
            Hit = null;
        }
    }
}
