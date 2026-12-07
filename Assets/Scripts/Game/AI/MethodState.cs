using System.Runtime.CompilerServices;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Vur-kaç saldırı döngüsünün aşamaları.</summary>
    public enum HitAndRunPhase { Burst, ToCover, InCover, Peek }

    /// <summary>
    /// Botun yöntemine (Method) özel geçici çatışma durumu.
    /// BotContext'e alan eklemeden ConditionalWeakTable ile her bota bir örnek bağlanır.
    /// </summary>
    public sealed class MethodState
    {
        static readonly ConditionalWeakTable<BotContext, MethodState> states =
            new ConditionalWeakTable<BotContext, MethodState>();

        /// <summary>Pusucu bu çatışmada ilk ateşi açtı mı?</summary>
        public bool AmbushOpened;
        /// <summary>Pusucunun son gözlenen ateş zamanı.</summary>
        public float AmbushLastFireTime = float.NegativeInfinity;
        /// <summary>Pusucunun en son ateş açtığı hedef; ilk ateş bedeli için.</summary>
        public Character LastFiredTarget;

        /// <summary>Gölgenin son gözlenen ateş zamanı.</summary>
        public float ShadowLastFireTime = float.NegativeInfinity;
        /// <summary>Gölge daha önce en az bir kez ateş etti mi?</summary>
        public bool ShadowHasFirePos;
        /// <summary>Gölgenin son ateş ettiği konum; aynı yerden ikinci ateşi engeller.</summary>
        public Vector3 ShadowLastFirePos;
        /// <summary>Gölge şu an yeni bir noktaya yer değiştiriyor mu?</summary>
        public bool ShadowRelocating;
        /// <summary>Gölgenin gitmekte olduğu yeni konum.</summary>
        public Vector3 ShadowSpot;
        /// <summary>Gölgenin yeni yer araması için 0.6 saniyelik pencerenin bitiş zamanı.</summary>
        public float ShadowSearchDeadline;

        /// <summary>Vur-kaç saldırı döngüsünün mevcut aşaması.</summary>
        public HitAndRunPhase HitRunPhase;
        /// <summary>Vur-kaç serisinde atılan mermi sayısı.</summary>
        public int HitRunBurstCount;
        /// <summary>Vur-kaç için son gözlenen ateş zamanı.</summary>
        public float HitRunLastFireTime = float.NegativeInfinity;
        /// <summary>Vur-kaçın son ateş ettiği konum; yeni çıkış açısı buradan en az 3 m uzak seçilir.</summary>
        public Vector3 HitRunLastFirePos;
        /// <summary>Vur-kaçın gittiği siper ya da yeni çıkış noktası.</summary>
        public Vector3 HitRunSpot;
        /// <summary>Siperde beklemenin biteceği oyun zamanı.</summary>
        public float HitRunWaitUntil;

        /// <summary>Çekilerek savaşta vur-kaç seri sayacı.</summary>
        public int RetreatBurstCount;
        /// <summary>Çekilerek savaşta ateşsiz geri çekilmenin biteceği oyun zamanı.</summary>
        public float RetreatHoldUntil;
        /// <summary>Çekilerek savaşta son gözlenen ateş zamanı.</summary>
        public float RetreatLastFireTime = float.NegativeInfinity;

        /// <summary>Verilen bot bağlamının yöntem durumunu döndürür; yoksa oluşturur.</summary>
        public static MethodState For(BotContext c) => states.GetOrCreateValue(c);
    }
}
