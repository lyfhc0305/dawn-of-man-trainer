using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using DawnOfMan;
using MadrugaShared;
using UnityEngine;

namespace DawnTrainer
{
    // All game work runs on Unity's main thread. No remote endpoints or injection service.
    public sealed partial class Trainer : MonoBehaviour
    {
        public const string Version = "2.3.0";
        private static Trainer instance;
        internal static readonly bool[] Locks = new bool[7];
        private static readonly HashSet<Stat> lockedStats = new HashSet<Stat>();
        private static readonly FieldInfo gameReady = typeof(GameManager).GetField("mReady", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo gameState = typeof(GameManager).GetField("mGameState", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private readonly Queue<Action> actions = new Queue<Action>();
        private EntityManager manager;
        private readonly List<EntityType> resources = new List<EntityType>();
        private readonly List<EntityType> animals = new List<EntityType>();
        private readonly Queue<SpawnJob> jobs = new Queue<SpawnJob>();
        private bool visible, domestic, buildHotkey, killHotkey, giveHotkey;
        private int page, category, spawnLocation, gender = 2, age = 1;
        private string search = "", quantity = "10", animalQuantity = "1";
        private EntityType selectedResource, selectedAnimal;
        private Vector2 resourceScroll, animalScroll;
        private Rect window = new Rect(0, 0, TrainerView.Width, TrainerView.Height);
        private float scale = 1, statusUntil, toastUntil;
        private string status = Lang.Pick("F11 展开 / 收起，Shift+F11 显示 / 隐藏", "F11: expand / collapse · Shift+F11: show / hide");
        private string lastSpawnName = "";
        private int lastSpawnCount;
        private float lastSpawnUntil;
        private string lastError;
        private float lastErrorTime;
        private GUISkin skin;
        private readonly List<Texture2D> textures = new List<Texture2D>();
        private bool diagnostic, isolatedTestSession;
        private float diagnosticStart;
        private int diagnosticPhase;
        private int inputBlockedUntilFrame, pressOwner;
        private const int PanelPress = 1, WorldPress = 2;
        private string selectionSignature = "", armedSignature;
        private float armedUntil;
        private readonly SelectionConfirmation hotkeyKillConfirmation = new SelectionConfirmation();

        private sealed class SpawnJob
        {
            public EntityManager Manager;
            public EntityType Type;
            public Vector3 Position;
            public int Remaining, Total;
            public Age Age;
            public Gender Gender;
        }

        public static void Bootstrap()
        {
#if WORKSHOP
            if (!workshopEnabled) return;
#endif
            if (instance != null) return;
            try
            {
                GameObject root = new GameObject("DawnOfManTrainer");
                DontDestroyOnLoad(root);
                instance = root.AddComponent<Trainer>();
                Debug.Log("[DawnTrainer] Loaded " + Version + "; F11 expands or collapses, Shift+F11 shows or hides the panel");
            }
            catch (Exception ex) { Debug.LogError("[DawnTrainer] Bootstrap: " + ex); }
        }

        private void Awake()
        {
            instance = this;
            diagnostic = Array.IndexOf(Environment.GetCommandLineArgs(), "--trainer-self-test") >= 0;
            isolatedTestSession = diagnostic;
            LoadPreferences();
            useGUILayout = true;
            diagnosticStart = Time.realtimeSinceStartup;
        }

        public static void ConfigureCompatibility(string manifest) { TrainerCompatibility.Configure(manifest); }
        private string featureContext = "";
        private void RunFeature(string key, Action action)
        {
            TrainerCompatibility.Require(key);
            try { action(); }
            catch (Exception error) { TrainerCompatibility.RecordFailure(key,error); throw; }
        }

        // Called before the game's Update, so opening the overlay blocks game input immediately.
        public static void Frame()
        {
            if (instance == null) Bootstrap();
            if (instance == null) return;
            try { instance.Tick(); }
            catch (Exception ex) { instance.Report(ex); }
        }

        public static bool BlockInput() { return instance != null && (Time.frameCount <= instance.inputBlockedUntilFrame || (instance.visible && instance.PanelOwnsInput())); }

        // An open panel only takes input meant for it, so targets can be picked in the world around it.
        private bool PanelOwnsInput()
        {
            if (capturingKey >= 0 || GUIUtility.keyboardControl != 0 || pressOwner == PanelPress) return true;
            return pressOwner == 0 && MouseOverPanel();
        }
        private bool MouseOverPanel() { Vector3 mouse = Input.mousePosition; return panelRect.Contains(new Vector2(mouse.x, Screen.height - mouse.y)); }

        // A mouse press belongs to where it started until every button is released, so drags never split between panel and world.
        private void TrackPointer()
        {
            bool down = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2);
            bool held = Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);
            bool up = Input.GetMouseButtonUp(0) || Input.GetMouseButtonUp(1) || Input.GetMouseButtonUp(2);
            if (!visible || (!down && !held && !up)) { pressOwner = 0; return; }
            if (pressOwner == 0) pressOwner = down && MouseOverPanel() ? PanelPress : WorldPress;
            // Clicking the world ends typing in a panel field, so that click and later keys reach the game.
            if (pressOwner == WorldPress && down && capturingKey < 0) GUIUtility.keyboardControl = 0;
        }
        public static bool IsLocked(Stat stat) { return stat != null && lockedStats.Contains(stat); }

        internal static bool Ready()
        {
            GameManager gm = Singleton<GameManager>.Instance;
            return gm.getCurrentGameStateId() == "GameStateGame" && (bool)gameReady.GetValue(gm);
        }

        // OnGUI can run before Tick has adopted the EntityManager of a world that just became ready.
        private bool WorldReady() { return Ready() && manager != null && manager == TransientSingleton<EntityManager>.CurrentInstance; }

        private void Tick()
        {
            RefreshLanguage(false);
            SavePreferences(false);
            bool captured = CaptureShortcut();
            if (!captured && Input.GetKeyDown(KeyCode.F11))
            {
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift), collapsed = preferences.Collapsed;
                FeaturePolicy.PanelKey(shift, ref visible, ref collapsed);
                preferences.Collapsed = collapsed;
                CancelKillConfirmation(); if (ui != null) ui.ArmedAction = null;
                inputBlockedUntilFrame = Time.frameCount + 1; GUI.FocusControl(null);
            }
            if (!captured && Input.GetKeyDown(KeyCode.Escape) && FeaturePolicy.EscapeEndsTyping(visible, GUIUtility.keyboardControl != 0))
            { inputBlockedUntilFrame = Time.frameCount + 1; GUI.FocusControl(null); }
            TrackPointer();
            if (diagnostic) DiagnosticTick();
            if (!Ready())
            {
                ClearTerrainPlacement();
                ClearMultiplierWorld();
                CancelKillConfirmation();
                overlayPause.Clear(); autoPauseRequested = false;
                lastSpawnUntil = 0;
                lockedStats.Clear();
                jobs.Clear();
                actions.Clear();
                if (manager != null) { manager = null; resources.Clear(); animals.Clear(); selectedResource = selectedAnimal = null; }
                if (ui != null) ui.ArmedAction = null;
                return;
            }
            EntityManager current = TransientSingleton<EntityManager>.CurrentInstance;
            if (isolatedTestSession) typeof(SavegameManager).GetField("mAutosaveTimer", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Singleton<SavegameManager>.Instance, 0f);
            if (manager != current)
            {
                ClearTerrainPlacement();
                ClearMultiplierWorld();
                CancelKillConfirmation();
                overlayPause.Clear(); autoPauseRequested = false;
                SafeModel("speed", InitializeWorldSpeed);
                lastSpawnUntil = 0;
                manager = current;
                lockedStats.Clear(); jobs.Clear(); actions.Clear();
                resources.Clear(); animals.Clear();
                selectedResource = selectedAnimal = null;
                if (ui != null) ui.ArmedAction = null;
                SafeModel("spawn.resource", LoadResourceCatalog);
                SafeModel("spawn.animal", LoadAnimalCatalog);
                Debug.Log("[DawnTrainer] Catalog: " + resources.Count + " resources; " + animals.Count + " animals");
            }
            SafeModel("selection", ObserveKillConfirmation);
            SafeModel("terrain.pick", TickTerrainPlacement);
            SafeModel("speed", SyncOverlayPause);
            SafeModel("lock.0", RefreshLocks);
            while (actions.Count > 0) { try { actions.Dequeue()(); } catch (Exception ex) { Report(ex); } }
            SafeModel("hotkeys", HandleHotkeys);
            if (jobs.Count > 0) ProcessJobs();
        }

        private void LoadResourceCatalog()
        {
            List<EntityType> types = TransientSingleton<EntityTypeManager>.CurrentInstance.getTypeEntities<ResourceType>();
            if (types != null) resources.AddRange(types);
            selectedResource = resources.Find(t => t.getId() == preferences.Resource) ?? (resources.Count > 0 ? resources[0] : null);
        }

        private void LoadAnimalCatalog()
        {
            List<EntityType> types = TransientSingleton<EntityTypeManager>.CurrentInstance.getTypeEntities<AnimalType>();
            if (types != null) animals.AddRange(types);
            selectedAnimal = animals.Find(t => t.getId() == preferences.Animal) ?? (animals.Count > 0 ? animals[0] : null);
        }

        private void InitializeWorldSpeed()
        { float speed = TransientSingleton<TimeManager>.CurrentInstance.getTimeScale(); lastRunningSpeed = speed > 0 ? speed : 1; }

        private void HandleHotkeys()
        {
            GameCamera camera = TransientSingleton<GameCamera>.CurrentInstance;
            TimeManager time = TransientSingleton<TimeManager>.CurrentInstance;
            // Action hotkeys stay off while the panel is open, even when its surroundings take clicks.
            bool allowed = TrainerPolicy.AllowsHotkeys(Ready(), visible || BlockInput(),
                camera != null && camera.isInteractive() && !camera.isTransitioning(),
                time == null || time.isRealPaused(), Singleton<GuiManager>.Instance.anyModalPanels(),
                GUIUtility.keyboardControl != 0);
            if (!allowed || !killHotkey) hotkeyKillConfirmation.Clear();
            if (!allowed) return;
            bool modified = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)
                || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)
                || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            TrainerCommand command = TrainerPolicy.SelectCommand(allowed, modified, buildHotkey, killHotkey, giveHotkey,
                ActionKeyDown(0), ActionKeyDown(1), ActionKeyDown(2));
            if (command == TrainerCommand.None) return;
            // The game's original input handlers run after Frame(). Consume only this frame.
            inputBlockedUntilFrame = Time.frameCount;
            switch (command)
            {
                case TrainerCommand.CompleteSelection: RunFeature("complete", delegate { CompleteSelected(); }); break;
                case TrainerCommand.KillSelection: if (HotkeyKillConfirmed()) RunFeature("kill", delegate { KillSelected(); }); break;
                case TrainerCommand.GiveResource: RunFeature("spawn.resource", QueueResource); break;
            }
        }

        internal void RefreshLocks()
        {
            lockedStats.Clear();
            if (manager == null) return;
            List<Human> humans = manager.getPlayerHumans();
            if (humans != null) foreach (Human human in humans) Protect(human);
            if (domestic)
            {
                List<Entity> list = manager.getTypeEntities<Animal>(Team.Player);
                if (list != null) foreach (Entity entity in list) Protect(entity as Being);
            }
        }

        private void Protect(Being being)
        {
            if (being == null || being.isDestroyed() || !being.isAlive()) return;
            AddLock(being.getHealth(), 0); AddLock(being.getNutrition(), 1);
            AddLock(being.getHydration(), 2); AddLock(being.getTemperature(), 3); AddLock(being.getStamina(), 4);
            Human human = being as Human;
            if (human != null) { AddLock(human.getRest(), 5); AddLock(human.getMorale(), 6); }
        }

        private static void AddLock(Stat stat, int index)
        {
            if (Locks[index] && stat != null) { lockedStats.Add(stat); stat.setValue(1f); }
        }

        private void Enqueue(Action action)
        { string key = featureContext; actions.Enqueue(delegate { if (key.Length == 0) action(); else RunFeature(key,action); }); }
        private void Notify(string message)
        {
            uiStatusError = false;
            status = message; statusUntil = Time.realtimeSinceStartup + 8;
            if (!visible) toastUntil = Time.realtimeSinceStartup + 4;
            Debug.Log("[DawnTrainer] " + message);
        }
        private void Report(Exception ex)
        {
            lastSpawnUntil = 0;
            uiStatusError = true;
            string message = ex.GetType().Name + ": " + ex.Message;
            status = ex is InvalidOperationException ? ex.Message : Lang.Pick("操作未完成：", "Action failed: ") + ex.Message; statusUntil = Time.realtimeSinceStartup + 10;
            if (!visible) toastUntil = Time.realtimeSinceStartup + 4;
            if (message != lastError || Time.realtimeSinceStartup - lastErrorTime > 10)
            { Debug.LogError("[DawnTrainer] " + ex); lastError = message; lastErrorTime = Time.realtimeSinceStartup; }
        }

        internal int CompleteSelected()
        {
            List<Buildable> targets = new List<Buildable>();
            foreach (PhysicalEntity entity in SelectionSnapshot()) if (CanComplete(entity)) targets.Add((Buildable)entity);
            int completed = 0;
            KnowledgeManager knowledge = TransientSingleton<KnowledgeManager>.CurrentInstance;
            foreach (Buildable target in targets)
            {
                if (TrainerPolicy.CompleteBuild(target.isBuilt(),
                    delegate { return target.increaseBuildProgress(1f - target.getBuildProgress()); },
                    delegate { knowledge.onBuildableBuilt(target); })) completed++;
            }
            Notify(completed > 0 ? Lang.Pick("已完成 ", "Completed ") + completed + Lang.Pick(" 个建造", " builds") : Lang.Pick("请先选中未完工的建筑", "Select unfinished buildings first"));
            return completed;
        }

        internal int KillSelected()
        {
            List<Being> targets = new List<Being>();
            foreach (PhysicalEntity entity in SelectionSnapshot()) if (CanKill(entity)) targets.Add((Being)entity);
            foreach (Being target in targets) { target.getHealth().setValue(0f); target.triggerDeath(DeathType.Killed); }
            Notify(targets.Count > 0 ? Lang.Pick("已杀死 ", "Killed ") + targets.Count + Lang.Pick(" 个单位", " units") : Lang.Pick("请先选中人物或动物", "Select a person or animal first"));
            return targets.Count;
        }

        // Player villagers in the selection; killing them needs a second confirmation.
        private string SelectedVillagers()
        {
            int count = 0; string first = null;
            foreach (PhysicalEntity entity in SelectionSnapshot())
            {
                Human human = entity as Human;
                if (human != null && human.getTeam() == Team.Player && CanKill(human)) { count++; if (first == null) first = human.getName(); }
            }
            return count == 0 ? null : count == 1 ? first : first + Lang.Pick(" 等 ", " · ") + count + Lang.Pick(" 人", " villagers");
        }

        private string SelectionSignature()
        {
            StringBuilder text = new StringBuilder();
            foreach (PhysicalEntity entity in SelectionSnapshot()) text.Append(RuntimeHelpers.GetHashCode(entity)).Append(',');
            return text.ToString();
        }

        private void CancelKillConfirmation()
        { hotkeyKillConfirmation.Clear(); if (ui != null && ui.ArmedAction == "kill") ui.ArmedAction = null; }

        private void ObserveKillConfirmation()
        {
            string current = SelectionSignature(); float now = Time.realtimeSinceStartup;
            hotkeyKillConfirmation.Observe(current, now);
            if (ui != null && ui.ArmedAction == "kill" && (now >= armedUntil || current != armedSignature)) ui.ArmedAction = null;
        }

        // The kill hotkey needs a second press on the same selection within 4 seconds when villagers are included.
        private bool HotkeyKillConfirmed()
        {
            string villagers = SelectedVillagers(), signature = SelectionSignature();
            if (villagers == null) { hotkeyKillConfirmation.Clear(); return true; }
            if (hotkeyKillConfirmation.Confirm(signature, Time.realtimeSinceStartup)) return true;
            Notify(Lang.Pick("含村民 ", "Villagers: ") + villagers + Lang.Pick("，4 秒内再按 ", ". Within 4s press ") + preferences.Keys[1] + Lang.Pick(" 确认", " again"));
            return false;
        }

        internal void AddKnowledge(int amount)
        {
            TransientSingleton<KnowledgeManager>.CurrentInstance.addKnowledge(Lang.Pick("修改器：添加知识点", "Trainer: add knowledge"), amount, null, Vector3.zero);
            Notify(Lang.Pick("已添加 ", "Added ") + amount + Lang.Pick(" 知识点", " knowledge"));
        }

        private Vector3 SpawnPosition()
        {
            List<PhysicalEntity> selected = SelectionSnapshot();
            if (spawnLocation == 0 && selected.Count > 0)
                return selected[0].getPosition();
            Camera camera = TransientSingleton<GameCamera>.CurrentInstance.getCameraComponent();
            RaycastHit hit;
            if (Physics.Raycast(camera.ScreenPointToRay(new Vector3(Screen.width / 2f, Screen.height / 2f, 0)), out hit, 2000f, TerrainConstants.TerrainLayerMask))
                return hit.point;
            throw new InvalidOperationException(Lang.Pick("画面中心没有地面，请调整镜头", "No ground at screen center. Move the camera."));
        }

        private int ReadQuantity(string text, int maximum)
        {
            int amount;
            if (!Int32.TryParse(text, out amount) || amount < 1 || amount > maximum)
                throw new InvalidOperationException(Lang.Pick("数量请输入 1–", "Enter a whole number from 1 to ") + maximum + Lang.Pick(" 的整数", ""));
            return amount;
        }

        private void QueueResource()
        {
            if (selectedResource == null) return;
            QueueSpawn(selectedResource, ReadQuantity(quantity, 1000), SpawnPosition(), Age.Count, Gender.Count);
        }

        private void QueueAnimal()
        {
            if (selectedAnimal == null) return;
            QueueSpawn(selectedAnimal, ReadQuantity(animalQuantity, 50), SpawnPosition(), (Age)age, gender == 2 ? Gender.Count : (Gender)gender);
        }

        internal void QueueSpawn(EntityType type, int amount, Vector3 position, Age spawnAge, Gender spawnGender)
        {
            TrainerCompatibility.Require(SpawnFeature(type));
            if (jobs.Count > 0) throw new InvalidOperationException(Lang.Pick("请等当前添加完成", "Wait for spawning to finish"));
            lastSpawnUntil = 0;
            batchTotal = amount; batchDone = 0; batchLabel = CatalogName(type);
            jobs.Enqueue(new SpawnJob { Manager = manager, Type = type, Position = position, Remaining = amount, Total = amount, Age = spawnAge, Gender = spawnGender });
            Notify(Lang.Pick("正在添加 ", "Adding ") + CatalogName(type) + " × " + amount);
        }

        private static string SpawnFeature(EntityType type)
        { return type is AnimalType ? "spawn.animal" : "spawn.resource"; }

        private void ProcessJobs()
        {
            if (jobs.Count == 0) return;
            SpawnJob job = jobs.Peek();
            if (manager != job.Manager) { jobs.Clear(); return; }
            string key = SpawnFeature(job.Type);
            try
            {
                // Never silently skip a disabled job. An in-flight batch must
                // release the busy state even if a dependency fails mid-frame.
                TrainerCompatibility.Require(key);
                if (key == "spawn.animal") ProcessSpawnBatch(job, 2, 4f, SpawnAnimal);
                else ProcessSpawnBatch(job, 12, 1.6f, SpawnResource);
            }
            catch (Exception error)
            {
                jobs.Clear(); lastSpawnUntil = 0;
                TrainerCompatibility.RecordFailure(key, error);
                throw;
            }
        }

        private void SpawnResource(SpawnJob job, Vector3 position)
        {
            ResourceType resource = (ResourceType)job.Type;
            Resource created = manager.createResourceOnFloor(resource, position);
            TransientSingleton<KnowledgeManager>.CurrentInstance.onResourceAcquired(resource, created.getPosition());
        }

        private void SpawnAnimal(SpawnJob job, Vector3 position)
        {
            Animal created = manager.createEntityOnFloor<Animal>(job.Type, new EntityParameters(position, Quaternion.identity, job.Age, job.Gender));
            if (created.getTeam() == Team.Player) TransientSingleton<KnowledgeManager>.CurrentInstance.onNewResidentAnimal(created);
            created.onSpawn();
        }

        private void ProcessSpawnBatch(SpawnJob job, int limit, float radius, Action<SpawnJob, Vector3> spawn)
        {
            int count = Math.Min(limit, job.Remaining);
            for (int i = 0; i < count; i++)
            {
                Vector2 offset = UnityEngine.Random.insideUnitCircle * radius;
                spawn(job, job.Position + new Vector3(offset.x, 0, offset.y));
                job.Remaining--; batchDone++;
            }
            if (job.Remaining != 0) return;
            jobs.Dequeue();
            TransientSingleton<GameGuiManager>.CurrentInstance.requestRefresh();
            if (jobs.Count == 0)
            {
                lastSpawnName = batchLabel; lastSpawnCount = batchTotal; lastSpawnUntil = Time.realtimeSinceStartup + 6;
                Notify(Lang.Pick("已添加 ", "Added ") + batchLabel + " × " + batchTotal);
            }
        }

        private void Reset()
        {
            ClearTerrainPlacement();
            lastSpawnUntil = 0;
            Array.Clear(Locks, 0, Locks.Length); lockedStats.Clear(); domestic = buildHotkey = killHotkey = giveHotkey = false;
            jobs.Clear(); CancelKillConfirmation(); ResetMultipliers(); lastRunningSpeed = 1;
            SafeModel("speed", ResetWorldSpeed);
            if (TrainerCompatibility.Issue("speed") != null)
            {
                overlayPause.Clear(); autoPauseRequested = false;
                Notify(Lang.Pick("其他修改已关闭，游戏速度接口不可用，无法恢复 1×", "Changes off. Speed unavailable, cannot restore 1×"));
                return;
            }
            Notify(overlayPause.ResetPending ? Lang.Pick("已全部关闭，关闭菜单后恢复 1×", "Changes off. Close the menu to restore 1×")
                : overlayPause.Owns ? Lang.Pick("已全部关闭，关闭面板后恢复 1×", "Changes off. Close the panel to restore 1×") : Lang.Pick("已全部关闭，速度恢复 1×", "Changes off. Speed restored to 1×"));
        }

        private void ResetWorldSpeed()
        {
            TimeManager time = TransientSingleton<TimeManager>.CurrentInstance;
            float? speed = overlayPause.ResetSpeed(time.isRealPaused(), visible && preferences.AutoPause);
            if (speed.HasValue) time.setTimeScale(speed.Value);
        }

        private void OnDestroy()
        {
            ClearMultiplierWorld();
            SavePreferences(true);
            lockedStats.Clear(); instance = null;
            foreach (Texture2D texture in textures) Destroy(texture);
            if (skin != null) { if (skin.font != null) Destroy(skin.font); Destroy(skin); }
        }

        private void DiagnosticTick()
        {
            // Explicit opt-in integration checks in a new, unsaved world only.
            if (Time.realtimeSinceStartup - diagnosticStart > 180)
            {
                Debug.LogError("[DawnTrainer.Test] TIMEOUT"); diagnostic = false;
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "--trainer-test-quit") >= 0) Application.Quit();
                return;
            }
            GameManager gm = Singleton<GameManager>.Instance;
            if (diagnosticPhase == 0 && gm.getCurrentGameStateId() == "GameStateTitle" && (bool)gameReady.GetValue(gm))
            {
                diagnosticPhase = 1;
                string scenario = Scenario.getScenarioPath("continental_dawn");
                gm.setState(new GameStateGame(new GameParameters(scenario, 0, "TrainerTest", GameModeType.Normal, StartMode.Settled, null)));
                Debug.Log("[DawnTrainer.Test] Loading temporary unsaved world: " + scenario);
            }
            else if (diagnosticPhase == 1 && gm.getCurrentGameStateId() == "GameStateGame")
            {
                GameState state = (GameState)gameState.GetValue(gm);
                if (state.isLoaded() && !(bool)gameReady.GetValue(gm)) { state.onReady(); gameReady.SetValue(gm, true); }
                if (Ready() && manager != null)
                {
                    diagnosticPhase = 2;
                    Enqueue(delegate { IntegrationChecks.Run(this, manager); });
                }
            }
            else if (diagnosticPhase == 2)
            {
                IntegrationChecks.Poll(this, manager);
                if (IntegrationChecks.Finished)
                {
                    diagnostic = false; visible = true; page = TrainerView.PageTargets;
                    Reset(); TransientSingleton<TimeManager>.CurrentInstance.fakePause();
                    Notify(Lang.Pick("自检完成，当前为未保存的测试地图", "Checks complete. This test map is unsaved."));
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--trainer-test-quit") >= 0) Application.Quit();
                }
            }
        }
    }
}
