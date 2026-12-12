using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    /// <summary>Creates owned instances of imported Armory meshes.</summary>
    internal static class ChainStrokeFactory
    {
        internal static Mesh Create(Material material, string resourceName, uint color, float localScale = 1f)
        {
            if (material == null || !material.IsValid)
                throw new ArgumentException("A valid caller-supplied material is required.", "material");
            if (string.IsNullOrEmpty(resourceName))
                throw new ArgumentException("An imported mesh resource name is required.", "resourceName");

            Mesh source = Mesh.GetFromResource(resourceName);
            if (source == null || !source.IsValid)
            {
                Debug.Print("[TOR_Core] Missing imported Armory mesh " + resourceName);
                return null;
            }
            Mesh mesh = source.CreateCopy();
            if (mesh == null || !mesh.IsValid) return null;
            mesh.SetMaterial(material);
            mesh.Color = color;
            mesh.VisibilityMask = VisibilityMaskFlags.Final;
            MatrixFrame frame = source.GetLocalFrame();
            if (localScale != 1f) frame.rotation.ApplyScaleLocal(localScale);
            mesh.SetLocalFrame(frame);
            return mesh;
        }

        internal const int VariantCount = 4;

        // Preserve the legacy path sampler's RNG consumption so strike timing and aim remain unchanged.
        internal static int SelectVariant(Random random, int legacySegments)
        {
            int variant = random.Next(VariantCount);
            int remainingSamples = (3 * legacySegments) - 2;
            for (int i = 0; i < remainingSamples; i++) random.NextDouble();
            return variant;
        }

        internal static string VariantResource(string family, int variant, string layer) =>
            "tor_hv_chain_" + family + "_v" + variant.ToString("00") + "_" + layer;

        internal static string IndexedResource(string family, int index, string layer) =>
            "tor_hv_chain_" + family + "_" + index.ToString("00") + "_" + layer;
    }
}
