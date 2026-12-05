using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Yerde duran veya bir karakterin taşıdığı görev çekirdeği.</summary>
    public sealed class Core : MonoBehaviour
    {
        /// <summary>Çekirdeğin maç içindeki kimliği.</summary>
        public int Id { get; private set; }
        /// <summary>Çekirdeğin dünya konumu.</summary>
        public Vector3 Position => transform.position;
        /// <summary>Çekirdeği taşıyan karakter; yerdeyken boş.</summary>
        public Character Carrier { get; private set; }
        /// <summary>Çekirdeğin yerde olup olmadığını bildirir.</summary>
        public bool OnGround => Carrier == null;

        /// <summary>Yeni çekirdeğe kimliğini verir.</summary>
        internal void Init(int id) => Id = id;

        /// <summary>Çekirdeği alır ve taşıyanın başının üstüne taşır.</summary>
        internal void PickUp(Character carrier)
        {
            Carrier = carrier;
            FollowCarrier();
        }

        /// <summary>Çekirdeği taşıyanın başının üstünde tutar.</summary>
        internal void FollowCarrier() => transform.position = Carrier.transform.position + Vector3.up * 2f;

        /// <summary>Çekirdeği taşıyanın öldüğü yere bırakır.</summary>
        internal void Drop()
        {
            transform.position = Carrier.transform.position;
            Carrier = null;
        }
    }
}
