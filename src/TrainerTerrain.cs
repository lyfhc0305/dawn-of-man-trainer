using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using DawnOfMan;
using MadrugaShared;
using UnityEngine;

namespace DawnTrainer
{
    public sealed partial class Trainer
    {
        private const string DepositSaveField = "DawnTrainerDepositsV1";
        private static class TerrainBindings
        {
        internal static readonly FieldInfo terrainStateField = typeof(TerrainManager).GetField("mSaveState", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        internal static readonly FieldInfo propHelperField = typeof(TerrainManager).GetField("mPropModelHelper", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        internal static readonly FieldInfo minableStateField = typeof(Minable).GetField("mSaveState", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        internal static readonly MethodInfo addDepositModel = typeof(PropModelHelper).GetMethod("addModel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        internal static readonly MethodInfo createDepositDecal = typeof(PropModelHelper).GetMethod("createDepositDecal", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }
        private static readonly ConditionalWeakTable<TerrainManager, AddedTerrainWorld> terrainWorlds = new ConditionalWeakTable<TerrainManager, AddedTerrainWorld>();
        private bool pickingTerrain, terrainPointSet;
        private Vector3 terrainPoint, terrainNormal;
        private TerrainManager terrainPointOwner;
        private string selectedDeposit = "";
        private string terrainPointIssue = "";
        private float nextTerrainPositionCheck;

        private sealed class AddedTerrainWorld
        {
            internal int FirstIndex;
            internal string RestoreError = "";
            internal bool WarningShown;
            internal readonly List<TerrainDepositRecord> Records = new List<TerrainDepositRecord>();
            internal readonly Dictionary<string, GameObject[]> Models = new Dictionary<string, GameObject[]>();
        }

        // addModel registers variations before it validates/creates the prefab.
        // Restore all three native tails together, including a half-added model.
        private sealed class DepositModelCheckpoint
        {
            private readonly List<GameObject> models;
            private readonly List<ModelVariations> variations;
            private readonly List<Material> materials;
            private readonly int modelCount, variationCount, materialCount;
            internal DepositModelCheckpoint(PropModelHelper helper)
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                models = (List<GameObject>)typeof(PropModelHelper).GetField("mModels", flags).GetValue(helper);
                variations = (List<ModelVariations>)typeof(PropModelHelper).GetField("mVariations", flags).GetValue(helper);
                object extra = typeof(PropModelHelper).GetField("mExtraMaterials", flags).GetValue(helper);
                materials = (List<Material>)extra.GetType().GetField("mList", flags).GetValue(extra);
                modelCount = models.Count; variationCount = variations.Count; materialCount = materials.Count;
            }
            internal void Rollback()
            {
                while (models.Count > modelCount) { GameObject model = models[models.Count - 1]; models.RemoveAt(models.Count - 1); Destroy(model); }
                if (variations.Count > variationCount) variations.RemoveRange(variationCount, variations.Count - variationCount);
                while (materials.Count > materialCount) { Material material = materials[materials.Count - 1]; materials.RemoveAt(materials.Count - 1); Destroy(material); }
            }
        }

        private static PropModelHelper DepositHelper(TerrainManager terrain) { return (PropModelHelper)TerrainBindings.propHelperField.GetValue(terrain); }
        private static object TerrainState(TerrainManager terrain) { return TerrainBindings.terrainStateField.GetValue(terrain); }
        private static FieldInfo ExtraDepositField(object state)
        {
            FieldInfo field = state.GetType().GetField(DepositSaveField);
            if (field == null) throw new InvalidOperationException(Lang.Pick("请退出游戏并用新版安装器更新，以启用地形资源", "Exit and update the trainer to enable deposits"));
            return field;
        }
        private static AddedTerrainWorld DepositWorld(TerrainManager terrain)
        {
            return terrainWorlds.GetValue(terrain, delegate(TerrainManager t) { return new AddedTerrainWorld { FirstIndex = t.getMinableCount() }; });
        }
        private static int DepositIndex(TerrainManager terrain, string id)
        {
            for (int i = 0; i < terrain.getDepositPrototypeCount(); i++) if (terrain.getDepositPrototype(i).Name == id) return i;
            return -1;
        }
        private static ResourceType DepositResource(DepositPrototypeParameters prototype)
        {
            string id = prototype.ProducedResources.Split(':')[0];
            return TransientSingleton<EntityTypeManager>.CurrentInstance.getTypeEntities<ResourceType>().Find(t => t.getId() == id) as ResourceType;
        }
        private static string DepositName(DepositPrototypeParameters prototype)
        {
            ResourceType resource = DepositResource(prototype);
            if (resource != null)
            {
                switch (resource.getId())
                {
                    case "flint": return Lang.Pick("燧石矿", "Flint");
                    case "copper_ore": return Lang.Pick("铜矿", "Copper");
                    case "tin_ore": return Lang.Pick("锡矿", "Tin");
                    case "iron_ore": return Lang.Pick("铁矿", "Iron");
                }
            }
            return (resource == null ? prototype.Name : resource.getName()) + Lang.Pick("矿", " deposit");
        }

        // These hooks run before terrain state is applied and before entities/tasks are loaded.
        public static void RestoreTerrainDeposits(TerrainManager terrain)
        {
#if WORKSHOP
            if (!workshopEnabled) return;
#endif
            AddedTerrainWorld existing;
            if (terrainWorlds.TryGetValue(terrain, out existing)) return;
            AddedTerrainWorld world = DepositWorld(terrain);
            DepositModelCheckpoint models = null;
            try
            {
                object state = TerrainState(terrain);
                List<TerrainDepositRecord> records = TerrainDepositData.Deserialize((string)ExtraDepositField(state).GetValue(state), world.FirstIndex);
                if (records.Count == 0) return;
                // Check the entire saved tail before adding any scene objects.
                foreach (TerrainDepositRecord record in records)
                {
                    int index = DepositIndex(terrain, record.Prototype);
                    if (index < 0) throw new InvalidOperationException(Lang.Pick("存档所需矿点类型不存在：", "Missing deposit type for save: ") + record.Prototype);
                    DepositPrototypeParameters prototype = terrain.getDepositPrototype(index);
                    if (prototype.Models == null || record.Variant >= prototype.Models.Length)
                        throw new InvalidOperationException(Lang.Pick("矿点模型变体不存在", "Missing deposit model variant"));
                }
                models = new DepositModelCheckpoint(DepositHelper(terrain));
                foreach (TerrainDepositRecord record in records)
                {
                    Minable created = CreateTerrainDeposit(terrain, world, DepositIndex(terrain, record.Prototype), record);
                    object saved = TerrainBindings.minableStateField.GetValue(created);
                    saved.GetType().GetField("Amount").SetValue(saved, record.Amount);
                    saved.GetType().GetField("State").SetValue(saved, (MinableState)record.State);
                    // initState performs the native exhausted/mine-built model transition.
                    created.initState(created);
                    world.Records.Add(record);
                }
            }
            catch (Exception ex)
            {
                // This prefix must let initEnd continue to apply the native mining deltas.
                // Keep the original save field so saving cannot erase unrecovered records.
                world.RestoreError = Lang.Pick("新增矿点恢复失败，已保留原记录：", "Deposit recovery failed. Original data kept: ") + ex.GetBaseException().Message;
                world.Records.Clear();
                try
                {
                    List<Minable> minables = DepositHelper(terrain).getMinables();
                    while (minables.Count > world.FirstIndex)
                    {
                        Minable minable = minables[minables.Count - 1];
                        minables.RemoveAt(minables.Count - 1);
                        try { minable.destroy(); }
                        catch (Exception cleanup) { Debug.LogError("[DawnTrainer] Deposit cleanup: " + cleanup); }
                    }
                }
                catch (Exception cleanup) { Debug.LogError("[DawnTrainer] Deposit rollback: " + cleanup); }
                try { if (models != null) models.Rollback(); }
                catch (Exception cleanup) { Debug.LogError("[DawnTrainer] Deposit model rollback: " + cleanup); }
                world.Models.Clear();
                Debug.LogError("[DawnTrainer] " + world.RestoreError + "\n" + ex);
            }
        }
        public static void SaveTerrainDeposits(TerrainManager terrain)
        {
#if WORKSHOP
            if (!workshopEnabled) return;
#endif
            AddedTerrainWorld world = DepositWorld(terrain);
            if (world.RestoreError.Length > 0) return;
            foreach (TerrainDepositRecord record in world.Records)
            {
                Minable minable = terrain.getMinable(record.Index);
                record.Amount = minable.getAmount();
                object saved = TerrainBindings.minableStateField.GetValue(minable);
                record.State = (int)(MinableState)saved.GetType().GetField("State").GetValue(saved);
            }
            object state = TerrainState(terrain);
            ExtraDepositField(state).SetValue(state, world.Records.Count == 0 ? null : TerrainDepositData.Serialize(world.Records));
        }

        // Custom indices belong only in our save field; native terrain deltas retain their original range.
        public static List<Minable> NativeTerrainMinables(List<Minable> minables, TerrainManager terrain)
        {
#if WORKSHOP
            if (!workshopEnabled) return minables;
#endif
            AddedTerrainWorld world = DepositWorld(terrain);
            minables.RemoveAll(m => m.getIndex() >= world.FirstIndex);
            return minables;
        }

        private static Minable CreateTerrainDeposit(TerrainManager terrain, AddedTerrainWorld world, int prototypeIndex, TerrainDepositRecord record)
        {
            DepositModelCheckpoint models = new DepositModelCheckpoint(DepositHelper(terrain));
            string modelKey = terrain.getDepositPrototype(prototypeIndex).Name + ":" + record.Variant;
            bool cached = world.Models.ContainsKey(modelKey);
            try { return CreateTerrainDepositCore(terrain, world, prototypeIndex, record); }
            catch
            {
                if (!cached) world.Models.Remove(modelKey);
                models.Rollback();
                throw;
            }
        }

        private static Minable CreateTerrainDepositCore(TerrainManager terrain, AddedTerrainWorld world, int prototypeIndex, TerrainDepositRecord record)
        {
            DepositPrototypeParameters prototype = terrain.getDepositPrototype(prototypeIndex);
            PropModelHelper helper = DepositHelper(terrain);
            if (record.Variant >= prototype.Models.Length) throw new InvalidOperationException(Lang.Pick("矿点模型变体不存在", "Missing deposit model variant"));
            string modelKey = prototype.Name + ":" + record.Variant;
            GameObject[] models;
            if (!world.Models.TryGetValue(modelKey, out models))
            {
                models = new GameObject[3];
                models[0] = (GameObject)TerrainBindings.addDepositModel.Invoke(helper, new object[] { prototype.Models[record.Variant], prototype.Name });
                if (prototype.ExhaustedModels != null && record.Variant < prototype.ExhaustedModels.Length)
                    models[1] = (GameObject)TerrainBindings.addDepositModel.Invoke(helper, new object[] { prototype.ExhaustedModels[record.Variant], prototype.Name + "Exhausted" });
                if (prototype.MineExhaustedModels != null && record.Variant < prototype.MineExhaustedModels.Length)
                    models[2] = (GameObject)TerrainBindings.addDepositModel.Invoke(helper, new object[] { prototype.MineExhaustedModels[record.Variant], prototype.Name + "MineExhausted" });
                world.Models.Add(modelKey, models);
                // New prefabs participate in the game's seasonal shader/texture changes.
                if (terrain.getVisualSetup() != null) helper.setVariationProperties(terrain.getVisualSetup().PropVariationIndex);
            }
            List<Minable> minables = helper.getMinables();
            if (record.Index != minables.Count) throw new InvalidOperationException(Lang.Pick("新增矿点索引与地图不一致", "Deposit index does not match the map"));
            GameObject model = (GameObject)TerrainBindings.createDepositDecal.Invoke(helper, new object[] { prototype, models[0], new Vector3c(record.X, record.Y, record.Z), new Vector3c(record.NX, record.NY, record.NZ) });
            try
            {
                model.transform.parent = models[0].transform.parent.parent; model.SetActive(true);
                Minable result = new Minable(record.Index, prototypeIndex, record.Variant, model, models[1], models[2], "Mine", prototype.ProducedResources, prototype.MiningTech,
                    MinableFlags.Selection3d | MinableFlags.Buildable | MinableFlags.Deposit);
                minables.Add(result);
                return result;
            }
            catch { Destroy(model); throw; }
        }

        private void ClearTerrainPlacement()
        { pickingTerrain = terrainPointSet = false; terrainPointOwner = null; terrainPointIssue = ""; nextTerrainPositionCheck = 0; }

        private void UpdateTerrainModel(bool ready)
        {
            ui.Deposits.Clear(); ui.TerrainPicking = pickingTerrain; ui.TerrainPointSet = terrainPointSet;
            ui.TerrainPosition = terrainPointSet ? Lang.Pick("已选位置：", "Location: ") + terrainPoint.x.ToString("0.0", CultureInfo.InvariantCulture) + Lang.Pick("，", ", ") + terrainPoint.z.ToString("0.0", CultureInfo.InvariantCulture) : Lang.Pick("尚未选择位置", "No location selected");
            ui.TerrainIssue = "";
            if (!ready) return;
            TerrainManager terrain = TransientSingleton<TerrainManager>.CurrentInstance;
            for (int i = 0; i < terrain.getDepositPrototypeCount(); i++)
            {
                DepositPrototypeParameters prototype = terrain.getDepositPrototype(i);
                if (prototype.Models == null || prototype.Models.Length == 0) continue;
                ResourceType resource = DepositResource(prototype);
                ui.Deposits.Add(new UiItem { Id = prototype.Name, Name = DepositName(prototype), Image = resource == null ? null : resource.getIcon() });
                if (String.IsNullOrEmpty(selectedDeposit) && resource != null && resource.getId() == "flint") selectedDeposit = prototype.Name;
            }
            if (!ui.Deposits.Exists(d => d.Id == selectedDeposit)) selectedDeposit = ui.Deposits.Count == 0 ? "" : ui.Deposits[0].Id;
            ui.SelectedDeposit = selectedDeposit;
            AddedTerrainWorld world;
            if (terrainWorlds.TryGetValue(terrain, out world) && world.RestoreError.Length > 0)
            {
                ui.TerrainIssue = world.RestoreError;
                if (!world.WarningShown) { world.WarningShown = true; Report(new InvalidOperationException(world.RestoreError)); }
                return;
            }
            bool placementVisible = visible && !preferences.Collapsed && page == TrainerView.PageSpawn && ui.SpawnTab == 3;
            if (terrainPointSet && placementVisible && Time.realtimeSinceStartup >= nextTerrainPositionCheck)
            {
                terrainPointIssue = TerrainPositionError(terrainPoint, terrainNormal) ?? "";
                nextTerrainPositionCheck = Time.realtimeSinceStartup + 1;
            }
            ui.TerrainIssue = TerrainInteractionError() ?? terrainPointIssue;
        }

        private void TickTerrainPlacement()
        {
            if (terrainPointOwner != null && terrainPointOwner != TransientSingleton<TerrainManager>.CurrentInstance) ClearTerrainPlacement();
            if (!pickingTerrain) return;
            if (!visible || preferences.Collapsed || page != TrainerView.PageSpawn || ui == null || ui.SpawnTab != 3) { pickingTerrain = false; return; }
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
            { pickingTerrain = false; inputBlockedUntilFrame = Time.frameCount + 1; Notify(Lang.Pick("已取消位置选择", "Location picking cancelled")); return; }
            if (!Input.GetMouseButtonDown(0) || MouseOverPanel() || pressOwner == PanelPress) return;
            inputBlockedUntilFrame = Time.frameCount + 1;
            string interaction = TerrainInteractionError();
            if (interaction != null) { Notify(interaction); return; }
            RaycastHit hit; Camera camera = TransientSingleton<GameCamera>.CurrentInstance.getCameraComponent();
            if (!Physics.Raycast(camera.ScreenPointToRay(Input.mousePosition), out hit, 2000f, TerrainConstants.TerrainLayerMask))
            { Notify(Lang.Pick("这里没有地面，请重新选择", "No ground here. Try again.")); return; }
            string reason = TerrainPositionError(hit.point, hit.normal);
            if (reason != null) { Notify(reason); return; }
            terrainPoint = hit.point; terrainNormal = hit.normal; terrainPointSet = true; pickingTerrain = false;
            terrainPointIssue = ""; nextTerrainPositionCheck = Time.realtimeSinceStartup + 1;
            terrainPointOwner = TransientSingleton<TerrainManager>.CurrentInstance;
            Notify(Lang.Pick("位置已选好，点击“添加矿点”生成", "Location set. Click Add deposit."));
        }
        private string TerrainInteractionError()
        {
            if (!WorldReady()) return Lang.Pick("请先进入地图并等待加载完成", "Wait until a map has loaded");
            if (Singleton<GuiManager>.Instance.anyModalPanels()) return Lang.Pick("请先关闭游戏菜单，再点选地图位置", "Close the game menu to pick a spot");
            if (TransientSingleton<TimeManager>.CurrentInstance.isRealPaused()) return Lang.Pick("游戏已暂停，请先继续游戏再点选位置", "Resume the game to pick a spot");
            GameCamera camera = TransientSingleton<GameCamera>.CurrentInstance;
            if (camera == null || !camera.isInteractive() || camera.isTransitioning()) return Lang.Pick("请等待镜头恢复地图操作后再选址", "Wait for camera control to return");
            return null;
        }
        private string TerrainPositionError(Vector3 point, Vector3 normal)
        {
            TerrainManager terrain = TransientSingleton<TerrainManager>.CurrentInstance;
            if (point.y <= terrain.getWaterHeight() + .2f) return Lang.Pick("请选择水面以上的陆地", "Choose land above water");
            Vector3 size = terrain.getTerrainSize();
            if (point.x < 8 || point.z < 8 || point.x > size.x - 8 || point.z > size.z - 8 || normal.y < .3f) return Lang.Pick("请选择地图内较平缓的地面", "Pick level ground inside the map");
            for (int i = 0; i < terrain.getMinableCount(); i++)
            {
                Minable minable = terrain.getMinable(i);
                if (minable == null) continue;
                Vector3 distance = (Vector3)minable.getPosition() - point; distance.y = 0;
                if (distance.sqrMagnitude < 64) return Lang.Pick("这里离已有矿点太近，请留出约 8 米", "Leave about 8 m between deposits");
            }
            if (terrain.treeIntersection(new Bounds(point + Vector3.up * 2, new Vector3(6, 6, 6)))) return Lang.Pick("这里有树木，请选择空地", "Trees nearby. Choose open ground.");
            foreach (Entity entity in manager.getEntities())
            {
                PhysicalEntity physical = entity as PhysicalEntity;
                if (physical == null || physical is Being || !Valid(physical)) continue;
                Vector3 delta = physical.getPosition() - point; delta.y = 0;
                if (delta.sqrMagnitude < 36 || physical.getGameObject() != null && physical.getGameObject().GetComponentInChildren<Renderer>() != null &&
                    physical.getGameObject().GetComponentInChildren<Renderer>().bounds.Intersects(new Bounds(point + Vector3.up * 2, new Vector3(6, 6, 6))))
                    return Lang.Pick("这里有建筑或物品，请选择空地", "Buildings or items nearby. Pick open ground.");
            }
            return null;
        }
        private void AddTerrainDeposit()
        {
            string interaction = TerrainInteractionError();
            if (interaction != null) throw new InvalidOperationException(interaction);
            TerrainManager terrain = TransientSingleton<TerrainManager>.CurrentInstance;
            if (!terrainPointSet || terrainPointOwner != terrain) throw new InvalidOperationException(Lang.Pick("请先点选地图位置", "Pick a location on the map first"));
            string reason = TerrainPositionError(terrainPoint, terrainNormal);
            if (reason != null) throw new InvalidOperationException(reason);
            AddedTerrainWorld world = DepositWorld(terrain);
            if (world.RestoreError.Length > 0) throw new InvalidOperationException(world.RestoreError);
            if (world.Records.Count >= TerrainDepositData.Maximum) throw new InvalidOperationException(Lang.Pick("本地图最多添加 ", "Map limit: ") + TerrainDepositData.Maximum + Lang.Pick(" 个矿点", " deposits"));
            int index = DepositIndex(terrain, selectedDeposit);
            if (index < 0) throw new InvalidOperationException(Lang.Pick("请先选择矿点种类", "Select a deposit type"));
            ExtraDepositField(TerrainState(terrain)); // Reject a stale install before changing the map.
            TerrainDepositRecord record = new TerrainDepositRecord { Index = terrain.getMinableCount(), Prototype = selectedDeposit, Variant = 0,
                X = terrainPoint.x, Y = terrainPoint.y, Z = terrainPoint.z, NX = terrainNormal.x, NY = terrainNormal.y, NZ = terrainNormal.z };
            Minable created = CreateTerrainDeposit(terrain, world, index, record);
            record.Amount = created.getAmount(); world.Records.Add(record);
            terrainPointSet = false;
            TransientSingleton<GameGuiManager>.CurrentInstance.requestRefresh();
            Notify(Lang.Pick("已添加", "Added ") + DepositName(terrain.getDepositPrototype(index)) + Lang.Pick("，可开采 ", ", yield: ") + record.Amount + Lang.Pick(" 份", " units"));
        }
    }
}
