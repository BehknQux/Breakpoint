using UnityEngine;

namespace Breakpoint.Game.Visual
{
    [DisallowMultipleComponent]
    public sealed class RoofHider : MonoBehaviour
    {
        [SerializeField] Rect footprint;
        [SerializeField] Renderer[] roofRenderers;

        bool hidden;

        public void Configure(Rect bounds, Renderer[] renderers)
        {
            footprint = bounds;
            roofRenderers = renderers;
        }

        void OnEnable()
        {
            if (!Application.isBatchMode && roofRenderers != null && roofRenderers.Length > 0)
                InvokeRepeating(nameof(CheckOccupancy), 0f, 0.25f);
        }

        void CheckOccupancy()
        {
            foreach (var character in FindObjectsByType<Character>())
            {
                Vector3 point = character.transform.position;
                if (!footprint.Contains(new Vector2(point.x, point.z))) continue;
                SetHidden(true);
                return;
            }

            SetHidden(false);
        }

        void OnDisable()
        {
            CancelInvoke(nameof(CheckOccupancy));
            if (hidden) SetHidden(false);
        }

        void SetHidden(bool value)
        {
            if (hidden == value) return;
            hidden = value;
            foreach (var renderer in roofRenderers)
                if (renderer != null) renderer.forceRenderingOff = value;
        }
    }
}
