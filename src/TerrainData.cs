using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DawnTrainer
{
    // Stored inside the world's native save, independent of preferences and save filenames.
    internal sealed class TerrainDepositRecord
    {
        internal int Index, Variant, Amount, State;
        internal string Prototype;
        internal float X, Y, Z, NX, NY, NZ;
    }

    internal static class TerrainDepositData
    {
        internal const int Maximum = 512;
        internal static string Serialize(List<TerrainDepositRecord> records)
        {
            StringBuilder text = new StringBuilder("1\n");
            foreach (TerrainDepositRecord r in records)
            {
                text.Append(r.Index).Append('|').Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(r.Prototype))).Append('|').Append(r.Variant);
                foreach (float v in new[] { r.X, r.Y, r.Z, r.NX, r.NY, r.NZ }) text.Append('|').Append(v.ToString("R", CultureInfo.InvariantCulture));
                text.Append('|').Append(r.Amount).Append('|').Append(r.State).Append('\n');
            }
            return text.ToString();
        }

        internal static List<TerrainDepositRecord> Deserialize(string text, int firstIndex)
        {
            List<TerrainDepositRecord> result = new List<TerrainDepositRecord>();
            if (String.IsNullOrEmpty(text)) return result; // Existing saves have no extra field.
            if (text.Length > 262144) throw new InvalidDataException(Lang.Pick("新增矿点存档数据过大", "Deposit data too large"));
            string[] rows = text.Split('\n');
            if (rows[0] != "1") throw new InvalidDataException(Lang.Pick("新增矿点存档版本不兼容", "Unsupported deposit data version"));
            for (int i = 1; i < rows.Length; i++)
            {
                if (rows[i].Length == 0) continue;
                string[] c = rows[i].Split('|');
                if (c.Length != 11 || result.Count >= Maximum) throw new InvalidDataException(Lang.Pick("新增矿点存档格式错误", "Invalid deposit format"));
                TerrainDepositRecord r = new TerrainDepositRecord();
                if (!Int32.TryParse(c[0], out r.Index) || r.Index != firstIndex + result.Count ||
                    !Int32.TryParse(c[2], out r.Variant) || r.Variant < 0 || r.Variant > 1 ||
                    !Int32.TryParse(c[9], out r.Amount) || r.Amount < 0 ||
                    !Int32.TryParse(c[10], out r.State) || r.State < 0 || r.State > 3)
                    throw new InvalidDataException(Lang.Pick("新增矿点存档索引或开采状态错误", "Invalid deposit index or mining state"));
                try { r.Prototype = Encoding.UTF8.GetString(Convert.FromBase64String(c[1])); }
                catch (FormatException) { throw new InvalidDataException(Lang.Pick("新增矿点类型错误", "Invalid deposit type")); }
                if (r.Prototype.Length == 0 || r.Prototype.Length > 128) throw new InvalidDataException(Lang.Pick("新增矿点类型错误", "Invalid deposit type"));
                float[] values = new float[6];
                for (int n = 0; n < values.Length; n++)
                    if (!Single.TryParse(c[n + 3], NumberStyles.Float, CultureInfo.InvariantCulture, out values[n]) ||
                        Single.IsNaN(values[n]) || Single.IsInfinity(values[n]) || Math.Abs(values[n]) > 100000)
                        throw new InvalidDataException(Lang.Pick("新增矿点坐标错误", "Invalid deposit coordinates"));
                r.X = values[0]; r.Y = values[1]; r.Z = values[2]; r.NX = values[3]; r.NY = values[4]; r.NZ = values[5];
                float normalLength = r.NX * r.NX + r.NY * r.NY + r.NZ * r.NZ;
                if (normalLength < .9f || normalLength > 1.1f || r.NY <= 0) throw new InvalidDataException(Lang.Pick("新增矿点地面朝向错误", "Invalid deposit surface direction"));
                result.Add(r);
            }
            return result;
        }
    }
}
