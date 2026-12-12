using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;

// Each simulated game version is loaded in a separate process. The record comes
// from the trainer's unsaved test map, never from a player's save.
internal static class TerrainRoundTripChecks
{
    private const string Record = "1\n1880|RmxpbnQ=|0|1169.08923|29.54644|786.322632|-0.0588288121|0.8858386|-0.460248947|14|0\n";
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static int Main(string[] args)
    {
        try
        {
            string input = args[0], output = args[1];
            File.WriteAllText(input, String.Join("\r\n", new[] {
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>", "<save_state>",
                "    <weather value=\"Sunny\"/>", "    <wind value=\"Calm\"/>", "    <sky_index value=\"0\"/>",
                "    <switch_to_snow_time value=\"0\"/>", "    <harvested_trees/>", "    <cut_trees/>",
                "    <dawn_trainer_deposits_v1 value=\"" + Record + "\"/>", "</save_state>", ""
            }));
            Assembly game = Assembly.LoadFrom("Assembly-CSharp.dll");
            Type saveState = game.GetType("DawnOfMan.TerrainManager+SaveState", true);
            object state = Activator.CreateInstance(saveState, true);
            XmlDocument xml = new XmlDocument();
            xml.LoadXml(File.ReadAllText(input));
            Type readerType = game.GetType("MadrugaShared.Deserializer", true);
            object reader = Activator.CreateInstance(readerType, Instance, null, new object[] { input, null }, null);
            readerType.GetMethod("deserializeObject", Instance).Invoke(reader, new object[] { state, xml.DocumentElement });
            FieldInfo field = saveState.GetField("DawnTrainerDepositsV1");
            if (field == null || (string)field.GetValue(state) != Record) throw new Exception("Saved deposit did not load");
            game.GetType("MadrugaShared.Serializer", true).GetMethod("serializePath").Invoke(null, new object[] { output, state });
            if (!File.ReadAllBytes(input).SequenceEqual(File.ReadAllBytes(output))) throw new Exception("Terrain XML changed on save");
            Console.WriteLine("PASS " + args[2] + " game serializer preserves saved Flint deposit (index 1880, amount 14)");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.GetBaseException()); return 1; }
    }
}
