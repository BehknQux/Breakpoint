using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Çekirdek yatırılan, el değiştirebilen görev kulesi.</summary>
    public sealed class Tower : MonoBehaviour
    {
        /// <summary>Kulenin maç içindeki kimliği.</summary>
        public int Id { get; private set; }
        /// <summary>Kulenin zemindeki dünya konumu.</summary>
        public Vector3 Position => transform.position;
        /// <summary>Kuleyi tutan takım; kule boşsa -1.</summary>
        public int OwnerTeam { get; private set; } = -1;
        /// <summary>Kulenin boş olup olmadığını bildirir.</summary>
        public bool IsEmpty => OwnerTeam < 0;
        /// <summary>Ödüle kalan saniye; kule boşsa sıfır.</summary>
        public float TimeLeft { get; private set; }
        /// <summary>Yatırma ve çalma yarıçapı.</summary>
        public float Radius { get; private set; }

        /// <summary>Kuleye çekirdek yatıran veya kuleyi çalan karakter.</summary>
        internal Character Channeler { get; set; }
        /// <summary>Yatırma veya çalmanın başladığı oyun zamanı.</summary>
        internal float ChannelStartedAt { get; set; }

        /// <summary>Kulenin gövdesini çizen bileşen.</summary>
        Renderer body;
        /// <summary>Kule boşalınca geri takılan varsayılan materyal.</summary>
        Material emptyMaterial;
        /// <summary>Boş kule gövdesini gri yapan renk ayarı.</summary>
        MaterialPropertyBlock emptyColor;

        /// <summary>Yeni kulenin kimliğini, yarıçapını ve boş görünümünü kurar.</summary>
        internal void Init(int id, float radius, Renderer renderer)
        {
            Id = id;
            Radius = radius;
            body = renderer;
            emptyMaterial = body.sharedMaterial;
            emptyColor = new MaterialPropertyBlock();
            emptyColor.SetColor("_BaseColor", Color.gray);
            emptyColor.SetColor("_Color", Color.gray);
            SetOwner(-1, null, 0f);
        }

        /// <summary>Kulenin sahibini, rengini ve kalan süresini günceller.</summary>
        internal void SetOwner(int team, Material material, float timeLeft)
        {
            OwnerTeam = team;
            TimeLeft = timeLeft;
            Channeler = null;
            body.sharedMaterial = IsEmpty ? emptyMaterial : material;
            body.SetPropertyBlock(IsEmpty ? emptyColor : null);
        }

        /// <summary>Kulenin geri sayımından geçen süreyi düşer.</summary>
        internal void Advance(float elapsed) => TimeLeft -= elapsed;
    }
}
