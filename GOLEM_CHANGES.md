# Golem changes: fixes and features

This file lists every golem change in this branch, its files, and **which other mod it depends on**.

Anything that depends on another mod is kept apart:
- **XML** goes in `v1.6/Mods/<Mod>/`. `LoadFolders.xml` loads that folder only when the mod is active (`IfModActive`).
- **C#** goes in `RimWorldOfMagic/RimWorldOfMagic/ModCompat/<Mod>/`. That code runs only when the matching XML folder is loaded, or when the mod is active (`ModsConfig.IsActive`). Without the mod it does nothing.

Without any of those mods, RoM loads only the "No other mod" rows.

## Layout

| Path | Contents |
|---|---|
| `RimWorldOfMagic/RimWorldOfMagic/Golems/Extended/` | C# for the RoM golem fixes and features (namespace `TorannMagic.Golems.Extended`) |
| `RimWorldOfMagic/RimWorldOfMagic/ModCompat/RulesOfEngagement/` | C# used only with Rules of Engagement |
| `RimWorldOfMagic/RimWorldOfMagic/ModCompat/VanillaMeleeModes/` | C# used only with Vanilla Melee Modes |
| `v1.6/Defs/GolemsExtended/` | New defs: ghost golem, magic sphere, crab hauler, runes, energy core, golemancer arms, mana concentrator, golem corpse recipe |
| `v1.6/Patches/GolemsExtended/` | Patches to RoM's own golem defs (work types, bill givers, crab behavior) |
| `v1.6/Mods/RulesOfEngagement/` | Loaded only with Rules of Engagement (`asunib.RulesOfEngagement`) |
| `v1.6/Mods/MedievalOverhaul/` | Loaded only with Medieval Overhaul (`DankPyon.Medieval.Overhaul`) |
| `v1.6/Mods/RimFantasyHouseDoyle/` | Loaded only with RimFantasy: House Doyle (`Sierra.RF.HouseDoyle`) |
| `Textures/Golems/{Ghost,MagicSphere,CrabHauler}/` | Textures for the three new golems |
| `Languages/English/Keyed/TM_GolemsExtended.xml` | Strings for all of the above |

Hooks into RoM's own golem classes are direct one-line calls. They are in `TMPawnGolem`, `CompGolem`, `CompGolemEnergyHandler` and `Building_TMGolemBase`, each marked `Extended.`.

Vanilla methods are patched with Harmony in `Golems/Extended/GolemExtendedStartup.cs`, under the Harmony id `rimworld.torann.tmagic.golems`. Each patch is applied on its own: if one fails, only that feature is switched off, and the failure is logged once.

## Bug fixes (no other mod)

| Fix | Cause | Where |
|---|---|---|
| A golem waking up crashes every tick and never finishes waking | The golem's work-priority table is shorter than the work type list (a mod added a work type later), so `SetPriority` throws | `TMPawnGolem.SetGolemWorkPrioritiesAndSkills` calls `GolemWorkFix.EnsureTableSize` |
| Selecting a half-woken golem throws | `DrawExtraSelectionOverlays` uses `pather` / `jobs` while they are still null | `TMPawnGolem.DrawExtraSelectionOverlays` (null checks) |
| A dormant golem logs "started 10 jobs in 10 ticks" (`JobDriver_GolemDespawnWait`) and errors from `JobDriver_Wait.CheckForAutoAttack` | RimWorld 1.6 `Thing.DoTick` ticks the contents of any `IThingHolder`, so the golem inside `Building_TMGolemBase` runs its AI with no map | `DormantGolemAI`: a prefix on `Pawn_JobTracker.JobTrackerTick` / `JobTrackerTickInterval` skips only the job AI of a `TMPawnGolem` inside its workstation. Health keeps ticking, so dormant golems still heal |
| "Remain dormant when upgrading" resets to ON after every load or wake | The flag is not saved and not copied to the woken golem | `CompGolem.PostExposeData` and `Building_TMGolemBase.SpawnGolem` call `GolemUpgradeFlag` |
| Flesh, hollow, Maharal, silk, straw and wood golem corpses can't be butchered | `MeatAmount` is 0, so vanilla butchering rejects them | New recipe `DC_DisassembleGolemCorpse` (`DC_GolemCorpse.xml`) |

## Golem features (no other mod)

| Feature | Files |
|---|---|
| Health tab on the workstation while the golem sleeps inside (read-only) | `GolemHealthTab.cs` (added to all `Building_TMGolemBase` defs at startup) |
| Skills tab on RoM golems | `GolemSkillsTab.cs`, `Patches/GolemsExtended/DC_GolemLabor.xml` |
| Stone, Maharal and Flesh golems do Mining, Hauling and BasicWorker (RoM's own `JobGiver_Work`) | `Patches/GolemsExtended/DC_GolemLabor.xml` |
| "Rest when idle" toggle: the golem goes dormant when idle, with a 10% wake threshold. Turning it off restores the previous threshold | `GolemStandby.cs` (game component), gizmos through `TMPawnGolem.GetGizmos` / `Building_TMGolemBase.GetGizmos` |
| Energy bar gizmo on golems | `GolemEnergyGizmo.cs` |
| Form/Reform caravan wakes sleeping golems, and they go back to sleep when the window closes. A forming caravan that waits on a dormant golem shows a message; nothing is removed | `GolemCaravanWake.cs` (patches `Dialog_FormCaravan`) |
| Runes on the workstation's info panel | `GolemInspect.cs` through `Building_TMGolemBase.GetInspectString` |
| Golem runes (Hardening, Flow, Warding, Vessel, Drawing, Runic), carved or scoured as workstation bills by a Rune Carving golemancer | `GolemRunes.cs`, `GolemEnergyRunes.cs`, `DC_GolemRunes.xml`. Vessel hooks: `CompGolem.ApplyNeeds` / `DeSpawnGolem`, `CompGolemEnergyHandler.CompTick` |
| Golem energy core: install bill on every golem workstation; ×10 regeneration, ×2 capacity | `GolemEnergyCore.cs`, `DC_GolemEnergyCore.xml`. Hooks: `CompGolemEnergyHandler.ChargePerHour` / `StoredEnergyMax` |
| Mana concentrator building: every golem workstation on its map recharges faster (+50%, capped per map) | `ManaConcentrator.cs`, `DC_ManaConcentrator.xml` |
| Stone golem parry and counter | `GolemParry.cs` (patches `Pawn.PreApplyDamage`); see Vanilla Melee Modes below |
| New golem: **Ghost** (support healer that keeps distance) | `GhostGolem.cs`, `DC_GhostGolem.xml`, `Patches/GolemsExtended/DC_GhostGolem.xml` |
| New golem: **Magic sphere** (element bolts, kiting; the Ice sphere also puts out fires) | `MagicSphere.cs`, `SphereTactics.cs`, `DC_MagicSphere.xml`, `Patches/GolemsExtended/DC_MagicSphere.xml` |
| New golem: **Crab hauler** (hauler with a recharge pylon; 350 kg caravan capacity) | `CrabHauler.cs`, `DC_CrabHauler.xml`, `Patches/GolemsExtended/DC_CrabHauler.xml` |
| Golemancer arms: wand and sidearm orb (ranged) | `DC_GolemancerArms.xml` |
| `GolemHooks.SpellPowerMultiplier`: an extension point other mods can set to scale ghost heal and sphere bolt power (default ×1) | `GolemHooks.cs` |

## Features that depend on another mod

| Mod | Feature | Files | How it is gated |
|---|---|---|---|
| **Rules of Engagement** (`asunib.RulesOfEngagement`) | RoM golems following their golemancer copy the golemancer's stance. Escort/Guard: guard the same pawn. Engage: attack the golemancer's target or the nearest enemy, else walk a few cells ahead. Breach: hit the same building. Other stances use RoM's normal behavior | C#: `ModCompat/RulesOfEngagement/GolemMasterStance.cs` (reads RoE by reflection, so there's no hard reference). XML: `v1.6/Mods/RulesOfEngagement/Patches/TM_Golems_RoE_MasterStance.xml` | Folder loads only with RoE. The patch also checks for RoE's `ASA_Guarding` def. Without RoE, the think-tree nodes are never inserted |
| **Rules of Engagement** | A drafted golemancer in Engage / Brawl / Hunt / Breach keeps pace with its golems ("golems lead") | C#: `ModCompat/RulesOfEngagement/GolemPace.cs`. XML: `v1.6/Mods/RulesOfEngagement/Patches/TM_Golems_RoE_Pace.xml` (MoveSpeed stat part) | Same as above |
| **Medieval Overhaul** (`DankPyon.Medieval.Overhaul`) | The magic sphere is carved from 20 gems, and the gem sets its element: ruby Fire, sapphire Ice, amber Lightning, emerald Earth, onyx Death | `v1.6/Mods/MedievalOverhaul/Patches/TM_Golems_MO_MagicSphere.xml` (adds `SphereGemExtension` to MO gems). The C# reads only that extension and names no MO defs | Folder loads only with MO. Without MO the sphere is not stuffed and starts as Arcane |
| **Medieval Overhaul** | MO's wild golems (`DankPyon_Golem_*`) drop a golem energy core when killed | `v1.6/Mods/MedievalOverhaul/Patches/TM_Golems_MO_WildGolemEnergyCore.xml` (adds `GolemEnergyCoreDropExtension`) | Folder loads only with MO. The `Pawn.Kill` patch is applied only if some race has that extension |
| **Medieval Overhaul** | Silk golem built at the hand tailoring bench. Mecha golem built at the anvil, needs Engineering, with magicyte and MO components instead of spacer and industrial components | `v1.6/Mods/MedievalOverhaul/Patches/TM_Golems_MO_GolemBenches.xml` | Folder loads only with MO |
| **RimFantasy: House Doyle** (`Sierra.RF.HouseDoyle`) | An amethyst magic sphere is Arcane | `v1.6/Mods/RimFantasyHouseDoyle/Patches/TM_Golems_RF_MagicSphere.xml` | Folder loads only with House Doyle |
| **Vanilla Melee Modes** (`Aliza.VanillaMeleeModes`), optional | Stone golem parry adds VMM parry/counter stat offsets from the golem's hediffs, and uses VMM's "Parry!" / "Counter!" texts and battle log entries | `ModCompat/VanillaMeleeModes/VmmParryCompat.cs` | `ModsConfig.IsActive`. Without VMM, parry uses its base chances and RoM's own texts |

## Not included

Changes for **Epochs - Golems** (`det.epochsgolems`) and Asimov automatons stay in the separate Druid Circle mod. These include rune carving as an operation on Epochs golems, Guard work, stances, caravan hauling and Melee Animation fixes.

## Notes for review

- **Def names keep the `DC_` prefix**, and saved fields keep their names (`dcSphereElement`, `dcRemainDormantUpgrading`, `dcGolemRestIdleSavedAwaken`). Saves made with the Druid Circle add-on then load with these features moved into RoM. Renaming to `TM_` is fine, but those saves would lose these items.
- **`v1.6/Assemblies/TorannMagic.dll` is not rebuilt in this branch.** The C# was compiled against RimWorld 1.6 and the current dependencies on macOS to check that it builds. The release DLL should come from the usual build.
- **Status:** these features run in a 1.6 game through the Druid Circle add-on. This RoM-native port has been compiled but not yet loaded in game.
