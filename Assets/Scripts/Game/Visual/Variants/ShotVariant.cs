using UnityEngine;

namespace Breakpoint.Game.Visual
{
    /// <summary>Atış efekti denemelerinin ortak yüzü: zaman dışarıdan verilir, böylece kare kare kaydedilebilir.</summary>
    public abstract class ShotVariant : MonoBehaviour
    {
        public virtual float Duration => 0.45f;
        public abstract void Init(Vector3 from, Vector3 to, Color team, bool hit);
        public abstract void Render(float age);
    }
}
