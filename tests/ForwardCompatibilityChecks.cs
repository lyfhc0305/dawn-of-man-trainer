using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
internal static class ForwardCompatibilityChecks
{
    private static int checks;
    private sealed class Update
    {
        internal readonly string Label, Expected;
        internal readonly Action<ModuleDefinition> Change;
        internal Update(string label, string expected, Action<ModuleDefinition> change)
        { Label = label; Expected = expected; Change = change; }
    }

    private static bool Calls(TypeDefinition owner, string method, string hook)
    {
        return owner.Methods.Single(m => m.Name == method).Body.Instructions.Any(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).DeclaringType.FullName == "DawnTrainer.Trainer" && ((MethodReference)i.Operand).Name == hook);
    }
    private static void Check(bool condition,string name) { if(!condition)throw new Exception(name);checks++;Console.WriteLine("PASS "+name); }
    private static string Manifest(ModuleDefinition module)
    {
        var start=module.GetType("DawnOfMan.GameBehaviour").Methods.Single(m=>m.Name=="Start");
        return start.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldstr).Select(i=>(string)i.Operand).FirstOrDefault() ?? "";
    }
    public static int Main(string[] args)
    {
        try { return Run(args); }
        catch(Exception error) { Console.Error.WriteLine(error.GetType().FullName);try { Console.Error.WriteLine(error.Message);Console.Error.WriteLine(error.StackTrace); } catch {} return 1; }
    }
    private static int Run(string[] args)
    {
        string original=args[0],bundle=args[1],root=args[2];Directory.CreateDirectory(root);
        string references=Path.GetFileName(Path.GetDirectoryName(original))=="DawnTrainer" ? Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(original)),"DawnOfMan_Data","Managed") : Path.GetDirectoryName(original);
        var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(references);resolver.AddSearchDirectory(bundle);
        // Null means unsafe to install. Otherwise list the exact disabled keys in manifest order.
        Update[] updates = {
            new Update("unrelated", "", m=>m.Assembly.Name.Version=new Version(9,8,7,6)),
            new Update("terrain-field", "terrain", m=>m.GetType("DawnOfMan.TerrainManager").Fields.Single(f=>f.Name=="mPropModelHelper").Name="mPropsAfterUpdate"),
            new Update("gather", "gather_speed", m=>m.GetType("DawnOfMan.BeingStateFishing").Methods.Single(f=>f.Name=="tick").Name="tickAfterUpdate"),
            new Update("dry", "dry_speed", m=>m.GetType("DawnOfMan.CraftQueue").Fields.Single(f=>f.Name=="mStructure").Name="mRackAfterUpdate"),
            new Update("knowledge", "knowledge", m=>m.GetType("DawnOfMan.KnowledgeManager").Methods.First(f=>f.Name=="addKnowledge").Name="addKnowledgeAfterUpdate"),
            new Update("bootstrap", null, m=>m.GetType("DawnOfMan.GameBehaviour").Methods.Single(f=>f.Name=="Update").Name="UpdateAfterChange"),
            new Update("terrain-type", "terrain", m=>m.GetType("DawnOfMan.PropModelHelper").Fields.Single(f=>f.Name=="mModels").FieldType=m.TypeSystem.Object),
            new Update("capacity", "capacity", m=>m.GetType("DawnOfMan.Slot").Methods.Single(f=>f.Name=="getParent").Name="getParentAfterUpdate"),
            new Update("weather", "weather", m=>m.GetType("DawnOfMan.SeasonManager").Methods.Single(f=>f.Name=="setWeather").Name="setWeatherAfterUpdate"),
            new Update("diagnostic", "", m=>m.GetType("DawnOfMan.GameManager").Fields.Single(f=>f.Name=="mGameState").Name="mDiagnosticStateAfterUpdate"),
            new Update("placement", "terrain.place", m=>m.GetType("DawnOfMan.TerrainManager").Methods.Single(f=>f.Name=="treeIntersection").Name="collisionAfterUpdate"),
            new Update("catalog", "spawn.animal,spawn.resource,terrain.place", m=>m.GetType("DawnOfMan.EntityTypeManager").Methods.Single(f=>f.Name=="getTypeEntities").Name="catalogAfterUpdate"),
            new Update("clock", "speed", m=>m.GetType("DawnOfMan.TimeManager").Methods.Single(f=>f.Name=="setTimeScale").Name="setSpeedAfterUpdate"),
            new Update("private-amount", "terrain", m=>m.GetType("DawnOfMan.Minable").Methods.Single(f=>f.Name=="getAmount").IsPrivate=true),
            new Update("private-field", "terrain", m=>m.GetType("DawnOfMan.DepositPrototypeParameters").Fields.Single(f=>f.Name=="Models").IsPrivate=true),
            new Update("resource", "spawn.resource", m=>m.GetType("DawnOfMan.EntityManager").Methods.Single(f=>f.Name=="createResourceOnFloor" && f.Parameters.Count==2).Name="newResource"),
            new Update("animal", "spawn.animal", m=>m.GetType("DawnOfMan.EntityManager").Methods.Single(f=>f.Name=="createEntityOnFloor" && f.HasGenericParameters && f.Parameters[0].ParameterType.Name=="EntityType").Name="newAnimal"),
            new Update("schema", null, m=>m.GetType("DawnOfMan.TerrainManager").Fields.Single(f=>f.Name=="mSaveState").Name="otherState")
        };
        foreach (Update test in updates) {
            string folder=Path.Combine(root,test.Label),managed=Path.Combine(folder,"DawnOfMan_Data","Managed");Directory.CreateDirectory(managed);
            File.WriteAllText(Path.Combine(folder,"DawnOfMan.exe"),"isolated fixture");
            foreach(string reference in Directory.GetFiles(references,"*.dll"))if(Path.GetFileName(reference)!="Assembly-CSharp.dll" && Path.GetFileName(reference)!="DawnOfManTrainer.dll")File.Copy(reference,Path.Combine(managed,Path.GetFileName(reference)));
            string path=Path.Combine(managed,"Assembly-CSharp.dll");
            using(var game=AssemblyDefinition.ReadAssembly(original,new ReaderParameters{InMemory=true,AssemblyResolver=resolver})) {test.Change(game.MainModule);game.Write(path);}
            string before=Convert.ToBase64String(File.ReadAllBytes(path));
            var old=Console.Out;var output=new StringWriter();int result;
            try {Console.SetOut(output);result=Installer.Run(new[]{folder},bundle);}finally{Console.SetOut(old);}
            if(test.Expected==null) {
                Check(result==1 && before==Convert.ToBase64String(File.ReadAllBytes(path)) && !File.Exists(Path.Combine(managed,"DawnOfManTrainer.dll")) &&
                    !File.Exists(Path.Combine(folder,"DawnTrainer","Assembly-CSharp.dll.original")),test.Label+" rejects before game writes");continue;
            }
            Check(result==0,test.Label+" accepted through structural validation: "+output);
            using(var game=AssemblyDefinition.ReadAssembly(path)) {
                string manifest=Manifest(game.MainModule);
                Check(String.Join(",",manifest.Split('\n').Select(v=>v.Split('=')[0])) == test.Expected,
                    test.Label+" disables exactly ["+test.Expected+"]: "+manifest);
                Check(Calls(game.MainModule.GetType("DawnOfMan.GameBehaviour"),"Start","Bootstrap"),test.Label+" keeps the panel bootstrap");
                TypeDefinition terrain=game.MainModule.GetType("DawnOfMan.TerrainManager");
                Check(terrain.NestedTypes.Single(t=>t.Name=="SaveState").Fields.Count(f=>f.Name=="DawnTrainerDepositsV1" &&
                    f.IsPublic && !f.IsStatic && f.FieldType.FullName=="System.String")==1,test.Label+" keeps exactly one raw save field");
                bool rebuild = !test.Expected.Split(',').Contains("terrain");
                Check(Calls(terrain,"initEnd","RestoreTerrainDeposits")==rebuild && Calls(terrain,"serialize","SaveTerrainDeposits")==rebuild &&
                    Calls(terrain,"serialize","NativeTerrainMinables")==rebuild,test.Label+" keeps all persistence hooks together");
                if (!rebuild) Check(Installer.CompatibilityWarning.Contains("无法重建") && output.ToString().Contains("请勿"),test.Label+" warns about old saves in GUI and command line");
                if (test.Expected.Contains("terrain.place")) Check(Installer.CompatibilityWarning.Contains("选址") &&
                    Installer.CompatibilityWarning.Contains("仍保留"),test.Label+" distinguishes placement-only warnings");
            }
            if(test.Label=="unrelated") {
                string backup=Path.Combine(folder,"DawnTrainer","Assembly-CSharp.dll.original");
                string previous=Convert.ToBase64String(File.ReadAllBytes(backup));
                using(var updated=AssemblyDefinition.ReadAssembly(original,new ReaderParameters{InMemory=true,AssemblyResolver=resolver})) {updated.Name.Version=new Version(9,8,7,7);updated.Write(path);}
                string latest=Convert.ToBase64String(File.ReadAllBytes(path));
                Check(Installer.Run(new[]{folder},bundle)==0,"game update can be installed over the previous trainer backup");
                Check(Convert.ToBase64String(File.ReadAllBytes(backup))==latest && Directory.GetFiles(Path.GetDirectoryName(backup),"Assembly-CSharp.dll.original.*").Any(p=>Convert.ToBase64String(File.ReadAllBytes(p))==previous),"update preserves the previous original and backs up the new game version");
                string patched=Convert.ToBase64String(File.ReadAllBytes(path));
                File.WriteAllBytes(backup,Convert.FromBase64String(previous));
                Check(Installer.Run(new[]{"--verify",folder},bundle)==1 && Installer.Run(new[]{"--uninstall",folder},bundle)==1 &&
                    Installer.Run(new[]{folder},bundle)==1 && Convert.ToBase64String(File.ReadAllBytes(path))==patched,
                    "a valid but stale original cannot pass verification, uninstall, or update");
                File.WriteAllBytes(backup,Convert.FromBase64String(latest));
                Check(Installer.Run(new[]{"--uninstall",folder},bundle)==0 && Convert.ToBase64String(File.ReadAllBytes(path))==latest,"uninstall restores the latest supported original");
                Check(Installer.Run(new[]{folder},bundle)==0,"reinstallation remains supported after a game update");
                using(var updated=AssemblyDefinition.ReadAssembly(original,new ReaderParameters{InMemory=true,AssemblyResolver=resolver})) {updated.Name.Version=new Version(9,8,7,8);updated.Write(path);}
                string newest=Convert.ToBase64String(File.ReadAllBytes(path));
                Check(Installer.Run(new[]{"--uninstall",folder},bundle)==0 && Convert.ToBase64String(File.ReadAllBytes(path))==newest,"uninstall never downgrades an unpatched update to an older backup");
            }
        }
        Console.WriteLine(checks+" forward compatibility checks passed; only disposable assembly copies were changed");return 0;
    }
}
