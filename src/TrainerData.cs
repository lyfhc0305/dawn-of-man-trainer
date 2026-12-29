using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DawnTrainer
{
    public static class TrainerCompatibility
    {
        private static readonly Dictionary<string,string> issues = new Dictionary<string,string>(StringComparer.Ordinal);
        public static void Configure(string manifest)
        {
            issues.Clear();
            foreach (string row in (manifest ?? "").Split('\n')) { int split = row.IndexOf('='); if (split > 0) issues[row.Substring(0,split)] = row.Substring(split+1); }
        }
        public static Dictionary<string,string> Snapshot() { return new Dictionary<string,string>(issues); }
        public static string Feature(string action)
        {
            if (action.StartsWith("terrain.", StringComparison.Ordinal) || action.StartsWith("deposit.", StringComparison.Ordinal)) return "terrain.place";
            if (action.StartsWith("lock.", StringComparison.Ordinal) || action == "stats.all" || action == "domestic") return "locks";
            if (action.StartsWith("multiplier.", StringComparison.Ordinal)) {
                string[] parts = action.Split('.'); string kind = parts.Length > 1 ? parts[1] : "";
                return kind == "storage" || kind == "carry" || kind == "transport" ? "capacity" : kind + "_speed";
            }
            if (action == "pause" || action == "prefs.autopause" || action.StartsWith("speed", StringComparison.Ordinal)) return "speed";
            if (action.StartsWith("weather.",StringComparison.Ordinal)) return "weather";
            if (action.StartsWith("rescue.", StringComparison.Ordinal)) return "rescue";
            if (action.StartsWith("repair.", StringComparison.Ordinal)) return "repair";
            if (action.StartsWith("invite.", StringComparison.Ordinal)) return "visitors";
            if (action == "pack.execute" || action == "spawn.resource") return "spawn.resource";
            if (action.StartsWith("knowledge", StringComparison.Ordinal)) return "knowledge";
            if (action.StartsWith("complete", StringComparison.Ordinal)) return "complete";
            if (action.StartsWith("kill", StringComparison.Ordinal)) return "kill";
            return action;
        }
        public static string Issue(string action) { return Issue(issues, action); }
        // The canvas, hotkeys and queued actions must see the same dependencies.
        internal static string Issue(IDictionary<string,string> availableIssues, string action)
        {
            if (availableIssues == null) return null;
            string key = Feature(action), reason;
            if (availableIssues.TryGetValue(key, out reason)) return reason;
            if (key == "terrain.place" && availableIssues.TryGetValue("terrain", out reason)) return reason;
            if (key == "supply.building" && availableIssues.TryGetValue("spawn.resource", out reason)) return reason;
            return null;
        }
        public static void Require(string action)
        { string reason = Issue(action); if (reason != null) throw new InvalidOperationException(Lang.Pick("本项暂不可用：", "Unavailable: ") + reason); }
        public static bool RecordFailure(string action, Exception error)
        {
            Exception cause = error.GetBaseException();
            if (!(cause is MemberAccessException) && !(cause is TypeLoadException) && !(cause is InvalidProgramException) && !(cause is BadImageFormatException)) return false;
            issues[Feature(action)] = Lang.Pick("游戏接口已改变：", "Game API changed: ") + cause.Message; return true;
        }
    }

    internal sealed class SupplyLine
    {
        internal string Id = "", Quantity = "10";
        internal int Count { get { int count; return Int32.TryParse(Quantity, out count) ? count : 0; } }
        internal SupplyLine Clone() { return new SupplyLine { Id = Id, Quantity = Quantity }; }
    }
    internal sealed class SupplyPack
    {
        internal string Name = Lang.Pick("新物资包", "New pack");
        // Keep persisted names in their original language until the user edits the field.
        internal string DisplayName
        {
            get
            {
                if (Name == "建村材料") return Lang.Pick(Name, "Village supplies");
                if (Name == "过冬补给") return Lang.Pick(Name, "Winter supplies");
                return Name;
            }
        }
        internal readonly List<SupplyLine> Lines = new List<SupplyLine>();
    }
    internal sealed class TrainerPreferences
    {
        internal string[] Keys = { "Insert", "Delete", "F10" };
        internal bool AutoPause, Collapsed;
        internal int UiScale = 100, Dock;
        internal string Language = "auto";
        internal string Quantity = "10", AnimalQuantity = "1", Resource = "", Animal = "";
        internal float WindowX, WindowY;
        internal readonly HashSet<string> Favorites = new HashSet<string>(StringComparer.Ordinal);
        internal readonly List<SupplyPack> Packs = new List<SupplyPack>();
        internal static TrainerPreferences Defaults()
        {
            TrainerPreferences p = new TrainerPreferences();
            SupplyPack village = new SupplyPack { Name = "建村材料" };
            village.Lines.Add(new SupplyLine { Id = "log", Quantity = "20" });
            village.Lines.Add(new SupplyLine { Id = "sticks", Quantity = "30" });
            village.Lines.Add(new SupplyLine { Id = "stone", Quantity = "20" });
            village.Lines.Add(new SupplyLine { Id = "flint", Quantity = "10" });
            SupplyPack winter = new SupplyPack { Name = "过冬补给" };
            winter.Lines.Add(new SupplyLine { Id = "cured_meat", Quantity = "30" });
            winter.Lines.Add(new SupplyLine { Id = "dry_fish", Quantity = "20" });
            winter.Lines.Add(new SupplyLine { Id = "skins_outfit", Quantity = "10" });
            p.Packs.Add(village); p.Packs.Add(winter); return p;
        }
        private static string Encode(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? "")); }
        private static string Decode(string s) { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); }
        internal string Serialize()
        {
            StringBuilder b = new StringBuilder("Version=1\n");
            for (int i = 0; i < 3; i++) b.Append("Key" + i + "=" + Keys[i] + "\n");
            b.Append("AutoPause=" + AutoPause + "\nUiScale=" + UiScale + "\nQuantity=" + Quantity + "\nAnimalQuantity=" + AnimalQuantity + "\n");
            b.Append("Language=" + Language + "\n");
            b.Append("Dock=" + Dock + "\nCollapsed=" + Collapsed + "\n");
            b.Append("Resource=" + Encode(Resource) + "\nAnimal=" + Encode(Animal) + "\n");
            b.Append("WindowX=" + WindowX.ToString("R", CultureInfo.InvariantCulture) + "\nWindowY=" + WindowY.ToString("R", CultureInfo.InvariantCulture) + "\n");
            List<string> favorites = new List<string>(Favorites); favorites.Sort(StringComparer.Ordinal);
            foreach (string id in favorites) b.Append("Favorite=" + Encode(id) + "\n");
            foreach (SupplyPack pack in Packs)
            {
                b.Append("Pack=" + Encode(pack.Name) + "\n");
                foreach (SupplyLine line in pack.Lines) b.Append("Item=" + Encode(line.Id) + "," + Encode(line.Quantity) + "\n");
            }
            return b.ToString();
        }
        internal static TrainerPreferences Deserialize(string text)
        {
            if (text.Length > 262144) throw new InvalidDataException(Lang.Pick("偏好文件过大", "Preferences file too large"));
            TrainerPreferences p = new TrainerPreferences(); SupplyPack current = null;
            foreach (string raw in text.Split('\n'))
            {
                string row = raw.TrimEnd('\r'); int split = row.IndexOf('='); if (split < 0) continue;
                string key = row.Substring(0, split), value = row.Substring(split + 1);
                try
                {
                    int count; float number; bool flag;
                    if (key == "Version" && value != "1") throw new InvalidDataException(Lang.Pick("偏好版本不兼容", "Unsupported preference version"));
                    if (key == "Key0" || key == "Key1" || key == "Key2") { if (value.Length < 32) p.Keys[key[3] - '0'] = value; }
                    else if (key == "AutoPause" && Boolean.TryParse(value, out flag)) p.AutoPause = flag;
                    else if (key == "UiScale" && Int32.TryParse(value, out count) && Array.IndexOf(FeaturePolicy.UiScales, count) >= 0) p.UiScale = count;
                    else if (key == "Language") p.Language = value == "zh" || value == "en" ? value : "auto";
                    else if (key == "Dock" && Int32.TryParse(value, out count) && count >= 0 && count <= 2) p.Dock = count;
                    else if (key == "Collapsed" && Boolean.TryParse(value, out flag)) p.Collapsed = flag;
                    else if (key == "Quantity" && Int32.TryParse(value, out count) && count >= 1 && count <= 1000) p.Quantity = value;
                    else if (key == "AnimalQuantity" && Int32.TryParse(value, out count) && count >= 1 && count <= 50) p.AnimalQuantity = value;
                    else if (key == "Resource") p.Resource = Decode(value);
                    else if (key == "Animal") p.Animal = Decode(value);
                    else if ((key == "WindowX" || key == "WindowY") && Single.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && !Single.IsNaN(number) && !Single.IsInfinity(number) && number >= 0 && number < 10000)
                    { if (key == "WindowX") p.WindowX = number; else p.WindowY = number; }
                    else if (key == "Favorite" && p.Favorites.Count < 128) { string id = Decode(value); if (id.Length < 80) p.Favorites.Add(id); }
                    else if (key == "Pack")
                    {
                        current = null;
                        if (p.Packs.Count < 16) { current = new SupplyPack { Name = Decode(value) }; if (current.Name.Length > 32) current.Name = current.Name.Substring(0, 32); p.Packs.Add(current); }
                    }
                    else if (key == "Item" && current != null && current.Lines.Count < 64)
                    {
                        string[] cells = value.Split(','); if (cells.Length != 2) continue;
                        string id = Decode(cells[0]), quantity = Decode(cells[1]);
                        if (id.Length < 80 && quantity.Length <= 4) current.Lines.Add(new SupplyLine { Id = id, Quantity = quantity });
                    }
                }
                catch (FormatException) { /* Skip a damaged entry, without executing it. */ }
            }
            if (p.Keys[0] == p.Keys[1] || p.Keys[0] == p.Keys[2] || p.Keys[1] == p.Keys[2]) p.Keys = new string[] { "Insert", "Delete", "F10" };
            return p;
        }
        internal static TrainerPreferences Load(string path) { return File.Exists(path) ? Deserialize(File.ReadAllText(path, Encoding.UTF8)) : Defaults(); }
        // An unreadable file is backed up before defaults may replace it; if that fails, nothing is written this session.
        internal static TrainerPreferences LoadSafely(string path, out bool writable, out string problem)
        {
            writable = true; problem = null;
            try { return Load(path); }
            catch (Exception ex)
            {
                string backup = path + ".unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                try { File.Copy(path, backup, false); problem = ex.Message + Lang.Pick("；原文件已备份为 ", ". Backup saved to ") + backup; }
                catch (Exception copy) { writable = false; problem = ex.Message + Lang.Pick("；无法备份，本次不保存偏好：", ". Backup failed. Preferences will not be saved: ") + copy.Message; }
                return Defaults();
            }
        }
        internal void Save(string path)
        {
            string folder = Path.GetDirectoryName(path); Directory.CreateDirectory(folder);
            string staged = path + ".tmp"; File.WriteAllText(staged, Serialize(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(staged, path, null); else File.Move(staged, path);
        }
    }
    internal static class FeaturePolicy
    {
        internal const int MaximumTotal = 5000, MaximumJobs = 128;
        internal static readonly int[] UiScales = { 80, 90, 100, 110, 125, 150 };
        internal const float DrawerWidth = 400, DrawerHeight = 620;
        // 100% keeps the drawer near 58% of screen height (never below 1:1), so on 16:9 screens it sits between
        // the game's top-right status bar and its bottom-right unit card; the result always fits and snaps to 0.05 steps.
        internal static float DrawerScale(float screenWidth, float screenHeight, int percent)
        {
            float fit = Math.Min((screenWidth - 24) / DrawerWidth, (screenHeight - 24) / DrawerHeight);
            float scale = Math.Min(fit, Math.Max(1, screenHeight * .58f / DrawerHeight) * percent / 100f);
            if (Single.IsNaN(scale) || Single.IsInfinity(scale)) return 1;
            return Math.Max(.25f, (float)Math.Floor(scale * 20 + .0001f) / 20);
        }
        // Docked panels keep 12 units from the screen edge. The right dock starts below the game's top-right status
        // bar; the left dock starts below the resource bar. Both stay on screen when the drawer is taller than the gap.
        internal static void DockPosition(int dock, float screenWidth, float screenHeight, float panelWidth, float panelHeight, out float x, out float y)
        {
            x = dock == 1 ? 12 : screenWidth - panelWidth - 12;
            y = Math.Max(12, Math.Min(screenHeight - panelHeight - 12, screenHeight * (dock == 1 ? .28f : .10f)));
            if (Single.IsNaN(x) || Single.IsInfinity(x)) x = 12;
            if (Single.IsNaN(y) || Single.IsInfinity(y)) y = 12;
        }
        // F11 expands or collapses the panel; when the panel is hidden it opens it expanded.
        // Shift+F11 shows or hides the whole panel and keeps whether it was collapsed.
        internal static void PanelKey(bool shift, ref bool visible, ref bool collapsed)
        {
            if (shift) { visible = !visible; return; }
            if (!visible) { visible = true; collapsed = false; }
            else collapsed = !collapsed;
        }
        // Esc never closes the docked panel, so the game keeps it for deselecting and its menu.
        // Only while a panel field is being typed in does Esc end the typing, and then the game does not see it.
        internal static bool EscapeEndsTyping(bool visible, bool typing) { return visible && typing; }
        internal static float NextPauseSpeed(float current, ref float lastRunning)
        {
            if(current>0){lastRunning=current;return 0;}
            return Single.IsNaN(lastRunning)||Single.IsInfinity(lastRunning)?1:Math.Max(.25f,Math.Min(15,lastRunning));
        }
        internal static float ClampPanelPosition(float position, float screenExtent, float panelExtent)
        {
            float available = Math.Max(0, screenExtent - panelExtent), margin = Math.Min(12, available / 2);
            if (Single.IsNaN(position) || Single.IsInfinity(position)) return available / 2;
            return Math.Max(margin, Math.Min(available - margin, position));
        }
        // Packs are limited to MaximumJobs lines; building plans hold one job per building and material, bounded by MaximumTotal.
        internal static int ValidateSupply(IList<SupplyLine> lines, ISet<string> available, int maximumLines = MaximumJobs)
        {
            if (lines.Count == 0 || lines.Count > maximumLines) throw new InvalidOperationException(Lang.Pick("清单需要 1–", "Use 1–") + maximumLines + Lang.Pick(" 项", " entries"));
            long total = 0;
            foreach (SupplyLine line in lines)
            {
                if (!available.Contains(line.Id)) throw new InvalidOperationException(Lang.Pick("资源不存在：", "Missing resource: ") + line.Id);
                if (line.Count < 1 || line.Count > 1000) throw new InvalidOperationException(Lang.Pick("每项数量需要为 1–1000", "Use 1–1000 per item"));
                total += line.Count;
            }
            if (total > MaximumTotal) throw new InvalidOperationException(Lang.Pick("超过 5000 件，请拆分物资包", "Over 5000 items. Split this pack."));
            return (int)total;
        }
        internal static string ShortcutError(string key, int slot, string[] keys, ISet<string> reserved)
        {
            if (key == "None" || key.StartsWith("Mouse") || key.StartsWith("Joystick") || key.Contains("Shift") || key.Contains("Control") || key.Contains("Alt") || key.Contains("Command") || key.Contains("Windows")) return Lang.Pick("请换一个普通按键", "Choose a regular key");
            if (reserved.Contains(key)) return Lang.Pick("该键已被游戏或系统占用", "Game or system key in use");
            for (int i = 0; i < keys.Length; i++) if (i != slot && keys[i] == key) return Lang.Pick("与其他快捷键重复", "Hotkey already assigned");
            return null;
        }
    }
    internal sealed class OverlayPauseState
    {
        internal bool Owns;
        internal float Desired = 1;
        internal bool ResetPending { get; private set; }
        internal float? Open(float current, bool realPaused)
        { if (Owns || realPaused || current <= 0) return null; Owns = true; Desired = current; return 0; }
        internal float? Close(float current, bool realPaused)
        { bool restore = Owns && !realPaused && current == 0; Owns = false; return restore ? (float?)Desired : null; }
        internal float RequestSpeed(float speed, bool holdForOverlay)
        {
            if(Owns||holdForOverlay){Owns=true;Desired=speed;return 0;}
            return speed;
        }
        // A reset waits for the native menu to release its pause, then uses the current overlay preference.
        internal float? ResetSpeed(bool realPaused, bool holdForOverlay)
        {
            Clear(); ResetPending = realPaused;
            return realPaused ? (float?)null : RequestSpeed(1, holdForOverlay);
        }
        internal float? ResumeReset(bool realPaused, bool holdForOverlay)
        { return ResetPending && !realPaused ? ResetSpeed(false, holdForOverlay) : null; }
        internal void Clear() { Owns = false; Desired = 1; ResetPending = false; }
        // A speed set by the game itself while the panel holds its pause ends that hold.
        internal void Observe(float current) { if (Owns && current > 0) Owns = false; }
    }

    internal static class ProductionPolicy
    {
        internal static bool ValidMultiplier(int value, int maximum) { return value >= 1 && value <= maximum; }
        internal static int ScaledCapacity(int capacity, int multiplier)
        {
            if (capacity <= 0) return capacity;
            if (!ValidMultiplier(multiplier, 10)) multiplier = 1;
            return (int)Math.Min(Int32.MaxValue, (long)capacity * multiplier);
        }
        internal static float ScaleBuildWork(float work, int multiplier)
        {
            if (Single.IsNaN(work) || Single.IsInfinity(work) || work <= 0) return 0;
            if (!ValidMultiplier(multiplier, 20)) multiplier = 1;
            double scaled = (double)work * multiplier;
            return (float)Math.Min(Single.MaxValue, scaled);
        }
    }

    internal sealed class SelectionConfirmation
    {
        private string signature;
        private float until;
        internal void Clear() { signature = null; until = 0; }
        internal void Observe(string current, float now)
        { if (signature != current || now >= until) Clear(); }
        internal bool Confirm(string current, float now)
        {
            Observe(current, now);
            if (signature != null) { Clear(); return true; }
            signature = current; until = now + 4; return false;
        }
    }
}
