using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace TOR_Core.BattleMechanics.VFX.Heavens
{
    /// <summary>Layout-driven renderer backed only by imported Armory meshes.</summary>
    internal sealed class HarmonicStars
    {
        private const float TraceSeconds = .44f;
        private const float SweepFraction = .24f;
        private const string CoreLayer = "tor_hv_constellation_cores_default";
        private const string HaloLayer = "tor_hv_constellation_halo_default";
        private const string CoreStar = "tor_hv_constellation_star_core";
        private const string HaloStar1 = "tor_hv_constellation_star_halo_1";
        private const string HaloStar2 = "tor_hv_constellation_star_halo_2";
        private const string Bead2 = "tor_hv_constellation_bead_2";
        private const string Bead3 = "tor_hv_constellation_bead_3";
        private const string SweepMesh = "tor_hv_constellation_sweep";
        private const string FirstTraceMesh = "tor_hv_constellation_trace_first";
        private const string SecondTraceMesh = "tor_hv_constellation_trace_second";
        private static readonly Vec3 DefaultFirst = new Vec3(-.214f, .132f, .083f);
        private static readonly Vec3 DefaultSecond = new Vec3(.177f, .170f, .012f);
        private static readonly Vec3 DefaultThird = new Vec3(.058f, .227f, -.139f);
        private static readonly ConditionalWeakTable<Mission, Dictionary<ConstellationLayout, Geometry>> GeometryByMission =
            new ConditionalWeakTable<Mission, Dictionary<ConstellationLayout, Geometry>>();

        private readonly GameEntity _drawingEntity;
        private readonly ConstellationLayout _layout;
        private Mesh[] _cores, _halos;
        private Mesh _sweep;
        private Mesh _firstStroke, _secondStroke;
        private bool _sweepVisible;
        private bool _released;
        private uint _lastCoreColor, _lastHaloColor;
        private bool _hasColor;
        private static bool _missingAssetLogged;

        private HarmonicStars(GameEntity drawingEntity, ConstellationLayout layout, Geometry geometry, Material material)
        {
            _drawingEntity = drawingEntity;
            _layout = layout;
            try
            {
                _cores = Attach(geometry.Cores, material);
                _halos = Attach(geometry.Halos, material);
                if (geometry.Sweep != null)
                {
                    _sweep = Attach(geometry.Sweep, material);
                    if (_sweep == null || !_sweep.IsValid)
                        throw new InvalidOperationException("Failed to copy the imported Armory constellation sweep.");
                    _sweep.VisibilityMask = 0;
                }
                if (geometry.FirstStroke != null)
                {
                    _firstStroke = Attach(geometry.FirstStroke, material);
                    if (_firstStroke == null || !_firstStroke.IsValid)
                        throw new InvalidOperationException("Failed to copy the imported Armory constellation trace.");
                }
                if (geometry.SecondStroke != null)
                {
                    _secondStroke = Attach(geometry.SecondStroke, material);
                    if (_secondStroke == null || !_secondStroke.IsValid)
                        throw new InvalidOperationException("Failed to copy the imported Armory constellation trace.");
                }
            }
            catch
            {
                RemoveMeshes(ref _cores);
                RemoveMeshes(ref _halos);
                RemoveMesh(ref _sweep);
                RemoveMesh(ref _firstStroke);
                RemoveMesh(ref _secondStroke);
                throw;
            }
        }

        internal static HarmonicStars Create(GameEntity drawingEntity, Material material, ConstellationLayout layout, bool cacheForMission)
        {
            if (drawingEntity == null || !drawingEntity.WeakEntity.IsValid ||
                material == null || !material.IsValid || layout.Count < 1 || layout.Count > 3)
                return null;

            Geometry geometry;
            Mission mission = cacheForMission ? Mission.Current : null;
            if (cacheForMission && mission != null)
            {
                var byLayout = GeometryByMission.GetValue(mission, _ => new Dictionary<ConstellationLayout, Geometry>());
                lock (byLayout)
                {
                    if (!byLayout.TryGetValue(layout, out geometry))
                    {
                        geometry = new Geometry(layout, material);
                        if (!geometry.Ready) return MissingAsset();
                        byLayout.Add(layout, geometry);
                    }
                }
            }
            else
            {
                // Editor previews use imported assets too, but skip mission-wide geometry caching.
                geometry = new Geometry(layout, material);
                if (!geometry.Ready) return MissingAsset();
            }

            return new HarmonicStars(drawingEntity, layout, geometry, material);
        }

        private static HarmonicStars MissingAsset()
        {
            if (!_missingAssetLogged)
            {
                Debug.Print("[TOR_Core] Harmonic constellation is missing one or more imported Armory tor_hv_constellation meshes.");
                _missingAssetLogged = true;
            }
            return null;
        }

        private Mesh[] Attach(Mesh[] meshes, Material material)
        {
            var attached = new Mesh[meshes.Length];
            try
            {
                for (int i = 0; i < meshes.Length; i++)
                {
                    attached[i] = Attach(meshes[i], material);
                    if (attached[i] == null || !attached[i].IsValid)
                        throw new InvalidOperationException("Failed to copy an imported Armory constellation mesh.");
                }
                return attached;
            }
            catch
            {
                RemoveMeshes(ref attached);
                throw;
            }
        }

        private Mesh Attach(Mesh mesh, Material material)
        {
            if (mesh == null) return null;
            if (!mesh.IsValid)
                throw new InvalidOperationException("An imported Armory constellation mesh became invalid.");
            Mesh instance = mesh.CreateCopy();
            if (instance == null || !instance.IsValid)
                throw new InvalidOperationException("Failed to copy an imported Armory constellation mesh.");
            instance.SetLocalFrame(mesh.GetLocalFrame());
            instance.SetMaterial(material);
            instance.VisibilityMask = VisibilityMaskFlags.Final;
            _drawingEntity.AddMesh(instance);
            return instance;
        }

        internal void Draw(float age, float brightness, float opacity, float beatPhase)
        {
            if (_released || _drawingEntity == null || !_drawingEntity.WeakEntity.IsValid)
                return;

            float b = Clamp(brightness);
            float o = Clamp(opacity);
            uint coreColor = Tint(_layout.CoreColor, b, o);
            uint haloColor = Tint(_layout.HaloColor, b, o);
            if (!_hasColor || coreColor != _lastCoreColor)
            {
                for (int i = 0; i < _cores.Length; i++) _cores[i].Color = coreColor;
                _lastCoreColor = coreColor;
            }
            if (!_hasColor || haloColor != _lastHaloColor)
            {
                for (int i = 0; i < _halos.Length; i++) _halos[i].Color = haloColor;
                _lastHaloColor = haloColor;
            }
            _hasColor = true;

            DrawSweep(beatPhase, b, o);
            if (_firstStroke == null)
                return;
            if (age >= TraceSeconds)
            {
                RemoveMesh(ref _firstStroke);
                RemoveMesh(ref _secondStroke);
                return;
            }

            float fade = Clamp((TraceSeconds - age) / .16f);
            Trace(_firstStroke, _layout.First, _layout.Second - _layout.First,
                _layout.FirstScale, _layout.SecondScale, age / .14f,
                fade, _layout.HaloColor, b, o, DefaultSecond - DefaultFirst);
            if (_secondStroke != null)
                Trace(_secondStroke, _layout.Second, _layout.Third - _layout.Second,
                    _layout.SecondScale, _layout.ThirdScale, (age - .115f) / .13f,
                    fade, _layout.HaloColor, b, o, DefaultThird - DefaultSecond);
        }

        private void DrawSweep(float beatPhase, float brightness, float opacity)
        {
            if (_sweep == null)
                return;
            bool visible = _layout.Count >= 2 && _layout.Sweep && beatPhase >= 0f &&
                beatPhase < SweepFraction && opacity > 0f;
            if (visible != _sweepVisible)
            {
                _sweep.VisibilityMask = visible ? VisibilityMaskFlags.Final : 0;
                _sweepVisible = visible;
            }
            if (!visible)
                return;

            float t = Clamp(beatPhase / SweepFraction);
            float scale = _layout.FirstScale + (_layout.SecondScale - _layout.FirstScale) * t;
            var frame = MatrixFrame.Identity;
            frame.rotation.ApplyScaleLocal(Math.Max(.001f, scale));
            float arc = 4f * t * (1f - t);
            frame.origin = _layout.First + (_layout.Second - _layout.First) * t +
                Vec3.Up * (.139f * arc) + Vec3.Forward * (.036f * arc);
            _sweep.SetLocalFrame(frame);

            float envelope = Clamp(t / .12f) * Clamp((1f - t) / .25f);
            _sweep.Color = TintToward(_layout.HaloColor, new Color(.40f, .84f, 1f, 1f), .30f,
                brightness, opacity * envelope);
        }

        private static void Trace(Mesh mesh, Vec3 origin, Vec3 tip, float startScale, float endScale,
            float progress, float fade, uint packedHalo, float brightness, float opacity, Vec3 sourceTip)
        {
            Vec3 sourceUp = sourceTip.Length <= .00001f ? Vec3.Up : sourceTip.NormalizedCopy();
            Vec3 targetUp = tip.Length <= .00001f ? sourceUp : tip.NormalizedCopy();
            Vec3 sourceSide = Perpendicular(sourceUp);
            Vec3 sourceFront = Vec3.CrossProduct(sourceUp, sourceSide).NormalizedCopy();
            Vec3 targetSide = Perpendicular(targetUp);
            Vec3 targetFront = Vec3.CrossProduct(targetUp, targetSide).NormalizedCopy();
            float widthScale = (startScale + endScale) * .5f;
            float lengthScale = tip.Length <= .00001f ? .001f : tip.Length / sourceTip.Length;
            float amount = Math.Max(.001f, Clamp(progress));
            Vec3 x = MapAxis(Vec3.Side, sourceSide, sourceFront, sourceUp, targetSide, targetFront, targetUp, widthScale, lengthScale, amount);
            Vec3 y = MapAxis(Vec3.Forward, sourceSide, sourceFront, sourceUp, targetSide, targetFront, targetUp, widthScale, lengthScale, amount);
            Vec3 z = MapAxis(Vec3.Up, sourceSide, sourceFront, sourceUp, targetSide, targetFront, targetUp, widthScale, lengthScale, amount);
            var frame = new MatrixFrame(new Mat3(x, y, z), origin);
            mesh.SetLocalFrame(frame);
            mesh.Color = TintToward(packedHalo, new Color(.26f, .75f, 1f, 1f), .5f,
                brightness, progress <= 0f ? 0f : opacity * fade);
        }

        private static Vec3 Perpendicular(Vec3 direction)
        {
            Vec3 side = Vec3.CrossProduct(Vec3.Forward, direction);
            if (side.LengthSquared < .0001f) side = Vec3.CrossProduct(Vec3.Up, direction);
            return side.NormalizedCopy();
        }

        private static Vec3 MapAxis(Vec3 axis, Vec3 sourceSide, Vec3 sourceFront, Vec3 sourceUp,
            Vec3 targetSide, Vec3 targetFront, Vec3 targetUp, float widthScale, float lengthScale, float progress)
        {
            float x = Vec3.DotProduct(axis, sourceSide) * widthScale * progress;
            float y = Vec3.DotProduct(axis, sourceFront) * widthScale * progress;
            float z = Vec3.DotProduct(axis, sourceUp) * lengthScale * progress;
            return targetSide * x + targetFront * y + targetUp * z;
        }

        private void RemoveMesh(ref Mesh mesh)
        {
            if (mesh == null)
                return;
            if (_drawingEntity != null && _drawingEntity.WeakEntity.IsValid)
                _drawingEntity.RemoveComponentWithMesh(mesh);
            mesh = null;
        }

        private void RemoveMeshes(ref Mesh[] meshes)
        {
            if (meshes == null) return;
            for (int i = 0; i < meshes.Length; i++) RemoveMesh(ref meshes[i]);
            meshes = null;
        }

        internal void Release()
        {
            if (_released)
                return;
            _released = true;
            RemoveMeshes(ref _cores);
            RemoveMeshes(ref _halos);
            RemoveMesh(ref _sweep);
            RemoveMesh(ref _firstStroke);
            RemoveMesh(ref _secondStroke);
        }

        private static uint Tint(uint packed, float brightness, float opacity)
        {
            Color source = Color.FromUint(packed);
            float a = Clamp(source.Alpha * Clamp(opacity));
            float k = Clamp(brightness) * a;
            return new Color(Clamp(source.Red * k), Clamp(source.Green * k), Clamp(source.Blue * k), a).ToUnsignedInteger();
        }

        private static uint TintToward(uint packed, Color target, float amount, float brightness, float opacity)
        {
            Color source = Color.FromUint(packed);
            Color blended = Color.Lerp(source, target, Clamp(amount));
            float alpha = Clamp(source.Alpha * Clamp(opacity));
            float level = Clamp(brightness) * alpha;
            return new Color(Clamp(blended.Red * level), Clamp(blended.Green * level),
                Clamp(blended.Blue * level), alpha).ToUnsignedInteger();
        }

        private static float Clamp(float value) => Math.Max(0f, Math.Min(1f, value));

        private static bool IsDefaultLayout(ConstellationLayout layout) => layout.Count == 3 &&
            SamePoint(layout.First, DefaultFirst) && SamePoint(layout.Second, DefaultSecond) &&
            SamePoint(layout.Third, DefaultThird) && layout.FirstScale == 1f &&
            layout.SecondScale == 1f && layout.ThirdScale == 1f;

        private static bool SamePoint(Vec3 a, Vec3 b) => a.x == b.x && a.y == b.y && a.z == b.z;

        private static Mesh Load(string name, Material material, Vec3 origin, float scale)
        {
            Mesh resource = Mesh.GetFromResource(name);
            if (resource == null || !resource.IsValid) return null;
            Mesh mesh = resource.CreateCopy();
            if (mesh == null || !mesh.IsValid) return null;
            mesh.SetMaterial(material);
            mesh.VisibilityMask = VisibilityMaskFlags.Final;
            var frame = resource.GetLocalFrame();
            frame.rotation.ApplyScaleLocal(scale);
            frame.origin = origin;
            mesh.SetLocalFrame(frame);
            return mesh;
        }

        private sealed class Geometry
        {
            internal readonly Mesh[] Cores, Halos;
            internal readonly Mesh Sweep, FirstStroke, SecondStroke;
            internal bool Ready { get; }

            internal Geometry(ConstellationLayout layout, Material material)
            {
                if (IsDefaultLayout(layout))
                {
                    Cores = new[] { Load(CoreLayer, material, Vec3.Zero, 1f) };
                    Halos = new[] { Load(HaloLayer, material, Vec3.Zero, 1f) };
                }
                else
                {
                    var cores = new List<Mesh> { Load(CoreStar, material, layout.First, layout.FirstScale) };
                    var halos = new List<Mesh> { Load(HaloStar1, material, layout.First, layout.FirstScale) };
                    if (layout.Count >= 2)
                    {
                        cores.Add(Load(Bead2, material, layout.Second, layout.SecondScale));
                        halos.Add(Load(HaloStar2, material, layout.Second, layout.SecondScale));
                    }
                    if (layout.Count >= 3)
                        cores.Add(Load(Bead3, material, layout.Third, layout.ThirdScale));
                    Cores = cores.ToArray();
                    Halos = halos.ToArray();
                }

                if (layout.Count >= 2 && layout.Sweep)
                    Sweep = Load(SweepMesh, material, Vec3.Zero, 1f);
                if (layout.Count >= 2 && layout.Trace)
                    FirstStroke = Load(FirstTraceMesh, material, Vec3.Zero, 1f);
                if (layout.Count >= 3 && layout.Trace)
                    SecondStroke = Load(SecondTraceMesh, material, Vec3.Zero, 1f);
                Ready = HasMeshes(Cores) && HasMeshes(Halos) &&
                    (!(layout.Count >= 2 && layout.Sweep) || Sweep != null) &&
                    (!(layout.Count >= 2 && layout.Trace) || FirstStroke != null) &&
                    (!(layout.Count >= 3 && layout.Trace) || SecondStroke != null);
            }

            private static bool HasMeshes(Mesh[] meshes)
            {
                if (meshes == null || meshes.Length == 0) return false;
                for (int i = 0; i < meshes.Length; i++) if (meshes[i] == null) return false;
                return true;
            }
        }
    }
}
