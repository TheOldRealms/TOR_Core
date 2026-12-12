# Warrior Priest of Ulric effects

Core owns the five ability bindings and runtime scripts. Armory owns the prefab layouts, the six vortex and plume meshes, and the particle resources in `Assets/extra_assets/vfx/ulric`. Decree's 2.05-second windup changes when it releases. The existing triggered effects still determine damage, status durations and knockback.

| Ability | Cast animation | Visual sequence |
|---|---|---|
| The Snow King's Decree | `act_tor_cast_adept_03` (`WindUp`, 2.05 seconds) | At the downward release, a grounded blue-white pyre erupts at the target. Its crown and ground fire spread, flames climb struck enemies, and the field tapers while frost and burn statuses continue. The existing 8 m triggered effect owns damage, statuses and shockwave. |
| Hailstorm (`IceStorm`) | `act_tor_cast_adept_02` | One snow vortex builds over the target and winds down with the slow. Snow and hail revolve through the area; frost particles follow slowed enemies. Each cast owns its own vortex. |
| Heart of the Wolf | `act_tor_cast_adept_01` | A ground wave answers the cast. Blessed soldiers ignite frostfire along their currently wielded melee weapon; the prayer emits its own frost burst at an enemy contact, including a block, with a per-attacker cooldown. The visual waits for delayed status binding before its flare. |
| Ulric's Gift | `act_tor_cast_minor_01` | Two frost streams and a crystal sparkle circle the priest’s feet and leave a wake as he moves. They fade in and out with the status. |
| Axe of Ulric | `act_slam_twohanded` | At 0.59 s, the equipped axe contact point emits a white flash and ice shards. When the existing hit resolves, a short low wave appears 1.85 m ahead of contact. |

## Ownership and cleanup

- Decree and Axe visuals are owned by their ability entities. Decree creates its impact prefab and temporary pillar meshes; the C# owner removes those resources at teardown. Axe flash, shard and wave particles are finite engine bursts.
- `UlricPrayerVisuals` owns each Hailstorm vortex and each status-bound wearer visual. It stops emission when a status ends, lets the particle tail finish, reuses the existing visual on a status refresh, and removes it on death or mission end.
- Hailstorm and Gift use Core-specific prefab script types (`TORUlricStormMotion`, `TORUlricIceMantle`) to avoid collisions with the Lab module.
- Status particles that would duplicate the scripted frost visuals are cleared for `ice_storm_mvs`, `heart_of_the_wolf_dmg`, `ulrics_gift_mvs`, and `ulrics_gift_ats`. The legacy gift particle is also cleared from `ulric_wrath`, `wolf_god_bite`, and `ulric_frenzy`. `white_wolf_dot` uses `tor_ulric_white_wolf_burn` at Medium intensity.

## Weapon coatings and rune effects

Wisdom of Thungni gives the equipped melee weapon a blue charge. After the ability completes, enemy hits and blocks from a charged weapon can trigger `tor_uhit_arc_snap_heavens_storm` once every 0.28 seconds for the ability duration. The casting preview, rune windups, projectiles, spell damage, unrelated buffs and weapon traits grant no contact arc. Heart of the Wolf uses its own `tor_ulric_heart_hit` particle.

Runelord casts use the hammer charge or the empowered rune palette. Wrath and Ruin samples the center at release and fits the fissure to the ground on the next tick. Its reusable geometry lives in Armory at `ModuleData/tor_wrath_blender_meshes.vmesh`. Keep the Armory and Core builds together. The six rune sounds use timed 3D playback and stop on mission cleanup. The strike still uses `lightningstrike.ogg`.

## Tuning points

- Decree's `tor_ulric_decree` root exposes the ground-front, carpet, climb and pyre timing controls. Its `tor_ulric_decree_impact` child layout and the frozen Ulric settings snapshot shape the pyre, ground bed and light.
- Hailstorm's `UlricStormSettings` controls build, fade and particle-tail seconds. The child layout sets orbit radii and heights; `TORUlricStormMotion` carries the snow sockets and meshes through the storm.
- Gift's mantle script follows the priest’s position and samples ground height beneath him. Its sockets control the radius, height and speed of the three emitters.
- Axe's `AxeOfUlricSlamVisual` exposes contact timing, axe-head fraction, fallback position, wave offset and particle names.

## Timing

The Decree uses `WindUp` with the measured `act_tor_cast_adept_03` release at 2.05 seconds. Its triggered effect remains `TickOnce` with `TickInterval="-1"`, so damage, statuses and shockwave resolve on the spawned ability's first tick; the script starts its pyre with that ability. This preserves the finalized Lab timing and does not add a gameplay delay.

## Regression checks

1. Cast Wisdom of Thungni. Check a melee hit, a block, a weapon swap and a hit after the buff expires. Confirm the blue arc only appears on eligible contacts during the buff.
2. Cast all four runes with and without empowerment. Check the charge colours and hammer and anvil strikes. A rune windup alone should grant no weapon impact.
3. Test Heart of the Wolf, The Beast Unleashed and Flaming Swords independently. Check that frost contact and the spell-specific visuals remain, with no extra shared coating or lightning arc.
4. End the mission during Wisdom and start another. Check that the charge, lights and contact bursts have cleared.
