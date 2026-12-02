using System;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Bir oyun verisini (can, hedef mesafesi gibi) yanıt eğrisinden geçirerek 0 ile 1 arasında uygunluk puanına dönüştüren değerlendirme kriteri.
    /// BotAction varlıkları bu kriterlerden bir dizi barındırır ve Product metodunda her birinin Score metodunu çağırır.
    /// </summary>
    [Serializable]
    public sealed class Consideration
    {
        /// <summary>BotContext'ten hangi bilginin okunacağını seçer.</summary>
        [SerializeField] InputType input;
        /// <summary>0-1 arasına çekilmiş girdiyi eylem uygunluk puanına çeviren Unity yanıt eğrisi.</summary>
        [SerializeField] AnimationCurve curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);

        /// <summary>Bu kriterin okuduğu girdi türünü dışarıya açar.</summary>
        public InputType Input => input;
        /// <summary>Editörde veya testlerde incelemek üzere kriterin yanıt eğrisini dışarıya açar.</summary>
        public AnimationCurve Curve => curve;

        /// <summary>Unity serileştirmesinin yeni bir Consideration örneği oluşturabilmesi için gereken parametresiz kurucu.</summary>
        public Consideration() { }

        /// <summary>Kod içinden ve testlerden belirli bir girdi türü ve eğriyle Consideration oluşturur.</summary>
        public Consideration(InputType input, AnimationCurve curve)
        {
            this.input = input;
            this.curve = curve;
        }

        /// <summary>Inputs.Read ile mevcut girdi değerini alır, eğride değerlendirir ve sonucu 0 ile 1 arasına sıkıştırır; eğri yoksa 0 döndürür.</summary>
        public float Score(BotContext c)
        {
            if (curve == null) return 0f;
            return Mathf.Clamp01(curve.Evaluate(Inputs.Read(input, c)));
        }
    }
}
