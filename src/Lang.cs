using System;
using System.Collections.Generic;
using System.Globalization;

namespace DawnTrainer
{
    internal static class Lang
    {
        // Settings.getLanguage returns short IDs. Workshop translations can supply their own IDs.
        internal static bool Chinese = true;
        internal static bool IsChinese(string id)
        {
            if (String.IsNullOrWhiteSpace(id)) return false;
            string s = id.Trim().ToLowerInvariant().Replace('_', '-');
            return s == "cn" || s.StartsWith("cn-") || s == "zh" || s.StartsWith("zh-") ||
                s == "zho" || s == "chs" || s == "cht" || s == "tw" || s == "schinese" ||
                s == "tchinese" || s.Contains("chinese") || s.Contains("中文") || s.Contains("汉化") || s.Contains("漢化");
        }

        internal static bool Resolve(string mode, string game, string system)
        {
            if (mode == "zh" || mode == "en") return mode == "zh";
            return IsChinese(String.IsNullOrWhiteSpace(game) ? system : game);
        }

        internal static string Pick(string zh, string en) { return Chinese ? zh : en; }

        // Only localize known catalog IDs. Preserve the game name for modded entries.
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "bear", "熊" },
            { "cave_bear", "洞熊" },
            { "deer", "鹿" },
            { "megaloceros", "大角鹿" },
            { "reindeer", "驯鹿" },
            { "wolf", "狼" },
            { "cave_lion", "洞狮" },
            { "cave_hyena", "洞鬣狗" },
            { "dog", "狗" },
            { "mammoth", "猛犸象" },
            { "woolly_rhinoceros", "披毛犀" },
            { "elasmotherium", "板齿犀" },
            { "vulture", "秃鹫" },
            { "eagle", "鹰" },
            { "dove", "鸽子" },
            { "ibex", "北山羊" },
            { "mouflon", "盘羊" },
            { "goat", "山羊" },
            { "sheep", "绵羊" },
            { "ancient_bison", "古野牛" },
            { "bison", "野牛" },
            { "muskox", "麝牛" },
            { "pig", "猪" },
            { "boar", "野猪" },
            { "aurochs", "原牛" },
            { "cattle", "牛" },
            { "wild_horse", "野马" },
            { "horse", "马" },
            { "feral_horse", "野化马" },
            { "wild_donkey", "野驴" },
            { "donkey", "驴" },
            { "wooden_spear", "木矛" },
            { "wooden_harpoon", "木鱼叉" },
            { "bone_harpoon", "骨鱼叉" },
            { "fishing_rod", "钓竿" },
            { "fish_trap", "鱼篓" },
            { "bone_spear", "骨矛" },
            { "bone_knife", "骨刀" },
            { "bone_sickle", "骨镰" },
            { "flint_spear", "燧石矛" },
            { "biface", "手斧" },
            { "flint_axe", "燧石斧" },
            { "flint_pick", "燧石镐" },
            { "flint", "燧石" },
            { "sticks", "树枝" },
            { "berries", "浆果" },
            { "fruit", "水果" },
            { "nuts", "坚果" },
            { "raw_skin", "生皮" },
            { "raw_meat", "生肉" },
            { "bone", "骨头" },
            { "cured_meat", "腌肉" },
            { "dry_skin", "干皮" },
            { "leather", "皮革" },
            { "raw_fish", "鲜鱼" },
            { "dry_fish", "干鱼" },
            { "log", "原木" },
            { "grain", "谷物" },
            { "flour", "面粉" },
            { "bread", "面包" },
            { "waterskin", "水囊" },
            { "stone", "石头" },
            { "charcoal", "木炭" },
            { "copper_ore", "铜矿石" },
            { "tin_ore", "锡矿石" },
            { "iron_ore", "铁矿石" },
            { "copper", "铜" },
            { "bronze", "青铜" },
            { "iron", "铁" },
            { "steel", "钢" },
            { "bow", "弓" },
            { "composite_bow", "复合弓" },
            { "straw", "稻草" },
            { "mud", "泥土" },
            { "sling", "投石索" },
            { "tannin", "单宁" },
            { "copper_spear", "铜矛" },
            { "copper_axe", "铜斧" },
            { "bronze_spear", "青铜矛" },
            { "bronze_knife", "青铜刀" },
            { "bronze_axe", "青铜斧" },
            { "iron_spear", "铁矛" },
            { "iron_knife", "铁刀" },
            { "iron_axe", "铁斧" },
            { "steel_spear", "钢矛" },
            { "steel_knife", "钢刀" },
            { "steel_axe", "钢斧" },
            { "bronze_sword", "青铜剑" },
            { "iron_sword", "铁剑" },
            { "flint_knife", "燧石刀" },
            { "copper_knife", "铜刀" },
            { "steel_sword", "钢剑" },
            { "skins_outfit", "兽皮装" },
            { "leather_outfit", "皮革装" },
            { "wool_outfit", "羊毛装" },
            { "linen_outfit", "亚麻装" },
            { "steel_pick", "钢镐" },
            { "copper_pick", "铜镐" },
            { "bronze_pick", "青铜镐" },
            { "iron_pick", "铁镐" },
            { "linen", "亚麻" },
            { "linen_cloth", "亚麻布" },
            { "pulses", "豆类" },
            { "steel_sickle", "钢镰" },
            { "copper_sickle", "铜镰" },
            { "bronze_sickle", "青铜镰" },
            { "iron_sickle", "铁镰" },
            { "flint_sickle", "燧石镰" },
            { "round_shield", "圆盾" },
            { "oval_shield", "椭圆盾" },
            { "leather_armor", "皮甲" },
            { "mail_armor", "锁子甲" },
            { "milk", "牛奶" },
            { "water", "水" },
            { "cheese", "奶酪" },
            { "beer", "啤酒" },
            { "wool", "羊毛" },
            { "wool_cloth", "羊毛布" },
            { "megalith", "巨石" },
        };

        internal static string Catalog(string id, string nativeName, string game)
        {
            string zh;
            if (String.IsNullOrEmpty(id) || !Names.TryGetValue(id, out zh)) return nativeName;
            if (Chinese) return IsChinese(game) && !String.IsNullOrEmpty(nativeName) ? nativeName : zh;
            if (!String.IsNullOrEmpty(game) && game.StartsWith("en", StringComparison.OrdinalIgnoreCase)
                && !String.IsNullOrEmpty(nativeName)) return nativeName;
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('_', ' '));
        }
    }
}
