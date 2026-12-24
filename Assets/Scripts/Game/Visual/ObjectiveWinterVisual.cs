using UnityEngine;
using UnityEngine.Rendering;

namespace Breakpoint.Game.Visual
{
    sealed class ObjectiveWinterVisual : MonoBehaviour
    {
        static readonly Color EmptyColor = new(0.36f, 0.49f, 0.61f);
        Renderer oldBody;
        WinterModel.Instance model;
        TrailRenderer trail;
        LineRenderer beam;
        Vector3 lastPosition;
        Character lastCarrier;
        int lastTeam = int.MinValue;
        int lastStep = -1;

        public void Init(WinterModel prefab, Material particles, bool core)
        {
            oldBody = GetComponentInChildren<MeshRenderer>();
            model = prefab.Create(transform);
            if (oldBody != null) oldBody.forceRenderingOff = true;
            if (!core)
            {
                if (particles == null) return;
                // Kulenin üstünde takım renkli ışık sütunu; boyu kalan süreyi gösterir.
                var column = new GameObject("Tower beam");
                column.transform.SetParent(transform, false);
                beam = column.AddComponent<LineRenderer>();
                beam.sharedMaterial = particles;
                beam.useWorldSpace = false;
                beam.shadowCastingMode = ShadowCastingMode.Off;
                beam.receiveShadows = false;
                beam.positionCount = 2;
                beam.startWidth = 0.55f;
                beam.endWidth = 0.35f;
                beam.enabled = false;
                return;
            }
            model.SetTeam(new Color(0.45f, 0.87f, 1f), 1.1f);
            if (particles == null) return;

            var ribbon = new GameObject("Core trail");
            ribbon.layer = model.Root.gameObject.layer;
            ribbon.transform.SetParent(model.Root, false);
            trail = ribbon.AddComponent<TrailRenderer>();
            trail.sharedMaterial = particles;
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.time = 0.6f;
            trail.minVertexDistance = 0.12f;
            trail.startWidth = 0.28f;
            trail.endWidth = 0.035f;
            trail.startColor = new Color(0.65f, 0.9f, 1f, 0.95f);
            trail.endColor = new Color(0.4f, 0.8f, 1f, 0f);
            trail.emitting = false;
        }

        public void DrawTower(Tower tower, float cashoutTime)
        {
            float fraction = Mathf.Clamp01(tower.TimeLeft / Mathf.Max(0.01f, cashoutTime));
            int step = Mathf.RoundToInt(fraction * 60f);
            if (tower.OwnerTeam == lastTeam && step == lastStep) return;
            lastTeam = tower.OwnerTeam;
            lastStep = step;
            Color tint = tower.IsEmpty ? EmptyColor : WinterModel.ReadColor(oldBody != null ? oldBody.sharedMaterial : null);
            float brightness = tower.IsEmpty ? 0.12f : Mathf.Lerp(0.35f, 2.6f, step / 60f);
            model.SetTeam(tint, brightness);
            if (beam == null) return;
            beam.enabled = !tower.IsEmpty;
            beam.SetPosition(0, Vector3.up * 4.2f);
            beam.SetPosition(1, Vector3.up * (4.2f + 9f * step / 60f));
            beam.startColor = new Color(tint.r, tint.g, tint.b, 0.9f);
            beam.endColor = new Color(tint.r, tint.g, tint.b, 0.35f);
        }

        public void DrawCore(Core core)
        {
            float phase = Time.time + core.Id * 0.35f;
            model.Root.localPosition = Vector3.up * (0.43f + Mathf.Sin(phase * 3.2f) * 0.12f);
            model.Root.localRotation = Quaternion.Euler(12f, phase * 95f, 10f);
            if (trail == null) return;
            if (lastCarrier != core.Carrier || (lastPosition - core.Position).sqrMagnitude > 9f) trail.Clear();
            trail.emitting = core.Carrier != null;
            lastCarrier = core.Carrier;
            lastPosition = core.Position;
        }
    }
}
