using System;
using UnityEngine;

namespace Workbench.Demo
{
    public sealed class FlightLodAssets : ScriptableObject
    {
        [Serializable]
        sealed class Family
        {
            public string name;
            public Mesh[] meshes;
            public TextAsset silhouettes;
        }

        [SerializeField] Family[] families;

        public PartLods Place(string familyName, string id, Transform parent, Material material,
            Vector3 position, Quaternion rotation, float scale)
        {
            var family = Array.Find(families, candidate => candidate.name == familyName);
            if (family == null) throw new InvalidOperationException($"Missing flight LOD family: {familyName}");
            var hardware = new GameObject(id);
            hardware.transform.SetParent(parent, false);
            hardware.transform.SetLocalPositionAndRotation(position, rotation);
            hardware.transform.localScale = Vector3.one * scale;
            var part = hardware.AddComponent<PartLods>();
            hardware.GetComponent<MeshRenderer>().sharedMaterial = material;
            part.Configure(id, family.meshes, family.silhouettes);
            return part;
        }
    }
}
