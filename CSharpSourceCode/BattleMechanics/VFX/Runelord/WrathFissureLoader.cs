using System;
using System.IO;
using System.Text;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TOR_Core.Utilities;

namespace TOR_Core.BattleMechanics.VFX.Runelord
{
    // The source geometry belongs to Armory. Only the terrain-fitted copy is per cast.
    internal static class WrathFissureLoader
    {
        public delegate void WrathVertexDraper(Vec3 localPos, Vec3 localNorm, out Vec3 drapedPos,
            out Vec3 drapedNorm, out float alphaMultiplier);

        private struct Vertex
        {
            public Vec3 Position, Normal;
            public Vec2 Uv;
            public byte R, G, B, A;
        }

        private sealed class Geometry
        {
            public Vertex[] Vertices;
            public int[] Indices;
        }

        private static Geometry _geometry;

        internal static void Preload()
        {
            if (_geometry != null) return;
            try
            {
                using var file = File.OpenRead(System.IO.Path.Combine(TORPaths.TORArmoryModuleDataPath, "tor_wrath_blender_meshes.vmesh"));
                _geometry = ReadGeometry(file);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
            {
                TORCommon.Log("Cannot load Armory's Wrath fissure mesh: " + e.Message, NLog.LogLevel.Error);
            }
        }

        private static Geometry ReadGeometry(Stream file)
        {
            using var reader = new System.IO.BinaryReader(file, Encoding.ASCII, leaveOpen: true);
            if (reader.ReadUInt32() != 0x48534D56 || reader.ReadUInt32() != 1 || reader.ReadUInt32() != 1 ||
                Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadUInt16())) != "wrath_magma_seams")
                throw new InvalidDataException("Expected a single wrath_magma_seams mesh in VMSH version 1.");

            int vertices = reader.ReadInt32(), triangles = reader.ReadInt32();
            if (vertices <= 0 || vertices > 65535 || triangles <= 0 || triangles > 131072 ||
                file.Length - file.Position != vertices * 36L + triangles * 12L)
                throw new InvalidDataException("Invalid Wrath mesh size.");

            var geometry = new Geometry { Vertices = new Vertex[vertices], Indices = new int[triangles * 3] };
            for (int i = 0; i < vertices; i++)
            {
                var v = new Vertex
                {
                    Position = new Vec3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    Normal = new Vec3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    Uv = new Vec2(reader.ReadSingle(), reader.ReadSingle()),
                    R = reader.ReadByte(), G = reader.ReadByte(), B = reader.ReadByte(), A = reader.ReadByte()
                };
                if (!v.Position.IsValid || !v.Normal.IsValid || !v.Uv.IsValid)
                    throw new InvalidDataException("Invalid Wrath mesh vertex.");
                geometry.Vertices[i] = v;
            }
            for (int i = 0; i < geometry.Indices.Length; i++)
            {
                int index = reader.ReadInt32();
                if ((uint)index >= (uint)vertices) throw new InvalidDataException("Invalid Wrath mesh index.");
                geometry.Indices[i] = index;
            }
            return geometry;
        }

        private static bool ShouldDraw(float a, float b, float c, float za, float zb, float zc, float limit)
        {
            if (a <= 0.004f && b <= 0.004f && c <= 0.004f) return false;
            return Math.Max(za, Math.Max(zb, zc)) - Math.Min(za, Math.Min(zb, zc)) <= limit;
        }

        public static Mesh Create(Material mat, WrathVertexDraper draper, float maxTriHeightSpan = 0.65f, bool doubleSided = false)
        {
            var geometry = _geometry;
            if (geometry == null || mat == null || !mat.IsValid || draper == null) return null;
            var corners = new (int Id, float Height, float Alpha)[geometry.Vertices.Length];
            var mesh = Mesh.CreateMeshWithMaterial(mat);
            if (mesh == null || !mesh.IsValid) return null;
            var edit = mesh.LockEditDataWrite();
            try
            {
                for (int i = 0; i < corners.Length; i++)
                {
                    var v = geometry.Vertices[i];
                    draper(v.Position, v.Normal, out Vec3 position, out Vec3 normal, out float opacity);
                    float alpha = (v.A / 255f) * Math.Max(0f, Math.Min(1f, opacity));
                    uint color = new Color(v.R / 255f, v.G / 255f, v.B / 255f, alpha).ToUnsignedInteger();
                    corners[i] = (mesh.AddFaceCorner(position, normal, v.Uv, color, edit), position.z, alpha);
                }
                var indices = geometry.Indices;
                for (int i = 0; i < indices.Length; i += 3)
                {
                    var a = corners[indices[i]];
                    var b = corners[indices[i + 1]];
                    var c = corners[indices[i + 2]];
                    // Do not bridge discontinuities such as siege walls and cliff edges.
                    if (!ShouldDraw(a.Alpha, b.Alpha, c.Alpha, a.Height, b.Height, c.Height, maxTriHeightSpan)) continue;
                    mesh.AddFace(a.Id, b.Id, c.Id, edit);
                    if (doubleSided) mesh.AddFace(a.Id, c.Id, b.Id, edit);
                }
            }
            finally
            {
                mesh.UnlockEditDataWrite(edit);
            }
            mesh.RecomputeBoundingBox();
            return mesh;
        }
    }
}
