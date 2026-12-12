using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TOR_Core.BattleMechanics.VFX.Ulric;
using TOR_Core.Extensions;

namespace TOR_Core.BattleMechanics.VFX.Runelord
{
    // The five hammer charges share the renderer. Only Wisdom grants contact arcs.
    internal sealed class WeaponCoatPreset
    {
        internal readonly string Id, Style, CoatMaterial, ParticleId;
        internal readonly Vec3 Color, CoreColor;
        internal readonly float LightIntensity, LightRadius, ShellOffsetMm;

        private WeaponCoatPreset(string id, string style, string material, string particle,
            uint color, uint coreColor, float intensity, float radius, float shellOffsetMm)
        {
            Id = id;
            Style = style;
            CoatMaterial = material;
            ParticleId = particle;
            Color = Rgb(color);
            CoreColor = Rgb(coreColor);
            LightIntensity = intensity;
            LightRadius = radius;
            ShellOffsetMm = shellOffsetMm;
        }

        private static Vec3 Rgb(uint value) =>
            new Vec3(((value >> 16) & 255) / 255f, ((value >> 8) & 255) / 255f, (value & 255) / 255f);

        internal static readonly WeaponCoatPreset Charge = new(
            "runelord_hammer_charge", "lightning", "tor_ucoat_heavens_storm_mat", "tor_dw_hammer_head_embers",
            0x2e9bff, 0xe6f7ff, 3.50f, 1.15f, 2.60f);
        internal static readonly WeaponCoatPreset Gold = new(
            "runelord_emp_gold", "rune", "tor_ucoat_hysh_gold_mat", "tor_dw_emp_gold_head_embers",
            0xffb82e, 0xfff6c4, 6.20f, 1.65f, 2.60f);
        internal static readonly WeaponCoatPreset Hearth = new(
            "runelord_emp_hearth", "frost", "tor_ucoat_ulric_frost_mat", "tor_dw_emp_hearth_head_embers",
            0x5ce6ff, 0xf0fcff, 6.20f, 1.65f, 2.60f);
        internal static readonly WeaponCoatPreset Spellbreak = new(
            "runelord_emp_spellbreak", "lightning", "tor_ucoat_heavens_storm_mat", "tor_dw_emp_spellbreak_head_embers",
            0xc24cff, 0xf5dcff, 6.20f, 1.65f, 2.60f);
        internal static readonly WeaponCoatPreset Wrath = new(
            "runelord_emp_wrath", "flame", "tor_ucoat_aqshy_flame_mat", "tor_dw_emp_wrath_head_embers",
            0xff4a0e, 0xffd89e, 6.20f, 1.65f, 2.60f);
    }

    internal sealed class UniversalWeaponCoater
    {
        private static bool IsAlive(Agent a) => a != null && a.IsActive() && a.Health > 0f && !a.IsFadingOut() && a.HasUsableVisuals();

        private static readonly string[] SkipTokens =
        {
            "haft", "pole", "stick", "wood", "leather", "grip", "handle", "shaft", "pommel", "strap", "wrap", "cloth", "fur", "guard", "hilt"
        };

        private static readonly EquipmentIndex[] AllWeaponSlots =
        {
            EquipmentIndex.Weapon0,
            EquipmentIndex.Weapon1,
            EquipmentIndex.Weapon2,
            EquipmentIndex.Weapon3,
            EquipmentIndex.ExtraWeaponSlot,
        };

        private static readonly Dictionary<string, Material> MaterialCache = new Dictionary<string, Material>(StringComparer.Ordinal);

        private sealed class ActiveCoat
        {
            internal EquipmentIndex Slot;
            internal UIntPtr EntityPtr;
            internal string PresetId;
            internal string Style;
            internal float StrikeMidZ;
            internal float PulsePhase;
            internal float ScrollDirU;
            internal float ScrollDirV;
            internal float ShimmerHz;
            internal float ShimmerAmp;
            internal float BaseLightIntensity;
            internal float BaseLightRadius;
            internal float AttachedAt;
            internal float ExpectedExpireAt = -1f;
            internal float LastEmissionMult = -1f;
            internal Vec3 RimColor;
            internal readonly List<(MetaMesh Src, MetaMesh Overlay, sbyte WBone, sbyte ABone)> CoatMetas = new List<(MetaMesh, MetaMesh, sbyte, sbyte)>();
            internal readonly List<(Mesh SrcMesh, Mesh CopyMesh, MatrixFrame PreBase, MatrixFrame ShellInMesh)> SyncedSubMeshes = new List<(Mesh, Mesh, MatrixFrame, MatrixFrame)>();
            internal readonly List<Mesh> CopiedMeshes = new List<Mesh>();
            internal readonly List<Mesh> RimMeshes = new List<Mesh>();
            internal Light Light;
            internal GameEntity ParticleRoot;
            internal readonly List<ParticleSystem> Particles = new List<ParticleSystem>();
            internal int RendererRefreshRemaining;
            internal float NextRendererRefreshAt;
        }

        private readonly Dictionary<(Agent, EquipmentIndex), ActiveCoat> _active = new Dictionary<(Agent, EquipmentIndex), ActiveCoat>();
        private readonly List<(Agent, EquipmentIndex)> _toRemove = new List<(Agent, EquipmentIndex)>();

        internal bool HasCharge(Agent agent, EquipmentIndex slot)
        {
            if (!_active.TryGetValue((agent, slot), out var coat) || coat.PresetId != WeaponCoatPreset.Charge.Id ||
                (slot != agent.GetPrimaryWieldedItemIndex() && slot != agent.GetOffhandWieldedItemIndex())) return false;
            var weapon = agent.GetWeaponEntityFromEquipmentSlot(slot);
            return weapon.IsValid && weapon.Pointer == coat.EntityPtr;
        }

        internal void PreDisplaySync(float now = 0f)
        {
            if (_active.Count == 0) return;
            if (now <= 0f) now = Mission.Current?.CurrentTime ?? 0f;
            foreach (var kv in _active)
            {
                var agent = kv.Key.Item1;
                var slot = kv.Key.Item2;
                var coat = kv.Value;
                if (agent == null || !agent.IsActive() || !agent.HasUsableVisuals()) continue;
                WeakGameEntity weapon = agent.GetWeaponEntityFromEquipmentSlot(slot);
                if (!weapon.IsValid || weapon.Pointer != coat.EntityPtr ||
                    (slot != agent.GetPrimaryWieldedItemIndex() && slot != agent.GetOffhandWieldedItemIndex()))
                {
                    _toRemove.Add(kv.Key);
                    continue;
                }
                UpdateCoatPulseAndTransforms(weapon, coat, now);
            }
            RemovePending();
        }

        private static Material ResolveMaterial(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (MaterialCache.TryGetValue(name, out var cached) && cached != null && cached.IsValid) return cached;
            Material mat = null;
            try
            {
                Material baseMat = Material.GetFromResource(name);
                if (baseMat != null)
                {
                    mat = baseMat.CreateCopy();
                    if (mat != null)
                    {
                        mat.Flags |= MaterialFlags.RenderOrderPlus_2 | MaterialFlags.NoModifyDepthBuffer;
                        mat.AddMaterialShaderFlag("use_atlas_shading", false);
                        mat.AddMaterialShaderFlag("disable_vertex_color_alpha", false);
                    }
                }
            }
            catch (Exception) { mat = null; }
            if (mat != null && mat.IsValid) MaterialCache[name] = mat;
            return mat;
        }

        private static bool ContainsSkipToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string lower = s.ToLowerInvariant();
            for (int i = 0; i < SkipTokens.Length; i++)
                if (lower.Contains(SkipTokens[i])) return true;
            return false;
        }

        private static bool IsHaftedWeapon(WeaponClass wc)
        {
            switch (wc)
            {
                case WeaponClass.OneHandedAxe:
                case WeaponClass.TwoHandedAxe:
                case WeaponClass.Mace:
                case WeaponClass.TwoHandedMace:
                case WeaponClass.OneHandedPolearm:
                case WeaponClass.TwoHandedPolearm:
                case WeaponClass.LowGripPolearm:
                    return true;
                default:
                    return false;
            }
        }

        private static void ComputeStrikeSpan(WeaponClass wc, float weaponLenM, out float startZ, out float endZ)
        {
            switch (wc)
            {
                case WeaponClass.OneHandedSword:
                case WeaponClass.TwoHandedSword:
                    endZ = Math.Max(0.40f, weaponLenM - 0.04f);
                    startZ = Math.Min(endZ - 0.08f, Math.Max(0.24f, weaponLenM * 0.30f));
                    break;
                case WeaponClass.OneHandedPolearm:
                case WeaponClass.TwoHandedPolearm:
                case WeaponClass.LowGripPolearm:
                    endZ = Math.Max(0.55f, weaponLenM - 0.04f);
                    startZ = Math.Min(endZ - 0.08f, Math.Max(0.40f, Math.Max(weaponLenM * 0.72f, endZ - 0.50f)));
                    break;
                default:
                    endZ = Math.Max(0.42f, weaponLenM - 0.04f);
                    startZ = Math.Min(endZ - 0.08f, Math.Max(0.30f, Math.Max(weaponLenM * 0.78f, endZ - 0.32f)));
                    break;
            }
        }

        private static void ComputeZRange(MatrixFrame toEntity, Vec3 min, Vec3 max, out float minZ, out float maxZ)
        {
            minZ = float.MaxValue;
            maxZ = float.MinValue;
            for (int ix = 0; ix < 2; ix++)
            for (int iy = 0; iy < 2; iy++)
            for (int iz = 0; iz < 2; iz++)
            {
                var corner = new Vec3(ix == 0 ? min.x : max.x, iy == 0 ? min.y : max.y, iz == 0 ? min.z : max.z);
                float z = toEntity.TransformToParent(corner).z;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
            }
        }

        internal void SyncAgent(Agent agent, WeaponCoatPreset desiredPreset, bool allowLight, float expectedExpireAt = -1f)
        {
            if (agent == null) return;
            if (desiredPreset == null || !IsAlive(agent))
            {
                DetachAgent(agent);
                return;
            }

            EquipmentIndex primary = agent.GetPrimaryWieldedItemIndex();
            EquipmentIndex offhand = agent.GetOffhandWieldedItemIndex();

            for (int i = 0; i < AllWeaponSlots.Length; i++)
            {
                EquipmentIndex slot = AllWeaponSlots[i];
                if (slot == primary)
                    SyncAgentSlot(agent, slot, desiredPreset, allowLight, expectedExpireAt);
                else if (slot == offhand)
                    SyncAgentSlot(agent, slot, desiredPreset, allowLight: false, expectedExpireAt);
                else
                    SyncAgentSlot(agent, slot, null, allowLight: false, -1f);
            }
        }

        internal void DetachAgent(Agent agent)
        {
            if (agent == null || _active.Count == 0) return;
            foreach (var pair in _active)
                if (pair.Key.Item1 == agent) _toRemove.Add(pair.Key);
            RemovePending();
        }

        private void SyncAgentSlot(Agent agent, EquipmentIndex slot, WeaponCoatPreset desiredPreset, bool allowLight, float expectedExpireAt = -1f)
        {
            var key = (agent, slot);
            _active.TryGetValue(key, out var active);

            WeakGameEntity weapon = default(WeakGameEntity);
            string itemId = null;
            float weaponLenM = 1.0f;
            WeaponClass weaponClass = WeaponClass.Undefined;
            bool validWeapon = false;

            if (desiredPreset != null && agent != null && agent.IsActive() && agent.HasUsableVisuals() && slot >= EquipmentIndex.WeaponItemBeginSlot)
            {
                var eq = agent.Equipment[slot];
                var usage = eq.CurrentUsageItem;
                if (usage != null && !usage.IsRangedWeapon && !usage.IsShield)
                {
                    weapon = agent.GetWeaponEntityFromEquipmentSlot(slot);
                    validWeapon = weapon.IsValid && weapon.MultiMeshComponentCount > 0;
                    itemId = eq.Item?.StringId ?? usage.WeaponClass.ToString();
                    weaponClass = usage.WeaponClass;
                    weaponLenM = Math.Max(0.45f, usage.WeaponLength * 0.01f);
                }
            }

            if (active != null)
            {
                bool same = validWeapon && desiredPreset != null &&
                            active.EntityPtr == weapon.Pointer &&
                            string.Equals(active.PresetId, desiredPreset.Id, StringComparison.OrdinalIgnoreCase);
                if (same)
                {
                    float now = Mission.Current?.CurrentTime ?? 0f;
                    active.ExpectedExpireAt = expectedExpireAt;
                    if (active.RendererRefreshRemaining > 0 && now >= active.NextRendererRefreshAt)
                    {
                        active.RendererRefreshRemaining--;
                        active.NextRendererRefreshAt = now + 0.65f;
                        try { agent?.AgentVisuals?.LazyUpdateAgentRendererData(); } catch (Exception) { }
                    }
                    UpdateCoatPulseAndTransforms(weapon, active, now);
                    return;
                }
                DetachCoat(agent, active);
                _active.Remove(key);
            }

            if (!validWeapon || desiredPreset == null) return;

            var created = AttachCoat(agent, weapon, slot, itemId, weaponClass, weaponLenM, desiredPreset, allowLight, expectedExpireAt);
            if (created != null) _active[key] = created;
        }

        private sealed class SubMeshCandidate
        {
            internal MetaMesh SrcMm;
            internal int MeshIdx;
            internal int LodMask;
            internal Mesh Mesh;
            internal MatrixFrame MmFrame;
            internal Vec3 BMin;
            internal Vec3 BMax;
            internal float Z0;
            internal float Z1;
            internal float MidZ;
            internal bool SkippedByToken;
        }

        private static MatrixFrame BuildShellOffsetFrame(Vec3 bmin, Vec3 bmax, float shellOffsetMm)
        {
            float offsetM = Math.Max(0.0026f, shellOffsetMm * 0.001f);
            Vec3 center = 0.5f * (bmin + bmax);
            float dx = Math.Max(0.04f, bmax.x - bmin.x);
            float dy = Math.Max(0.04f, bmax.y - bmin.y);
            float dz = Math.Max(0.08f, bmax.z - bmin.z);
            float sx = 1f + (2f * offsetM) / dx;
            float sy = 1f + (2f * offsetM) / dy;
            float sz = 1f + (2f * Math.Min(offsetM, 0.0018f)) / dz;

            MatrixFrame frame = MatrixFrame.Identity;
            frame.rotation.s = new Vec3(sx, 0f, 0f);
            frame.rotation.f = new Vec3(0f, sy, 0f);
            frame.rotation.u = new Vec3(0f, 0f, sz);
            frame.origin = new Vec3(center.x * (1f - sx), center.y * (1f - sy), center.z * (1f - sz));
            return frame;
        }

        private static Vec3 InverseTransformVectorScaleSafe(in Mat3 rot, Vec3 v)
        {
            float invS = 1f / Math.Max(1e-6f, rot.s.LengthSquared);
            float invF = 1f / Math.Max(1e-6f, rot.f.LengthSquared);
            float invU = 1f / Math.Max(1e-6f, rot.u.LengthSquared);
            return new Vec3(
                Vec3.DotProduct(rot.s, v) * invS,
                Vec3.DotProduct(rot.f, v) * invF,
                Vec3.DotProduct(rot.u, v) * invU);
        }

        private static MatrixFrame ComputeScaleSafeRelativeFrame(in MatrixFrame parent, in MatrixFrame child)
        {
            MatrixFrame rel = MatrixFrame.Identity;
            rel.rotation.s = InverseTransformVectorScaleSafe(in parent.rotation, child.rotation.s);
            rel.rotation.f = InverseTransformVectorScaleSafe(in parent.rotation, child.rotation.f);
            rel.rotation.u = InverseTransformVectorScaleSafe(in parent.rotation, child.rotation.u);
            rel.origin = InverseTransformVectorScaleSafe(in parent.rotation, child.origin - parent.origin);
            return rel;
        }

        private static List<SubMeshCandidate> SelectHeadSubMeshes(List<SubMeshCandidate> candidates, float weaponLenM, bool hafted)
        {
            var selected = new List<SubMeshCandidate>();
            if (candidates == null || candidates.Count == 0) return selected;

            float allMinZ = float.MaxValue, allMaxZ = float.MinValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].Z0 < allMinZ) allMinZ = candidates[i].Z0;
                if (candidates[i].Z1 > allMaxZ) allMaxZ = candidates[i].Z1;
            }
            if (allMinZ > allMaxZ) { allMinZ = 0f; allMaxZ = weaponLenM; }
            float totalLen = Math.Max(0.10f, allMaxZ - allMinZ);

            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (c.SkippedByToken) continue;

                if (candidates.Count > 1)
                {
                    if (hafted)
                    {
                        if (c.Z0 < allMinZ + totalLen * 0.42f && c.MidZ < allMinZ + totalLen * 0.65f)
                            continue;
                    }
                    else
                    {
                        if (c.Z1 < allMinZ + totalLen * 0.35f || c.MidZ < allMinZ + totalLen * 0.30f)
                            continue;
                    }
                }
                selected.Add(c);
            }

            if (selected.Count == 0)
            {
                SubMeshCandidate top = null;
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (!candidates[i].SkippedByToken && (top == null || candidates[i].MidZ > top.MidZ))
                        top = candidates[i];
                }
                if (top == null)
                {
                    top = candidates[0];
                    for (int i = 1; i < candidates.Count; i++)
                        if (candidates[i].MidZ > top.MidZ) top = candidates[i];
                }
                selected.Add(top);
            }
            return selected;
        }

        private ActiveCoat AttachCoat(
            Agent agent,
            WeakGameEntity weapon,
            EquipmentIndex slot,
            string itemId,
            WeaponClass weaponClass,
            float weaponLenM,
            WeaponCoatPreset preset,
            bool allowLight,
            float expectedExpireAt = -1f)
        {
            Material coatMat = ResolveMaterial(preset.CoatMaterial);
            int lodCount = agent.IsHero || agent.IsMainAgent ? 5 : 2;
            var perLod = new List<SubMeshCandidate>[lodCount];
            for (int l = 0; l < lodCount; l++) perLod[l] = new List<SubMeshCandidate>();

            for (int k = 0; k < weapon.MultiMeshComponentCount; k++)
            {
                MetaMesh mm = weapon.GetMetaMesh(k);
                if (mm == null || string.Equals(mm.GetName(), "tor_ucoat_overlay", StringComparison.Ordinal)) continue;
                for (int i = 0; i < mm.MeshCount; i++)
                {
                    int lodMask = mm.GetLodMaskForMeshAtIndex(i);
                    if ((lodMask & ((1 << lodCount) - 1)) == 0) continue;

                    Mesh m = mm.GetMeshAtIndex(i);
                    if (m == null) continue;
                    Vec3 bmin = m.GetBoundingBoxMin();
                    Vec3 bmax = m.GetBoundingBoxMax();
                    // Measure Z along weapon-shaft local space (pommel->tip), independent of animated hand pose
                    MatrixFrame toWeapon = m.GetLocalFrame();
                    ComputeZRange(toWeapon, bmin, bmax, out float z0, out float z1);

                    string mName = m.Name ?? "";
                    string matName = m.GetMaterial()?.Name ?? "";
                    var cand = new SubMeshCandidate
                    {
                        SrcMm = mm,
                        MeshIdx = i,
                        LodMask = lodMask,
                        Mesh = m,
                        MmFrame = mm.Frame,
                        BMin = bmin,
                        BMax = bmax,
                        Z0 = z0,
                        Z1 = z1,
                        MidZ = 0.5f * (z0 + z1),
                        SkippedByToken = ContainsSkipToken(mName) || ContainsSkipToken(matName),
                    };

                    for (int l = 0; l < lodCount; l++)
                    {
                        if ((lodMask & (1 << l)) != 0)
                            perLod[l].Add(cand);
                    }
                }
            }

            var allLod0 = perLod[0];
            if (allLod0.Count == 0) return null;
            bool hafted = IsHaftedWeapon(weaponClass);
            var selected = SelectHeadSubMeshes(allLod0, weaponLenM, hafted);

            var coat = new ActiveCoat
            {
                Slot = slot,
                EntityPtr = weapon.Pointer,
                PresetId = preset.Id,
                Style = (preset.Style ?? "").Trim().ToLowerInvariant(),
            };
            ConfigureStyleDynamics(coat.Style, out coat.ScrollDirU, out coat.ScrollDirV, out coat.ShimmerHz, out coat.ShimmerAmp);

            Skeleton wSkel = weapon.Skeleton;
            Skeleton aSkel = agent?.AgentVisuals?.GetSkeleton();
            WeakGameEntity aEnt = agent?.AgentVisuals != null ? agent.AgentVisuals.GetWeakEntity() : default(WeakGameEntity);

            var bySource = new Dictionary<MetaMesh, (MetaMesh Overlay, MatrixFrame PreBase, sbyte WBone, sbyte ABone)>();
            for (int l = 0; l < lodCount; l++)
            {
                var lodSelected = l == 0
                    ? selected
                    : (perLod[l].Count > 0 ? SelectHeadSubMeshes(perLod[l], weaponLenM, hafted) : null);
                if (lodSelected == null || lodSelected.Count == 0) continue;

                foreach (var item in lodSelected)
                {
                    if (l == 0) coat.RimMeshes.Add(item.Mesh);
                    if (coatMat == null) continue;
                    try
                    {
                        if (!bySource.TryGetValue(item.SrcMm, out var info))
                        {
                            sbyte wBone = -1;
                            sbyte aBone = -1;
                            MatrixFrame preBase = MatrixFrame.Identity;

                            if (wSkel != null && wSkel.IsValid)
                            {
                                sbyte bc = wSkel.GetBoneCount();
                                for (sbyte b = 0; b < bc; b++)
                                {
                                    if (wSkel.HasBoneComponent(b, item.SrcMm)) { wBone = b; break; }
                                }
                                if (wBone >= 0)
                                {
                                    MatrixFrame bf = wSkel.GetBoneEntitialFrame(wBone);
                                    MatrixFrame mf = item.SrcMm.Frame;
                                    preBase = ComputeScaleSafeRelativeFrame(in bf, in mf);
                                }
                            }
                            if (wBone < 0 && aSkel != null && aSkel.IsValid && aEnt.IsValid)
                            {
                                sbyte bc = aSkel.GetBoneCount();
                                for (sbyte b = 0; b < bc; b++)
                                {
                                    if (aSkel.HasBoneComponent(b, item.SrcMm)) { aBone = b; break; }
                                }
                                if (aBone >= 0)
                                {
                                    MatrixFrame bf = aSkel.GetBoneEntitialFrame(aBone);
                                    MatrixFrame mf = item.SrcMm.Frame;
                                    preBase = ComputeScaleSafeRelativeFrame(in bf, in mf);
                                }
                            }

                            var createdOverlay = MetaMesh.CreateMetaMesh("tor_ucoat_overlay");
                            if (createdOverlay != null)
                            {
                                bool boneLocked = wBone >= 0 || aBone >= 0;
                                createdOverlay.Frame = boneLocked ? MatrixFrame.Identity : item.MmFrame;
                                info = (createdOverlay, preBase, wBone, aBone);
                                bySource[item.SrcMm] = info;
                                coat.CoatMetas.Add((item.SrcMm, createdOverlay, wBone, aBone));
                            }
                        }

                        if (info.Overlay == null) continue;

                        Mesh copy = item.Mesh.CreateCopy();
                        if (copy != null)
                        {
                            // Exact 1:1 bit-identical vertex frame per LOD level + RenderOrderPlus_2 | NoModifyDepthBuffer
                            // guarantees exact SV_Position depth parity on curved blades, axe collars, and decimated LOD1..4 meshes.
                            MatrixFrame baseLocal = item.Mesh.GetLocalFrame();
                            MatrixFrame finalLocal = info.PreBase.TransformToParent(baseLocal);
                            copy.SetLocalFrame(finalLocal);
                            copy.SetMaterial(coatMat);
                            copy.SetVectorArgument(1f, 1f, 0f, 0f);
                            copy.SetVisibilityMask(VisibilityMaskFlags.Final);
                            coat.CopiedMeshes.Add(copy);
                            coat.SyncedSubMeshes.Add((item.Mesh, copy, info.PreBase, MatrixFrame.Identity));
                            info.Overlay.AddMesh(copy, (uint)l);
                        }
                    }
                    catch (Exception) { }
                }
            }

            foreach (var kv in bySource)
            {
                var info = kv.Value;
                if (info.Overlay == null) continue;
                try { info.Overlay.RecomputeBoundingBox(true); } catch (Exception) { }
                if (info.WBone >= 0)
                    weapon.AddMultiMeshToSkeletonBone(info.Overlay, info.WBone);
                else if (info.ABone >= 0 && aEnt.IsValid)
                    aEnt.AddMultiMeshToSkeletonBone(info.Overlay, info.ABone);
                else
                    weapon.AddMultiMesh(info.Overlay);
            }

            // Flush MBAgentVisuals into AgentRendererSceneController::m_dirtyAgents (RVA 0x59b330) so Bannerlord
            // rebuilds the agent's cached render mesh table to include the newly attached weapon overlay immediately,
            // plus two post-cast follow-up flushes covering ability wind-up -> completion transitions.
            float attachNow = Mission.Current?.CurrentTime ?? 0f;
            coat.AttachedAt = attachNow;
            coat.ExpectedExpireAt = expectedExpireAt;
            coat.RendererRefreshRemaining = 2;
            coat.NextRendererRefreshAt = attachNow + 0.45f;
            try { agent?.AgentVisuals?.LazyUpdateAgentRendererData(); } catch (Exception) { }

            ComputeStrikeSpan(weaponClass, weaponLenM, out float strikeStartZ, out float strikeEndZ);
            float strikeMidZ = 0.5f * (strikeStartZ + strikeEndZ);
            coat.StrikeMidZ = strikeMidZ;
            coat.BaseLightIntensity = preset.LightIntensity;
            coat.BaseLightRadius = Math.Max(0.5f, preset.LightRadius);
            coat.RimColor = preset.Color * 0.55f + preset.CoreColor * 0.45f;
            coat.PulsePhase = ((agent.Index * 1.73f) + ((int)slot * 2.11f)) % 6.28318f;

            MatrixFrame srcFrame = coat.CoatMetas.Count > 0 ? coat.CoatMetas[0].Src.Frame : MatrixFrame.Identity;

            // Attach fitted particles and hero point light to a dynamic Scene entity tracked through weapon.GetGlobalFrame().TransformToParent(srcMm.Frame)
            MatrixFrame wf = weapon.GetGlobalFrame().TransformToParent(srcFrame);
            var scene = Mission.Current?.Scene;
            bool wantParticles = !string.IsNullOrEmpty(preset.ParticleId);
            bool wantLight = allowLight && preset.LightIntensity > 0.1f;
            if ((wantParticles || wantLight) && scene != null && wf.origin.IsValid)
            {
                var root = GameEntity.CreateEmpty(scene, false, false, false);
                if (root != null)
                {
                    root.SetMobility(GameEntity.Mobility.Dynamic);
                    root.SetGlobalFrame(in wf, false);

                    if (wantParticles)
                    {
                        float span = Math.Max(0.05f, strikeEndZ - strikeStartZ);
                        int count = span >= 0.50f ? 3 : (span >= 0.22f ? 2 : 1);
                        for (int i = 0; i < count; i++)
                        {
                            float z = count == 1 ? strikeMidZ : strikeStartZ + span * i / (count - 1);
                            var sock = GameEntity.CreateEmpty(scene, false, false, false);
                            if (sock == null) continue;
                            var lf = new MatrixFrame(Mat3.Identity, new Vec3(0f, 0f, z));
                            sock.SetLocalFrame(ref lf, true);
                            root.AddChild(sock, false);
                            var idf = MatrixFrame.Identity;
                            var ps = ParticleSystem.CreateParticleSystemAttachedToEntity(preset.ParticleId, sock, ref idf);
                            if (ps != null) coat.Particles.Add(ps);
                        }
                    }

                    if (wantLight)
                    {
                        var light = Light.CreatePointLight(coat.BaseLightRadius);
                        if (light != null)
                        {
                            light.LightColor = preset.Color;
                            light.Intensity = 0f;
                            light.SetShadowType(Light.ShadowType.NoShadow);
                            light.ShadowEnabled = false;
                            light.SetLightFlicker(0f, 1f);
                            light.Frame = new MatrixFrame(Mat3.Identity, new Vec3(0f, 0f, strikeMidZ));
                            light.SetVisibility(true);
                            root.AddLight(light);
                            coat.Light = light;
                        }
                    }

                    coat.ParticleRoot = root;
                }
            }

            UpdateCoatPulseAndTransforms(weapon, coat, Mission.Current?.CurrentTime ?? 0f);
            return coat;
        }

        private static void ConfigureStyleDynamics(string style, out float dirU, out float dirV, out float shimmerHz, out float shimmerAmp)
        {
            switch (style)
            {
                case "lightning":
                    dirU = 0.65f; dirV = -1.35f; shimmerHz = 7.4f; shimmerAmp = 0.14f;
                    break;
                case "flame":
                    dirU = 0.28f; dirV = -1.15f; shimmerHz = 4.6f; shimmerAmp = 0.10f;
                    break;
                case "blight":
                    dirU = -0.25f; dirV = -0.65f; shimmerHz = 3.1f; shimmerAmp = 0.08f;
                    break;
                case "frost":
                    dirU = 0.18f; dirV = -0.45f; shimmerHz = 2.2f; shimmerAmp = 0.06f;
                    break;
                default: // rune
                    dirU = 0.22f; dirV = -0.55f; shimmerHz = 2.6f; shimmerAmp = 0.06f;
                    break;
            }
        }

        private static void UpdateCoatPulseAndTransforms(WeakGameEntity weapon, ActiveCoat coat, float now)
        {
            MatrixFrame srcFrame = coat.CoatMetas.Count > 0 ? coat.CoatMetas[0].Src.Frame : MatrixFrame.Identity;
            // Never gate on weapon.IsVisibleIncludeParents(): AgentRenderer child weapon entities flip that flag across
            // tick/render stages even while wielded in hand, causing hard light strobing. SyncAgent already detaches on unwield.
            bool activeVisible = weapon.IsValid;

            for (int i = 0; i < coat.CoatMetas.Count; i++)
            {
                var (src, overlay, wBone, aBone) = coat.CoatMetas[i];
                if (wBone < 0 && aBone < 0 && src != null && overlay != null)
                    overlay.Frame = src.Frame;
            }

            for (int i = 0; i < coat.SyncedSubMeshes.Count; i++)
            {
                var (srcMesh, copyMesh, preBase, shellInMesh) = coat.SyncedSubMeshes[i];
                if (srcMesh == null || copyMesh == null) continue;
                MatrixFrame desiredLocal = preBase.TransformToParent(srcMesh.GetLocalFrame().TransformToParent(shellInMesh));
                copyMesh.SetLocalFrame(desiredLocal);
            }
            float elapsed = Math.Max(0f, now - coat.AttachedAt);

            float humHz = 0.85f * Math.Max(0.1f, UlricVfxSettings.Current.HeartPulseSpeed);
            float humMin = 0.22f;
            float humGamma = 1.25f;

            float fadeInSec = 0.28f;
            float tIn = Math.Min(1f, elapsed / fadeInSec);
            float fadeIn = tIn * tIn * (3f - 2f * tIn);

            float fadeOut = 1f;
            if (coat.ExpectedExpireAt > coat.AttachedAt + 0.25f)
            {
                float fadeOutSec = 0.85f;
                float rem = Math.Max(0f, coat.ExpectedExpireAt - now);
                if (rem < fadeOutSec)
                {
                    float tOut = rem / fadeOutSec;
                    float smoothOut = tOut * tOut * (3f - 2f * tOut);
                    fadeOut = (float)Math.Pow(smoothOut, humGamma);
                }
            }

            // Starts at peak HDR bloom on ignition (+Cos) so runes/lightning flare bright immediately and then visibly breathe
            // down into sub-bloom smoldering veins and back up into HDR bloom every cycle.
            float rawWave = 0.5f + 0.5f * (float)Math.Cos(elapsed * (2f * (float)Math.PI * humHz));
            float shapedWave = (float)Math.Pow(Math.Max(0f, rawWave), humGamma);
            float hum = humMin + (1f - humMin) * shapedWave;
            float shimmer = 1f + coat.ShimmerAmp * (float)Math.Sin(elapsed * (2f * (float)Math.PI * coat.ShimmerHz) + coat.PulsePhase);
            float envelope = fadeIn * fadeOut;
            float lightPulse = hum * envelope;

            // Drive actual weapon overlay mesh additive intensity (g_mesh_factor_color.a) + flowing GPU UV scroll (g_mesh_vector_argument)
            float meshAlpha = activeVisible ? Math.Max(0f, Math.Min(1f, lightPulse * shimmer * 1.0f)) : 0f;
            float su = elapsed * 0.18f * coat.ScrollDirU;
            float sv = elapsed * 0.18f * coat.ScrollDirV;
            su -= (float)Math.Floor(su);
            sv -= (float)Math.Floor(sv);
            uint packedColor = new Color(1f, 1f, 1f, meshAlpha).ToUnsignedInteger();
            uint alphaByte = (uint)Math.Max(0, Math.Min(255, (int)Math.Round(meshAlpha * 255f)));

            for (int i = 0; i < coat.CoatMetas.Count; i++)
            {
                var overlay = coat.CoatMetas[i].Overlay;
                if (overlay == null) continue;
                try
                {
                    overlay.SetFactor1Linear(packedColor);
                    overlay.SetVectorArgument(1f, 1f, su, sv);
                }
                catch (Exception) { }
            }
            for (int i = 0; i < coat.CopiedMeshes.Count; i++)
            {
                var cm = coat.CopiedMeshes[i];
                if (cm == null) continue;
                try
                {
                    cm.Color = packedColor;
                    cm.SetColorAlpha(alphaByte);
                    cm.SetVectorArgument(1f, 1f, su, sv);
                }
                catch (Exception) { }
            }

            if (coat.Light != null)
            {
                bool showLight = activeVisible && lightPulse > 0.002f;
                coat.Light.SetVisibility(showLight);
                coat.Light.Radius = coat.BaseLightRadius * 1.25f * (0.78f + 0.28f * shapedWave);
                coat.Light.Intensity = showLight
                    ? (coat.BaseLightIntensity * 1.01f * UlricVfxSettings.Current.HeartLightIntensityScale * lightPulse)
                    : 0f;
            }

            float desiredEmission = activeVisible ? (fadeIn * fadeOut * 0.75f * (0.28f + 0.72f * shapedWave)) : 0f;
            if (coat.Particles.Count > 0 && Math.Abs(desiredEmission - coat.LastEmissionMult) >= 0.03f)
            {
                coat.LastEmissionMult = desiredEmission;
                for (int i = 0; i < coat.Particles.Count; i++)
                {
                    try { coat.Particles[i]?.SetRuntimeEmissionRateMultiplier(desiredEmission); }
                    catch (Exception) { }
                }
            }

            if (coat.ParticleRoot != null && coat.ParticleRoot.WeakEntity.IsValid)
            {
                coat.ParticleRoot.SetVisibilityExcludeParents(activeVisible);
                MatrixFrame bladeWorld = weapon.GetGlobalFrame().TransformToParent(srcFrame);
                if (bladeWorld.origin.IsValid)
                    coat.ParticleRoot.SetGlobalFrame(in bladeWorld, false);
            }
        }

        private void RemovePending()
        {
            if (_toRemove.Count == 0) return;
            foreach (var key in _toRemove)
            {
                DetachCoat(key.Item1, _active[key]);
                _active.Remove(key);
            }
            _toRemove.Clear();
        }

        internal void ClearAll()
        {
            foreach (var pair in _active)
                DetachCoat(pair.Key.Item1, pair.Value);
            _active.Clear();
            MaterialCache.Clear();
            _toRemove.Clear();
        }

        private static void RemoveOverlay(WeakGameEntity owner, Skeleton skeleton, sbyte bone, MetaMesh overlay)
        {
            if (owner.IsValid)
            {
                owner.RemoveMultiMesh(overlay);
                if (owner.HasComponent(overlay)) owner.RemoveComponent(overlay);
                owner.RemoveMultiMeshFromSkeleton(overlay);
            }
            if (skeleton == null || !skeleton.IsValid) return;
            if (skeleton.HasComponent(overlay)) skeleton.RemoveComponent(overlay);
            if (bone >= 0 && bone < skeleton.GetBoneCount() && skeleton.HasBoneComponent(bone, overlay))
                skeleton.RemoveBoneComponent(bone, overlay);
        }

        private static void DetachCoat(Agent agent, ActiveCoat coat)
        {
            for (int i = 0; i < coat.Particles.Count; i++)
            {
                var ps = coat.Particles[i];
                if (ps == null) continue;
                try
                {
                    ps.SetRuntimeEmissionRateMultiplier(0f);
                    ps.SetEnable(false);
                }
                catch (Exception) { }
            }
            coat.Particles.Clear();

            if (coat.Light != null)
            {
                try
                {
                    coat.Light.Intensity = 0f;
                    coat.Light.SetVisibility(false);
                    if (coat.ParticleRoot != null && coat.ParticleRoot.WeakEntity.IsValid && coat.ParticleRoot.HasComponent(coat.Light))
                    {
                        if (coat.ParticleRoot.RemoveComponent(coat.Light))
                            coat.Light.ManualInvalidate();
                    }
                }
                catch (Exception) { }
            }

            if (coat.ParticleRoot != null)
            {
                try
                {
                    if (coat.ParticleRoot.WeakEntity.IsValid)
                    {
                        foreach (var child in coat.ParticleRoot.GetChildren())
                            child?.RemoveAllParticleSystems();
                        coat.ParticleRoot.RemoveAllParticleSystems();
                        coat.ParticleRoot.Remove(0);
                    }
                }
                catch (Exception) { }
                coat.ParticleRoot = null;
            }

            // 1. Unconditionally hide & strip every overlay Mesh and MetaMesh first so zero triangles can ever stay visible
            //    even if Bannerlord copied components to the agent's skeleton or rebuilt the weapon entity pointer.
            for (int i = 0; i < coat.CopiedMeshes.Count; i++)
            {
                try { coat.CopiedMeshes[i]?.SetVisibilityMask((VisibilityMaskFlags)0); } catch (Exception) { }
            }
            for (int i = 0; i < coat.CoatMetas.Count; i++)
            {
                var overlay = coat.CoatMetas[i].Overlay;
                if (overlay == null) continue;
                try
                {
                    overlay.SetVisibilityMask((VisibilityMaskFlags)0);
                    overlay.ClearMeshes();
                }
                catch (Exception) { }
            }
            if (coat.Light != null)
            {
                try
                {
                    coat.Light.Intensity = 0f;
                    coat.Light.SetVisibility(false);
                }
                catch (Exception) { }
            }

            // The slot and exact per-overlay attachment bones were recorded at creation.
            // Reacquire current entities. Never dereference the old native pointer after a swap.
            if (agent?.Mission != null && agent.IsActive() && agent.HasUsableVisuals())
            {
                try
                {
                    WeakGameEntity weapon = agent.GetWeaponEntityFromEquipmentSlot(coat.Slot);
                    var visuals = agent.AgentVisuals;
                    WeakGameEntity body = visuals.GetWeakEntity();
                    for (int i = 0; i < coat.CoatMetas.Count; i++)
                    {
                        var meta = coat.CoatMetas[i];
                        if (meta.Overlay == null) continue;
                        if (meta.ABone >= 0)
                            RemoveOverlay(body, visuals.GetSkeleton(), meta.ABone, meta.Overlay);
                        else if (weapon.IsValid)
                            RemoveOverlay(weapon, meta.WBone >= 0 ? weapon.Skeleton : null, meta.WBone, meta.Overlay);
                    }
                    if (weapon.IsValid && coat.Light != null && coat.Light.IsValid && weapon.HasComponent(coat.Light))
                        weapon.RemoveComponent(coat.Light);

                    for (int i = 0; i < coat.RimMeshes.Count; i++)
                        coat.RimMeshes[i]?.DisableContour();

                    agent.AgentVisuals?.LazyUpdateAgentRendererData();
                }
                catch (Exception) { }
            }
            coat.SyncedSubMeshes.Clear();
            coat.CopiedMeshes.Clear();
            coat.CoatMetas.Clear();
            coat.RimMeshes.Clear();
            coat.Light = null;
        }
    }
}
