# Lore of Heavens spell effects

Core owns the spell bindings and scripts. Armory owns the prefab layouts, meshes, particle systems, materials, textures and recordings. To playtest the production versions, enable the matching Core and Armory builds and disable TOR_VFXLab.

| Spell | What to look for | What to listen for |
|---|---|---|
| Lightning Bolt | A three-metre, forked blue-white missile and a spark burst on contact | The new bolt recording on release and the original impact sound |
| Wind Blast | A low, grey gust sweeping out along the ground | The existing dust storm |
| Chain Lightning | A cloud-wrapped head beneath a storm bank, six ground arcs, three surface arcs and delayed dirt at the heavy strikes | One full thunder recording, with heavy strike cues at 1.015, 5.525 and 10.255 seconds |
| Harmonic Convergence | Three stars follow each blessed soldier's upper body. Watch for the opening filament and the sweep across the formation | The new blessing recording on release |
| Iceshard Blizzard | Hail and shards falling from an active storm cloud, with electrical flashes and ground splashes | The Hail Storm recording continues after the spell ends |
| Comet of Casandora | A fractured meteor with ten surface arcs and a long plasma wake. Contact produces a blue-white flash, a pressure ring, staggered earth plumes, flying stones and secondary landing puffs | The approach recording is positioned at the landing site. The existing impact sound plays on contact |
| Urannon's Thunderbolt | A tall strike with branching lightning at three heights, a bright foot and a ground burst | The existing lightning strike |
| Curse of the Midnight Wind | Blue-grey wisps curl around the cast, electrical forks ride the wisps, and affected targets carry the sinking mist | The new curse recording on release |

## Reuse in the Modding Kit

- **Constellation.** Open `tor_harmonic_constellation`. Move its direct children `Star1`, `Star2` and `Star3`. On the root, `TORConstellation` exposes their count (1–3), individual sizes, core and halo colors, pulse interval, opening filament and repeating sweep. Save a separate prefab for a prop with its own layout. The standalone component runs its own pulse. Harmonic supplies a shared cast clock.
- **Storm arcs.** Add `ChainStormArcs` to a prefab. `GroundArcsPerPulse` and `SurfaceArcCount` accept 0–10 each. Chain Lightning enables the surrounding strikes and the thunder cues timed for its recording. The comet uses ten attached surface arcs.
- **Comet trail.** Put `CometPlasmaTail` on a rear socket for the long tapered glow. `DistanceParticleTrail` deposits the chosen particle at intervals along the path. The comet uses `tor_hv_comet_trail` every 1.2 metres.
- **Heavy impact.** Place `tor_heavy_ground_impact` at the contact point for a scene or prefab effect. For an ability's triggered effect, use the particle name `tor_hv_comet_impact` as `BurstParticleEffectPrefab`. The comet uses a 2.5-second effect lifetime. Damage, radius and gameplay shockwave belong to the triggered effect.
