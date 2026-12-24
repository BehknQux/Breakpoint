using System;
using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game.Visual
{
    // FBX'ten yalnızca ağları alır; sahneye çarpıştırıcı veya davranış eklemez.
    sealed class WinterModel
    {
        internal static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        internal static readonly int Emission = Shader.PropertyToID("_EmissionColor");

        internal sealed class Part
        {
            public Mesh Mesh;
            public Material[] Materials;
            public bool[] TeamSlots;
            public Matrix4x4 LocalMatrix;
        }

        internal sealed class Instance
        {
            public Transform Root;
            public readonly List<(MeshRenderer Renderer, int Slot)> TeamSlots = new();
            readonly MaterialPropertyBlock tint = new();

            public void SetTeam(Color color, float brightness)
            {
                tint.SetColor(BaseColor, color);
                tint.SetColor(Emission, color * brightness);
                foreach (var (renderer, slot) in TeamSlots)
                    renderer.SetPropertyBlock(tint, slot);
            }
        }

        readonly GameObject prefab;
        readonly Dictionary<MeshFilter, Part> parts = new();
        readonly string name;
        public IEnumerable<Part> Parts => parts.Values;

        WinterModel(string name, GameObject prefab)
        {
            this.name = name;
            this.prefab = prefab;
        }

        public static WinterModel Load(string name, Shader surface, List<Material> ownedMaterials)
        {
            var prefab = Resources.Load<GameObject>("Winter/" + name);
            if (prefab == null) return null;
            var model = new WinterModel(name, prefab);
            var materials = new Dictionary<Material, Material>();
            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null || !filter.TryGetComponent(out MeshRenderer renderer)) continue;
                var slots = renderer.sharedMaterials;
                if (slots.Length == 0) continue;
                var teamSlots = new bool[slots.Length];
                for (int i = 0; i < slots.Length; i++)
                {
                    var source = slots[i];
                    if (source == null) continue;
                    teamSlots[i] = source.name.StartsWith("Team_", StringComparison.Ordinal);
                    if (!materials.TryGetValue(source, out var material))
                    {
                        bool glow = source.name.StartsWith("Glow_", StringComparison.Ordinal);
                        Color color = ReadColor(source);
                        material = surface != null ? new Material(surface) : new Material(source);
                        material.name = source.name;
                        material.enableInstancing = true;
                        if (material.HasProperty(BaseColor)) material.SetColor(BaseColor, color);
                        if (material.HasProperty(Emission) && (glow || teamSlots[i]))
                        {
                            material.EnableKeyword("_EMISSION");
                            material.SetColor(Emission, color * (glow ? 1.5f : 0.8f));
                        }
                        ownedMaterials.Add(material);
                        materials.Add(source, material);
                    }
                    slots[i] = material;
                }
                model.parts.Add(filter, new Part
                {
                    Mesh = filter.sharedMesh,
                    Materials = slots,
                    TeamSlots = teamSlots,
                    LocalMatrix = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix,
                });
            }
            return model.parts.Count > 0 ? model : null;
        }

        public Instance Create(Transform parent)
        {
            var instance = new Instance { Root = new GameObject(name).transform };
            instance.Root.SetParent(parent, false);
            instance.Root.gameObject.layer = parent.gameObject.layer;
            AddParts(prefab.transform, instance.Root, instance);
            return instance;
        }

        void AddParts(Transform source, Transform target, Instance instance)
        {
            if (source.TryGetComponent(out MeshFilter filter) && parts.TryGetValue(filter, out var part))
            {
                target.gameObject.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
                var renderer = target.gameObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = part.Materials;
                for (int i = 0; i < part.TeamSlots.Length; i++)
                    if (part.TeamSlots[i]) instance.TeamSlots.Add((renderer, i));
            }
            foreach (Transform child in source)
            {
                if (!child.gameObject.activeSelf) continue;
                var node = new GameObject(child.name).transform;
                node.gameObject.layer = target.gameObject.layer;
                node.SetParent(target, false);
                node.SetLocalPositionAndRotation(child.localPosition, child.localRotation);
                node.localScale = child.localScale;
                AddParts(child, node, instance);
            }
        }

        public static Color ReadColor(Material material)
        {
            if (material == null) return Color.white;
            if (material.HasProperty(BaseColor)) return material.GetColor(BaseColor);
            return material.HasProperty("_Color") ? material.GetColor("_Color") : Color.white;
        }
    }
}
