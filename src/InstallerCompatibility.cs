using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class Installer
{
    private static readonly Dictionary<string,string> compatibilityIssues = new Dictionary<string,string>();
    internal static string CompatibilityWarning
    {
        get
        {
            if (compatibilityIssues.ContainsKey("terrain"))
                return SetupText.Pick("新增矿点记录会保留，但无法重建矿点。请勿加载并覆盖含新增矿点的存档。", "Deposit records retained but deposits cannot be rebuilt. Do not overwrite saves with added deposits.");
            if (compatibilityIssues.ContainsKey("terrain.place"))
                return SetupText.Pick("暂时无法选址和添加新矿点，已有新增矿点的保存和重建功能仍保留。详情请查看日志。", "Cannot add deposits. Existing deposits can still be saved and restored. See log.");
            return compatibilityIssues.Count == 0 ? null : SetupText.Pick("部分功能暂不可用。请查看日志中的功能名称及原因。", "Some features unavailable. See log for details.");
        }
    }
#if !WORKSHOP
    private static bool StructuralOriginal(string path)
    {
        try
        {
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path))
            {
                ModuleDefinition m = assembly.MainModule;
                return assembly.Name.Name == "Assembly-CSharp" && m.GetType("DawnOfMan.GameBehaviour") != null &&
                    m.GetType("DawnOfMan.EntityManager") != null && m.GetType("DawnOfMan.TerrainManager") != null &&
                    !m.AssemblyReferences.Any(a => a.Name == "DawnOfManTrainer");
            }
        }
        catch { return false; }
    }
    private static bool OriginalFile(string path, string hash)
    { return hash != "-" && (IsOriginal(hash) || StructuralOriginal(path)); }
#endif

    private static void OptionalPatch(ModuleDefinition module, ModuleDefinition mod, string key, Action<ModuleDefinition,ModuleDefinition> patch)
    {
        // Preflight the whole feature on a separate module. A failed feature must
        // never leave half of its instructions or save fields in the real image.
        try
        {
            using (MemoryStream bytes = new MemoryStream())
            {
                module.Write(bytes); bytes.Position = 0;
                using (ModuleDefinition candidate = ModuleDefinition.ReadModule(bytes, new ReaderParameters { InMemory=true, AssemblyResolver=module.AssemblyResolver }))
                { patch(candidate, mod); ExpandPatchedBranches(candidate); using (MemoryStream verified = new MemoryStream()) candidate.Write(verified); }
            }
        }
        catch (Exception error) {
            if (error.GetBaseException().Message.StartsWith(SetupText.Pick("功能库缺少", "Missing trainer"),StringComparison.Ordinal)) throw;
            compatibilityIssues[key] = error.GetBaseException().Message.Replace(SetupText.Pick("，未修改任何游戏文件。", ". Game files unchanged."),"");
            return;
        }
        // Any unexpected failure during the actual edit must abort the whole
        // in-memory build, never publish a partially applied hook group.
        patch(module, mod);
    }

    private static IEnumerable<TypeDefinition> CompatibilityTypes(TypeDefinition type)
    { yield return type; foreach (TypeDefinition nested in type.NestedTypes) foreach (TypeDefinition item in CompatibilityTypes(nested)) yield return item; }

    private static string BoundType(TypeReference type, TypeReference owner, MethodReference call)
    {
        GenericParameter parameter = type as GenericParameter;
        if (parameter != null) {
            GenericInstanceType bound = owner as GenericInstanceType; GenericInstanceMethod method = call as GenericInstanceMethod;
            if (parameter.Type == GenericParameterType.Type && bound != null && parameter.Position < bound.GenericArguments.Count) return BoundType(bound.GenericArguments[parameter.Position],null,null);
            if (parameter.Type == GenericParameterType.Method && method != null && parameter.Position < method.GenericArguments.Count) return BoundType(method.GenericArguments[parameter.Position],null,null);
            return (parameter.Type == GenericParameterType.Type ? "!" : "!!") + parameter.Position;
        }
        GenericInstanceType generic = type as GenericInstanceType;
        if (generic != null) return generic.ElementType.FullName + "<" + String.Join(",",generic.GenericArguments.Select(a => BoundType(a,owner,call))) + ">";
        TypeSpecification specification = type as TypeSpecification;
        if (specification != null) return specification.GetType().Name + "(" + BoundType(specification.ElementType,owner,call) + ")";
        return type.FullName;
    }

    private static bool PublicType(TypeDefinition type)
    {
        return type != null && (type.IsNested ? type.IsNestedPublic && PublicType(type.DeclaringType) : type.IsPublic);
    }

    private static void ValidateMembers(ModuleDefinition game, ModuleDefinition mod, params string[] entryPoints)
    {
        TypeDefinition trainer = mod.GetType("DawnTrainer.Trainer");
        var own = mod.Types.SelectMany(CompatibilityTypes).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var pending = new Stack<MethodDefinition>(trainer.Methods.Where(m => entryPoints.Contains(m.Name)));
        var visited = new HashSet<string>();
        while (pending.Count > 0)
        {
            MethodDefinition method = pending.Pop(); if (!method.HasBody || !visited.Add(method.FullName)) continue;
            foreach (Instruction instruction in method.Body.Instructions)
            {
                MemberReference member = instruction.Operand as MemberReference; if (member == null) continue;
                MethodReference call = member as MethodReference;
                MethodDefinition local;
                if (call != null && own.TryGetValue(call.GetElementMethod().FullName, out local)) { pending.Push(local); continue; }
                TypeReference owner = member as TypeReference ?? member.DeclaringType;
                if (owner == null || owner.Scope.Name != game.Assembly.Name.Name) continue;
                TypeDefinition type = game.GetType(owner.GetElementType().FullName);
                if (!PublicType(type)) throw new InvalidOperationException(SetupText.Pick("类型已改变或无法访问：", "Type changed or inaccessible: ") + owner.FullName);
                if (call != null && !type.Methods.Any(m => m.IsPublic && m.Name == call.Name && m.HasThis == call.HasThis &&
                    m.GenericParameters.Count == call.GetElementMethod().GenericParameters.Count &&
                    BoundType(m.ReturnType,owner,call) == BoundType(call.ReturnType,owner,call) &&
                    m.Parameters.Select(p => BoundType(p.ParameterType,owner,call)).SequenceEqual(call.Parameters.Select(p => BoundType(p.ParameterType,owner,call)))))
                    throw new InvalidOperationException(SetupText.Pick("接口已改变：", "API changed: ") + call.DeclaringType.Name + "." + call.Name);
                FieldReference field = member as FieldReference;
                bool staticField = instruction.OpCode == OpCodes.Ldsfld || instruction.OpCode == OpCodes.Ldsflda || instruction.OpCode == OpCodes.Stsfld;
                bool write = instruction.OpCode == OpCodes.Stfld || instruction.OpCode == OpCodes.Stsfld;
                if (field != null && !type.Fields.Any(f => f.IsPublic && f.Name == field.Name && !f.IsLiteral &&
                    (instruction.OpCode == OpCodes.Ldtoken || f.IsStatic == staticField) && (!write || !f.IsInitOnly) &&
                    BoundType(f.FieldType,owner,null) == BoundType(field.FieldType,owner,null)))
                    throw new InvalidOperationException(SetupText.Pick("字段已改变：", "Field changed: ") + field.DeclaringType.Name + "." + field.Name);
            }
        }
    }

    private static void Patch(ModuleDefinition module, ModuleDefinition mod)
    {
        if(mod.GetType("DawnTrainer.Trainer").Methods.Any(m=>m.Name=="Ready")) {
            CheckedField(module,"DawnOfMan.GameManager","mReady","System.Boolean");
            ValidateMembers(module,mod,"Ready","WorldReady");
        }
        PatchCore(module, mod);
        PreserveTerrainField(module);
        OptionalPatch(module, mod, "locks", delegate(ModuleDefinition game, ModuleDefinition library) { ValidateMembers(game,library,"RefreshLocks"); StatHooks(game,library); });
        OptionalPatch(module, mod, "capacity", delegate(ModuleDefinition game, ModuleDefinition library) { ValidateMembers(game,library,"PrepareSlot","ResourceCarrySlots","ResourceCarrySpace"); CapacityHooks(game,library); });
        OptionalPatch(module, mod, "build_speed", delegate(ModuleDefinition game, ModuleDefinition library) { ValidateMembers(game,library,"ScaleBuildWork"); BuildSpeedHooks(game,library); });
        foreach (string group in new[] { "build_speed_extra", "craft_speed", "gather_speed", "farm_speed", "dry_speed" })
        {
            string key = group;
            OptionalPatch(module, mod, key, delegate(ModuleDefinition game, ModuleDefinition library) { ValidateMembers(game,library,key=="dry_speed" ? "ScaleDryWork" : "ScaleWork"); WorkGroupHooks(game, library, key); });
        }
        OptionalPatch(module, mod, "terrain", delegate(ModuleDefinition game, ModuleDefinition library) {
            ValidateMembers(game, library, "RestoreTerrainDeposits", "SaveTerrainDeposits", "NativeTerrainMinables");
            if (library.GetType("DawnTrainer.Trainer").Methods.Any(m => m.Name == "AddTerrainDeposit")) {
                string[][] fields = {new[] {"DawnOfMan.TerrainManager","mPropModelHelper","DawnOfMan.PropModelHelper"},new[] {"DawnOfMan.Minable","mSaveState","DawnOfMan.Minable/SaveState"},
                    new[] {"DawnOfMan.PropModelHelper","mModels","System.Collections.Generic.List`1<UnityEngine.GameObject>"},new[] {"DawnOfMan.PropModelHelper","mVariations","System.Collections.Generic.List`1<DawnOfMan.ModelVariations>"},new[] {"DawnOfMan.PropModelHelper","mExtraMaterials","MadrugaShared.ObjectList`1<UnityEngine.Material>"},
                    new[] {"MadrugaShared.ObjectList`1","mList","System.Collections.Generic.List`1<T>"}};
                foreach (string[] field in fields) CheckedField(game,field[0],field[1],field[2]);
                CheckedMethod(game,"DawnOfMan.PropModelHelper","addModel","UnityEngine.GameObject","DawnOfMan.ModelVariations","System.String");
                CheckedMethod(game,"DawnOfMan.PropModelHelper","createDepositDecal","UnityEngine.GameObject","DawnOfMan.DepositPrototypeParameters","UnityEngine.GameObject","MadrugaShared.Vector3c","MadrugaShared.Vector3c");
                CheckedMethod(game,"DawnOfMan.PropModelHelper","getModifiedMinables","System.Collections.Generic.List`1<DawnOfMan.Minable>");
                TypeDefinition saved=game.GetType("DawnOfMan.Minable").NestedTypes.Single(t=>t.Name=="SaveState");
                foreach(string[] field in new[]{new[]{"Index","System.Int32"},new[]{"Amount","System.Int32"},new[]{"State","DawnOfMan.MinableState"}})
                    if(!saved.Fields.Any(f=>f.Name==field[0] && f.IsPublic && !f.IsStatic && f.FieldType.FullName==field[1]))throw new InvalidOperationException(SetupText.Pick("矿点存档接口已改变：", "Deposit save API changed: ")+field[0]);
            }
            TerrainHooks(game, library);
        });
        // Placement and its UI need the catalog, camera and collision APIs.
        // A change to any of those must leave the saved deposits functional.
        if (!compatibilityIssues.ContainsKey("terrain"))
        {
            try { ValidateMembers(module, mod, "AddTerrainDeposit", "TickTerrainPlacement", "UpdateTerrainModel"); }
            catch (Exception error) { compatibilityIssues["terrain.place"] = error.GetBaseException().Message; }
        }
        string[][] actions = {
            new[] { "complete", "CompleteSelected" }, new[] { "kill", "KillSelected" },
            new[] { "spawn.resource", "LoadResourceCatalog", "CreateUiItem", "QueueResource", "SpawnResource", "ProcessSpawnBatch" },
            new[] { "spawn.animal", "LoadAnimalCatalog", "CreateUiItem", "QueueAnimal", "SpawnAnimal", "ProcessSpawnBatch" },
            new[] { "speed", "SetSpeed", "TogglePause", "SyncOverlayPause", "UpdateSpeedRead", "InitializeWorldSpeed", "ResetWorldSpeed" }, new[] { "rescue.health", "RescueSelected" }, new[] { "rescue.all", "RescueSelected" },
            new[] { "repair.building", "RepairSelected" }, new[] { "tame", "TameSelected" },
            new[] { "supply.building", "SupplyBuildings" }, new[] { "repair.resource", "RepairSelected" },
            new[] { "invite.migrant", "Invite" }, new[] { "invite.trader", "Invite" }, new[] { "weather", "UpdateWeatherRead", "ChangeWeather" }, new[] { "knowledge", "AddKnowledge", "UpdateKnowledgeRead" }
        };
        foreach (string[] action in actions)
        {
            try { ValidateMembers(module, mod, action.Skip(1).ToArray()); }
            catch (Exception error) { compatibilityIssues[CompatibilityKey(action[0])] = error.GetBaseException().Message; }
        }
        if (compatibilityIssues.ContainsKey("build_speed_extra")) compatibilityIssues["build_speed"] = compatibilityIssues["build_speed_extra"];
        MethodDefinition configure = mod.GetType("DawnTrainer.Trainer").Methods.SingleOrDefault(m => m.Name == "ConfigureCompatibility");
        if (configure != null)
        {
            string manifest = String.Join("\n", compatibilityIssues.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value.Replace('\n',' ').Replace('\r',' ')));
            MethodDefinition start = Method(module, "DawnOfMan.GameBehaviour", "Start");
            ILProcessor il = start.Body.GetILProcessor(); Instruction first = start.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Ldstr, manifest)); il.InsertBefore(first, il.Create(OpCodes.Call, module.ImportReference(configure)));
        }
        foreach (var issue in compatibilityIssues) Console.WriteLine(SetupText.Pick("该项暂不可用 [", "Unavailable [") + issue.Key + SetupText.Pick("]：", "]: ") + issue.Value);
        if (CompatibilityWarning != null) Console.WriteLine(SetupText.Pick("兼容性提示：", "Compatibility warning: ") + CompatibilityWarning);
    }
    private static string CompatibilityKey(string action)
    { return action.StartsWith("rescue.") ? "rescue" : action.StartsWith("repair.") ? "repair" : action.StartsWith("invite.") ? "visitors" : action; }
}
