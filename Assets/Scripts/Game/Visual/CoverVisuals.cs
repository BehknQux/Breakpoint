using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game.Visual
{
    sealed class CoverVisuals
    {
        const int BatchSize = 511;
        readonly Transform root;
        readonly List<MeshRenderer> originals = new();
        readonly List<Batch> batches = new();

        sealed class Batch
        {
            public Mesh Mesh;
            public int Submesh;
            public RenderParams Parameters;
            public Matrix4x4[] Matrices;
        }

        public CoverVisuals(Transform root, WinterModel model)
        {
            this.root = root;
            var tilesByLayer = new Dictionary<int, List<Matrix4x4>>();
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.enabled || renderer.forceRenderingOff ||
                    !renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null)
                    continue;

                Bounds bounds = filter.sharedMesh.bounds;
                Transform block = renderer.transform;
                Vector3 scale = block.lossyScale;
                int columns = Mathf.Max(1, Mathf.RoundToInt(bounds.size.x * Mathf.Abs(scale.x)));
                int rows = Mathf.Max(1, Mathf.RoundToInt(bounds.size.z * Mathf.Abs(scale.z)));
                float width = bounds.size.x / columns;
                float depth = bounds.size.z / rows;
                int layer = renderer.gameObject.layer;
                if (!tilesByLayer.TryGetValue(layer, out var tiles)) tilesByLayer.Add(layer, tiles = new());

                // Kenar sıraları da dahil, modelin dış ölçüleri küpün sınırlarına oturur.
                Vector3 tileScale = new(width, bounds.size.y * 0.5f, depth);
                for (int z = 0; z < rows; z++)
                for (int x = 0; x < columns; x++)
                {
                    Vector3 center = bounds.min + new Vector3((x + 0.5f) * width, 0f, (z + 0.5f) * depth);
                    tiles.Add(block.localToWorldMatrix * Matrix4x4.TRS(center, Quaternion.identity, tileScale));
                }
                originals.Add(renderer);
            }

            foreach (var pair in tilesByLayer)
            foreach (var part in model.Parts)
            for (int slot = 0; slot < Mathf.Min(part.Mesh.subMeshCount, part.Materials.Length); slot++)
            {
                var material = part.Materials[slot];
                if (material == null) continue;
                var tiles = pair.Value;
                for (int first = 0; first < tiles.Count; first += BatchSize)
                {
                    var matrices = new Matrix4x4[Mathf.Min(BatchSize, tiles.Count - first)];
                    for (int i = 0; i < matrices.Length; i++)
                        matrices[i] = tiles[first + i] * part.LocalMatrix;
                    batches.Add(new Batch
                    {
                        Mesh = part.Mesh,
                        Submesh = slot,
                        Parameters = new RenderParams(material)
                        {
                            layer = pair.Key,
                            shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On,
                            receiveShadows = true,
                        },
                        Matrices = matrices,
                    });
                }
            }

            if (batches.Count == 0) return;
            foreach (var renderer in originals) renderer.forceRenderingOff = true;
        }

        public void Draw()
        {
            if (root == null || !root.gameObject.activeInHierarchy) return;
            foreach (var batch in batches)
                Graphics.RenderMeshInstanced(batch.Parameters, batch.Mesh, batch.Submesh, batch.Matrices);
        }

        public void Restore()
        {
            foreach (var renderer in originals)
                if (renderer != null) renderer.forceRenderingOff = false;
        }
    }
}
