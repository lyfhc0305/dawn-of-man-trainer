using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
internal static class ForwardCompatibilityChecks
{
    private static int checks;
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
        string[] labels={"unrelated update","terrain field","gathering method","drying field","knowledge method","critical bootstrap","terrain field type","capacity API","weather setter","diagnostic-only field"};
        Action<ModuleDefinition>[] mutations={
            m=>m.Assembly.Name.Version=new Version(9,8,7,6),
            m=>m.GetType("DawnOfMan.TerrainManager").Fields.Single(f=>f.Name=="mPropModelHelper").Name="mPropsAfterUpdate",
            m=>m.GetType("DawnOfMan.BeingStateFishing").Methods.Single(f=>f.Name=="tick").Name="tickAfterUpdate",
            m=>m.GetType("DawnOfMan.CraftQueue").Fields.Single(f=>f.Name=="mStructure").Name="mRackAfterUpdate",
            m=>m.GetType("DawnOfMan.KnowledgeManager").Methods.First(f=>f.Name=="addKnowledge").Name="addKnowledgeAfterUpdate",
            m=>m.GetType("DawnOfMan.GameBehaviour").Methods.Single(f=>f.Name=="Update").Name="UpdateAfterChange",
            m=>m.GetType("DawnOfMan.PropModelHelper").Fields.Single(f=>f.Name=="mModels").FieldType=m.TypeSystem.Object,
            m=>m.GetType("DawnOfMan.Slot").Methods.Single(f=>f.Name=="getParent").Name="getParentAfterUpdate",
            m=>m.GetType("DawnOfMan.SeasonManager").Methods.Single(f=>f.Name=="setWeather").Name="setWeatherAfterUpdate",
            m=>m.GetType("DawnOfMan.GameManager").Fields.Single(f=>f.Name=="mGameState").Name="mDiagnosticStateAfterUpdate"
        };
        string[] keys={"","terrain","gather_speed","dry_speed","knowledge","","terrain","capacity","weather",""};
        for(int i=0;i<labels.Length;i++) {
            string folder=Path.Combine(root,"case-"+i),managed=Path.Combine(folder,"DawnOfMan_Data","Managed");Directory.CreateDirectory(managed);
            File.WriteAllText(Path.Combine(folder,"DawnOfMan.exe"),"isolated fixture");
            foreach(string reference in Directory.GetFiles(references,"*.dll"))if(Path.GetFileName(reference)!="Assembly-CSharp.dll" && Path.GetFileName(reference)!="DawnOfManTrainer.dll")File.Copy(reference,Path.Combine(managed,Path.GetFileName(reference)));
            string path=Path.Combine(managed,"Assembly-CSharp.dll");
            using(var game=AssemblyDefinition.ReadAssembly(original,new ReaderParameters{InMemory=true,AssemblyResolver=resolver})) {mutations[i](game.MainModule);game.Write(path);}
            string before=Convert.ToBase64String(File.ReadAllBytes(path));
            var old=Console.Out;var output=new StringWriter();int result;
            try {Console.SetOut(output);result=Installer.Run(new[]{folder},bundle);}finally{Console.SetOut(old);}
            if(i==5) {Check(result==1 && before==Convert.ToBase64String(File.ReadAllBytes(path)),"changed shared bootstrap rejects before game writes");continue;}
            Check(result==0,labels[i]+" accepted through structural validation: "+output);
            using(var game=AssemblyDefinition.ReadAssembly(path)) {
                string manifest=Manifest(game.MainModule);
                if(keys[i].Length==0)Check(manifest=="",labels[i]+" retains all features");
                else {Check(manifest.StartsWith(keys[i]+"=") && manifest.Split('\n').Length==1,labels[i]+" disables only its own feature: "+manifest);}
                Check(game.MainModule.GetType("DawnOfMan.GameBehaviour").Methods.Single(m=>m.Name=="Start").Body.Instructions.Any(v=>v.Operand is MethodReference && ((MethodReference)v.Operand).Name=="Bootstrap"),labels[i]+" keeps the panel bootstrap");
                bool terrain=game.MainModule.GetType("DawnOfMan.TerrainManager").NestedTypes.Single(t=>t.Name=="SaveState").Fields.Any(f=>f.Name=="DawnTrainerDepositsV1");
                Check(terrain==(i!=1 && i!=6),labels[i]+" commits or discards the complete terrain hook group");
            }
            if(i==0) {
                string backup=Path.Combine(folder,"DawnTrainer","Assembly-CSharp.dll.original");
                string previous=Convert.ToBase64String(File.ReadAllBytes(backup));
                using(var updated=AssemblyDefinition.ReadAssembly(original,new ReaderParameters{InMemory=true,AssemblyResolver=resolver})) {updated.Name.Version=new Version(9,8,7,7);updated.Write(path);}
                string latest=Convert.ToBase64String(File.ReadAllBytes(path));
                Check(Installer.Run(new[]{folder},bundle)==0,"game update can be installed over the previous trainer backup");
                Check(Convert.ToBase64String(File.ReadAllBytes(backup))==latest && Directory.GetFiles(Path.GetDirectoryName(backup),"Assembly-CSharp.dll.original.*").Any(p=>Convert.ToBase64String(File.ReadAllBytes(p))==previous),"update preserves the previous original and backs up the new game version");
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
