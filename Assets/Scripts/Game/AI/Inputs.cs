using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// BotContext içindeki ham verileri okuyup Consideration eğrilerinin beklediği 0-1 aralığına normalize eden yardımcı sınıf.
    /// Consideration.Score her değerlendirmede bu sınıfın Read metodunu çağırır.
    /// </summary>
    public static class Inputs
    {
        /// <summary>Seçilen InputType değerine göre botun canını, hedef uzaklığını veya son görülmeden beri geçen süreyi 0 ile 1 arasında normalize edilmiş sayı olarak döndürür.</summary>
        public static float Read(InputType input, BotContext c)
        {
            switch (input)
            {
                case InputType.Health:
                    return c.MaxHealth > 0f ? Mathf.Clamp01(c.Health / c.MaxHealth) : 0f;
                case InputType.TargetDistance:
                    return c.Range > 0f ? Mathf.Clamp01(c.TargetDistance / c.Range) : 0f;
                case InputType.TimeSinceSeen:
                    return c.Settings.memoryDuration > 0f ? Mathf.Clamp01(c.TimeSinceSeen / c.Settings.memoryDuration) : 1f;
                default:
                    return 0f;
            }
        }
    }
}
