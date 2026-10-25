using System;
using System.Collections.Generic;
using DawnOfMan;
using MadrugaShared;
using UnityEngine;

namespace DawnTrainer
{
    public sealed partial class Trainer
    {
        internal void TerrainIntegrationChecks(Action<bool, string> check)
        {
            if (!isolatedTestSession) throw new InvalidOperationException("Terrain checks require an isolated unsaved world");
            TerrainManager terrain = TransientSingleton<TerrainManager>.CurrentInstance;
            AddedTerrainWorld world = DepositWorld(terrain);
            Vector3 start = manager.getPlayerHumans()[0].getPosition();
            bool found = false;
            for (int x = -80; x <= 80 && !found; x += 12) for (int z = -80; z <= 80 && !found; z += 12)
            {
                RaycastHit hit;
                if (!Physics.Raycast(new Ray(start + new Vector3(x, 1000, z), Vector3.down), out hit, 2000, TerrainConstants.TerrainLayerMask) || TerrainPositionError(hit.point, hit.normal) != null) continue;
                terrainPoint = hit.point; terrainNormal = hit.normal; terrainPointSet = true; terrainPointOwner = terrain; found = true;
            }
            check(found, "terrain placement finds a valid dry, unoccupied point");
            if (!found) return;
            int flint = -1;
            for (int i = 0; i < terrain.getDepositPrototypeCount(); i++)
            {
                ResourceType resource = DepositResource(terrain.getDepositPrototype(i));
                if (resource != null && resource.getId() == "flint") flint = i;
            }
            check(flint >= 0, "native flint deposit prototype available");
            if (flint < 0) return;
            selectedDeposit = terrain.getDepositPrototype(flint).Name;
            int before = terrain.getMinableCount();
            // Run the same creation path used by the button. Integration state can have the native camera locked.
            TerrainDepositRecord record = new TerrainDepositRecord { Index = before, Prototype = selectedDeposit, Variant = 0,
                X = terrainPoint.x, Y = terrainPoint.y, Z = terrainPoint.z, NX = terrainNormal.x, NY = terrainNormal.y, NZ = terrainNormal.z };
            Minable created = CreateTerrainDeposit(terrain, world, flint, record); record.Amount = created.getAmount(); world.Records.Add(record);
            check(terrain.getMinableCount() == before + 1 && created.isDeposit() && created.getResourceType().getId() == "flint" && created.getAmount() > 0 && created.getGameObject().activeInHierarchy,
                "creates a selectable, native, nonempty flint deposit on the chosen ground");
            check(TerrainPositionError(terrainPoint, terrainNormal) != null, "placement rejects a second deposit at the same location");
            MinableRef reference = terrain.minableCast(new Ray((Vector3)created.getPosition() + Vector3.up * 100, Vector3.down));
            check(reference != null && reference.getMinable() == created, "native map picking resolves the newly added deposit");
            created.decreaseAmount(1); int remaining = created.getAmount();
            SaveTerrainDeposits(terrain);
            object state = TerrainState(terrain); string text = (string)ExtraDepositField(state).GetValue(state);
            string savePath = System.IO.Path.Combine(IntegrationChecks.ArtifactDirectory(), "terrain-save-roundtrip.xml");
            Serializer.serializePath(savePath, state);
            object loadedState = Activator.CreateInstance(state.GetType(), true);
            Deserializer.deserializePath(savePath, loadedState, default(DeserializerState));
            check((string)ExtraDepositField(loadedState).GetValue(loadedState) == text, "native save serializer preserves the added-deposit field exactly");
            ExtraDepositField(state).SetValue(state, ExtraDepositField(loadedState).GetValue(loadedState));
            List<TerrainDepositRecord> reloaded = TerrainDepositData.Deserialize(text, world.FirstIndex);
            check(reloaded.Count == world.Records.Count && reloaded[reloaded.Count - 1].Amount == remaining && reloaded[reloaded.Count - 1].Index == before,
                "terrain save records position, stable native index and remaining amount after mining");
            List<Minable> native = NativeTerrainMinables(DepositHelper(terrain).getModifiedMinables(), terrain);
            check(!native.Contains(created), "custom indices are excluded from original terrain delta records");
            // Recreate the custom tail exactly as a fresh map load does, with all native terrain unchanged.
            DepositHelper(terrain).getMinables().RemoveAt(before); created.destroy();
            terrainWorlds.Remove(terrain);
            RestoreTerrainDeposits(terrain);
            Minable restored = terrain.getMinable(before);
            check(restored != created && restored.getAmount() == remaining && restored.getResourceType().getId() == "flint" &&
                Vector3.Distance(restored.getPosition(), created.getPosition()) < .01f,
                "load reconstruction restores the exact flint location and mined amount");
            restored.decreaseAmount(restored.getAmount());
            typeof(Minable).GetMethod("onSurfaceExhausted", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(restored, null);
            SaveTerrainDeposits(terrain);
            List<TerrainDepositRecord> exhausted = TerrainDepositData.Deserialize((string)ExtraDepositField(state).GetValue(state), world.FirstIndex);
            check(exhausted[exhausted.Count - 1].Amount == 0 && exhausted[exhausted.Count - 1].State == (int)MinableState.SurfaceExhausted, "fully exhausted added deposits remain represented in the save");
            DepositHelper(terrain).getMinables().RemoveAt(before); restored.destroy(); terrainWorlds.Remove(terrain);
            RestoreTerrainDeposits(terrain);
            Minable depleted = terrain.getMinable(before);
            check(depleted.getAmount() == 0 && depleted.canPlaceShallowMine(), "surface exhaustion restores without refilling and still allows a native mine");
            depleted.onMineBuilt(); SaveTerrainDeposits(terrain);
            DepositHelper(terrain).getMinables().RemoveAt(before); depleted.destroy(); terrainWorlds.Remove(terrain);
            RestoreTerrainDeposits(terrain);
            Minable mineBuilt = terrain.getMinable(before);
            check(mineBuilt.getGameObject() == null && !mineBuilt.canPlaceShallowMine(), "mine-built state restores without resurrecting surface ore or allowing a duplicate mine");
            string intact = (string)ExtraDepositField(state).GetValue(state);
            DepositHelper(terrain).getMinables().RemoveAt(before); mineBuilt.destroy();
            string missing = intact.Replace(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(selectedDeposit)), Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("missing-prototype")));
            string shifted = intact.Replace("\n" + before + "|", "\n" + (before + 1) + "|");
            string badVariant = intact.Replace("|0|", "|9|");
            Minable nativeDeposit = terrain.getMinable(0);
            object nativeState = TerrainBindings.minableStateField.GetValue(nativeDeposit);
            int nativeAmount = nativeDeposit.getAmount();
            foreach (string invalid in new[] { "1\nbroken", missing, shifted, badVariant })
            {
                terrainWorlds.Remove(terrain); ExtraDepositField(state).SetValue(state, invalid);
                // Exercise the installed initEnd prefix and the real applyMinables body.
                Minable delta = (Minable)Activator.CreateInstance(typeof(Minable), true);
                object deltaState = TerrainBindings.minableStateField.GetValue(delta);
                foreach (System.Reflection.FieldInfo field in nativeState.GetType().GetFields()) field.SetValue(deltaState, field.GetValue(nativeState));
                deltaState.GetType().GetField("Amount").SetValue(deltaState, Math.Max(0, nativeAmount - 1));
                state.GetType().GetField("ModifiedMineables").SetValue(state, new List<Minable> { delta });
                bool finished = (bool)typeof(TerrainManager).GetMethod("initEnd", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(terrain, null);
                AddedTerrainWorld rejected = DepositWorld(terrain);
                check(finished && terrain.getMinableCount() == before && rejected.RestoreError.Length > 0 && rejected.Records.Count == 0 && nativeDeposit.getAmount() == Math.Max(0, nativeAmount - 1),
                    "invalid added terrain data does not abort initEnd or native mining-progress restoration");
                SaveTerrainDeposits(terrain);
                check((string)ExtraDepositField(state).GetValue(state) == invalid, "saving preserves rejected added-deposit metadata for later recovery");
                RestoreTerrainDeposits(terrain);
                check(terrain.getMinableCount() == before, "failed terrain restore is not retried or duplicated on the same map");
                nativeState.GetType().GetField("Amount").SetValue(nativeState, nativeAmount);
            }
            int otherPrototype = flint == 0 ? 1 : 0;
            DepositPrototypeParameters other = terrain.getDepositPrototype(otherPrototype);
            ModelVariations originalModel = other.Models[0];
            List<TerrainDepositRecord> partialRecords = TerrainDepositData.Deserialize(intact, before);
            partialRecords[0].State = 0;
            partialRecords.Add(new TerrainDepositRecord { Index = before + 1, Prototype = other.Name, Variant = 0,
                X = terrainPoint.x + 20, Y = terrainPoint.y, Z = terrainPoint.z, NY = 1, Amount = 1 });
            try
            {
                // Inject a model-loading failure after the first valid record was created.
                other.Models[0] = null;
                terrainWorlds.Remove(terrain);
                string partialText = TerrainDepositData.Serialize(partialRecords);
                ExtraDepositField(state).SetValue(state, partialText);
                RestoreTerrainDeposits(terrain);
                check(terrain.getMinableCount() == before && DepositWorld(terrain).Records.Count == 0 && DepositWorld(terrain).RestoreError.Length > 0,
                    "a mid-rebuild model failure rolls back every added minable and leaves native indices intact");
                SaveTerrainDeposits(terrain);
                check((string)ExtraDepositField(state).GetValue(state) == partialText, "mid-rebuild failure keeps the complete original metadata instead of a partial save");
            }
            finally { other.Models[0] = originalModel; }
            terrainWorlds.Remove(terrain); ExtraDepositField(state).SetValue(state, intact); RestoreTerrainDeposits(terrain);
            check(DepositWorld(terrain).RestoreError.Length == 0 && terrain.getMinableCount() == before + 1, "a subsequent compatible terrain restore can recover preserved data");
            UiModel previousUi = ui; bool previousVisible = visible, previousCollapsed = preferences.Collapsed; int previousPage = page;
            try
            {
                ui = new UiModel(); ui.SpawnTab = 3; visible = true; preferences.Collapsed = false; page = TrainerView.PageSpawn;
                terrainPointIssue = "cached-check"; nextTerrainPositionCheck = Time.realtimeSinceStartup + 60;
                terrainPointSet = true; terrainPointOwner = terrain;
                for (int i = 0; i < 100; i++) UpdateTerrainModel(true);
                check(terrainPointIssue == "cached-check", "terrain UI reuses placement validation across repeated frames before the refresh deadline");
                visible = false; nextTerrainPositionCheck = 0;
                UpdateTerrainModel(true);
                check(terrainPointIssue == "cached-check", "hidden terrain page does not scan entities even after the refresh deadline");
                visible = true; UpdateTerrainModel(true);
                check(terrainPointIssue != "cached-check" && nextTerrainPositionCheck > Time.realtimeSinceStartup,
                    "visible terrain page refreshes expired validation and schedules the next scan");
            }
            finally { ui = previousUi; visible = previousVisible; preferences.Collapsed = previousCollapsed; page = previousPage; }
            ClearTerrainPlacement();
        }
    }
}
