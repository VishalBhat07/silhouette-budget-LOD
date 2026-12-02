using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Workbench
{
    // The shaded secondary endpoint uses display RGB and the original scene camera.
    // Inactive parts keep reference meshes so offscreen shadow casters remain consistent.
    sealed class AllocationShadedCapture : IDisposable
    {
        readonly IReadOnlyList<PartLods> parts;
        readonly MeshFilter[] filters;
        readonly Mesh[] originals;
        readonly RenderTexture target;
        readonly Texture2D texture;
        readonly Color32[] reference;

        internal AllocationShadedCapture(int width, int height, IReadOnlyList<PartLods> parts)
        {
            this.parts = parts;
            filters = parts.Select(part => part.GetComponent<MeshFilter>()).ToArray();
            originals = new Mesh[parts.Count];
            target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave };
            reference = new Color32[width * height];
        }

        internal void SetReference(Camera camera, int[] selection)
        {
            Render(camera, selection);
            texture.GetRawTextureData<Color32>().CopyTo(reference);
        }

        internal double Measure(Camera camera, int[] selection)
        {
            Render(camera, selection);
            var candidate = texture.GetRawTextureData<Color32>();
            long difference = 0;
            for (int index = 0; index < reference.Length; index++)
            {
                var a = reference[index];
                var b = candidate[index];
                difference += Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b);
            }
            return difference / (255d * 3 * reference.Length);
        }

        void Render(Camera camera, int[] selection)
        {
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            for (int part = 0; part < parts.Count; part++) originals[part] = filters[part].sharedMesh;
            try
            {
                for (int part = 0; part < parts.Count; part++)
                    filters[part].sharedMesh = parts[part].MeshAt(selection[part] >= 0 ? selection[part] : parts[part].FinestLevel);
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            }
            finally
            {
                for (int part = 0; part < parts.Count; part++) filters[part].sharedMesh = originals[part];
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
            }
        }

        public void Dispose()
        {
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.DestroyImmediate(texture);
        }
    }
}
