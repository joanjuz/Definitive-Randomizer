using System.IO;
using System.Security.Cryptography;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures.PersonalInfo;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

public sealed partial class GameProjectSession
{
    private readonly Guid _batchOwner = Guid.NewGuid();
    private static readonly object RandomGate = new();
    public bool TrappingAbilitiesBanned { get; private set; }
    public bool SupportsHms => _config.Generation == 6;
    public bool SupportsSpecialTutors => _config.ORAS || _config.USUM;

    public BatchPreview PreviewPersonal(BatchAction action, BatchSettings s, IReadOnlyList<int> scope) => PreviewPersonal(action, s, scope, null);
    /// <summary>
    /// <paramref name="rng"/> is the <c>dr-seed-1</c> operation of «Randomizar Pokémon» started in the editor: its 32-bit seed
    /// replaces <see cref="BatchSettings.Seed"/> and the engine is built and run inside its scope. Null keeps the legacy
    /// <see cref="BatchSettings.Seed"/> (any <see cref="int"/>, replays included) on the shared global generator, as before.
    /// </summary>
    internal BatchPreview PreviewPersonal(BatchAction action, BatchSettings s, IReadOnlyList<int> scope, RngContext? rng)
    {
        if (rng is not null && action != BatchAction.PersonalRandomize) rng = null;
        if (rng is not null) s = s with { Seed = rng.Seed32 };
        BatchAlgorithms.Validate(s);
        if (action is not (BatchAction.PersonalRandomize or BatchAction.PersonalModify or BatchAction.BanTrappingAbilities))
            throw new ArgumentException("Acción de Pokémon no reconocida.");
        int[] ids = scope.Distinct().Order().ToArray();
        if (ids.Length == 0 || ids.Any(i => i < 1 || i >= EntryCount))
            throw new ArgumentException("El alcance no contiene entradas válidas.");
        byte[][] files = new GARC.MemGARC(GarcTransaction.ReadUnchanged(_personalPath, _diskFingerprint)).Files;
        // Reject inconsistent or partial tables before letting Core see their records.
        int size = _config.XY ? PersonalInfoXY.SIZE : _config.ORAS ? PersonalInfoORAS.SIZE : PersonalInfoSM.SIZE;
        if (files.Length != EntryCount + 1 || files.Take(files.Length - 1).Any(f => f.Length != size) ||
            !files.Take(files.Length - 1).SelectMany(f => f).SequenceEqual(files[^1]))
            throw new InvalidDataException("La tabla Personal está incompleta o no coincide con su tabla maestra.");
        var table = new PersonalTable((byte[])files[^1].Clone(), _config.Version).Table;
        var changes = new List<BatchChange>();
        int[] specialCounts = _config.ORAS ? [15, 17, 16, 15]
            : _config.USUM ? [BeachTutorMoveIds.Count > 0 ? Math.Min(80, BeachTutorMoveIds.Count) : 67] : [];
        if (!SupportsHms && (s.Hms || s.FullHms) || !SupportsSpecialTutors && (s.SpecialTutors || s.FullSpecialTutors) ||
            Generation != 7 && s.SetCall)
            throw new ArgumentException("Las opciones seleccionadas no corresponden a este juego.");
        var dependencies = new List<(string Path, byte[] Fingerprint)>();
        var statRows = Array.Empty<PokemonStatTemplates.PokemonStatPatchRow>();
        string? statPath = null; byte[]? statBytes = null;
        if (s.PersonalTemplate)
        {
            if (action != BatchAction.PersonalModify || Generation is not (6 or 7))
                throw new ArgumentException("El template de estadísticas corresponde a Modificar Pokémon.");
            string path = Path.GetFullPath(s.TemplatePath ?? OptionalTemplates.LegacyStatsTemplate(Generation));
            statPath = path; statBytes = File.ReadAllBytes(path);
            dependencies.Add((path, SHA256.HashData(statBytes)));
            string[] names = Enumerable.Range(0, EntryCount).Select(id => Entries.FirstOrDefault(e => e.Index == id)?.Name ?? "—").ToArray();
            statRows = PokemonStatTemplates.Load(path, names);
            if (statRows.Length == 0 || !statRows.Any(r => ids.Contains(r.Entry)))
                throw new InvalidDataException("No hay entradas del template en el alcance elegido.");
            // Validate all rows before building any per-entry changes.
            foreach (var row in statRows) PokemonStatTemplates.Apply(row, new PersonalTable((byte[])files[row.Entry].Clone(), _config.Version).Table[0]);
        }
        // The evolutions on disk now, randomized or edited included.
        bool follow = action == BatchAction.PersonalRandomize && s.FollowEvolutions && (s.Types || s.Abilities);
        var evolutions = follow ? SessionInputs.Prepare(_config, true, "evolution") : null;
        // The generator first, then RandomGate: the same order as every other path that takes both. A dr-seed-1 operation runs in
        // its scope; the legacy path holds the generator exclusively, so no scope of another thread can be reseeded meanwhile,
        // and keeps its seed and its shared flow.
        using IDisposable generator = rng is null ? RngScope.Exclusive() : rng.Scope();
        lock (RandomGate)
        {
            // Core captures Util.Rand in its constructor, so reseed (or open the scope) BEFORE constructing it.
            if (rng is null) Util.ReseedRand(s.Seed);
            var randomizer = new PersonalRandomizer(table, _config)
            {
                TypeCount = Types.Count, ModifyStats = s.Stats, ShuffleStats = s.Shuffle,
                StatsToRandomize = (bool[])s.StatSlots.Clone(), StatDeviation = s.Deviation,
                ModifyTypes = s.Types, SameTypeChance = s.SingleTypeChance,
                ModifyAbilities = s.Abilities, AllowWonderGuard = s.WonderGuard,
                BanTrappingAbilities = s.BanTraps || TrappingAbilitiesBanned,
                ModifyHeldItems = s.Items, ModifyCatchRate = s.Catch,
                ModifyEggGroup = s.Eggs, SameEggGroupChance = s.SameEggChance,
                ModifyLearnsetTM = s.Tms, ModifyLearnsetHM = SupportsHms && s.Hms,
                ModifyLearnsetTypeTutors = s.TypeTutors,
                ModifyLearnsetMoveTutors = SupportsSpecialTutors && s.SpecialTutors,
            };
            if (action == BatchAction.PersonalRandomize)
                foreach (int id in ids) randomizer.Randomize(table[id], id);
            if (follow)
            {
                var chosen = ids.ToHashSet();
                foreach (var (parent, child) in EvolutionInheritance.Order(GameTmCompatibilityService.EvolutionEdges(table, _config.Evolutions, _config.MaxSpeciesID)))
                {
                    if (!chosen.Contains(child)) continue;
                    if (s.Types) table[child].Types = (int[])table[parent].Types.Clone();
                    if (s.Abilities) table[child].Abilities = (int[])table[parent].Abilities.Clone();
                }
            }
            foreach (int id in ids)
            {
                var before = new PersonalTable((byte[])files[id].Clone(), _config.Version).Table[0];
                var after = table[id];
                if (action == BatchAction.PersonalModify)
                    BatchAlgorithms.ModifyPersonal(after, s, Generation, _config.XY ? 5 : 7, specialCounts);
                foreach (var row in statRows.Where(r => r.Entry == id)) PokemonStatTemplates.Apply(row, after);
                if (action == BatchAction.BanTrappingAbilities || s.BanTraps || TrappingAbilitiesBanned)
                    BatchAlgorithms.BanTraps(after, id, GameLimits.Original(_config.Version).Ability);
                files[id] = (byte[])after.Write().Clone();
                string name = Entries.FirstOrDefault(e => e.Index == id)?.Name ?? $"Entrada {id}";
                changes.AddRange(BatchDifferences.Personal(id, name, before, after, Types, AbilityNames, ItemNames, Generation));
            }
        }
        GarcTransaction.RebuildPersonalMaster(files);
        return new BatchPreview(_batchOwner, _diskFingerprint, files,
            action == BatchAction.PersonalRandomize ? "Randomizar Pokémon" :
            action == BatchAction.PersonalModify ? "Modificar Pokémon" : "Excluir Shadow Tag y Arena Trap",
            s.Seed, ids.Length, changes, s.BanTraps || action == BatchAction.BanTrappingAbilities, dependencies: dependencies,
            parameters:Parameters(action,s,ids,dependencies,statPath,statBytes,statRows)){Capture=evolutions is null?Capture(action,s,ids,dependencies,statPath,statBytes,rng):evolutions.Credit(Capture(action,s,ids,dependencies,statPath,statBytes,rng))};
    }
    /// <summary>Only the settings this action read, with the session rules that overrode them.</summary>
    private CapturedOperation Capture(BatchAction action,BatchSettings s,int[] ids,List<(string Path,byte[] Fingerprint)> dependencies,string? statPath,byte[]? statBytes,RngContext? rng)
    {
        var config=new System.Text.Json.Nodes.JsonObject{["Action"]=action.ToString(),["Scope"]=HistoryCapture.Scope(ids,Entries.Count)};
        var all=System.Text.Json.JsonSerializer.SerializeToNode(s)!.AsObject();
        string[] used=action switch
        {
            BatchAction.PersonalRandomize=>["Stats","Shuffle","StatSlots","Deviation","Types","SingleTypeChance","Abilities","WonderGuard","Items","Catch","Eggs","SameEggChance","Tms","Hms","TypeTutors","SpecialTutors"],
            BatchAction.PersonalModify=>["PersonalTemplate","RemoveEvs","SlowGrowth","ScaleExperience","ExperiencePercent","ClearCompatibility","FullTms","FullHms","FullTypeTutors","FullSpecialTutors","QuickHatch","SetCatch","CatchValue","SetCall","CallValue"],
            _=>[]
        };
        foreach(string key in used)config[key]=all[key]?.DeepClone();
        if(action==BatchAction.PersonalRandomize&&s.FollowEvolutions&&(s.Types||s.Abilities))config["FollowEvolutions"]=true;
        if(action==BatchAction.PersonalRandomize){config["Hms"]=SupportsHms&&s.Hms;config["SpecialTutors"]=SupportsSpecialTutors&&s.SpecialTutors;}
        if(action!=BatchAction.BanTrappingAbilities)config["BanTraps"]=s.BanTraps||TrappingAbilitiesBanned;
        var embedded=new List<byte[]>();
        if(statPath is not null&&statBytes is not null)
        {config["Template"]=new System.Text.Json.Nodes.JsonObject{["FileName"]=Path.GetFileName(statPath),["Sha256"]=ProjectHistory.Hash(statBytes)};embedded.Add(statBytes);}
        var reads=dependencies.Concat(HistoryCapture.Code(_config)).ToList();
        return action switch
        {
            BatchAction.PersonalRandomize=>new("personal.randomize",config){Rng=rng??RngContext.Legacy(s.Seed,RngContext.GlobalUtilRand),Potential="seeded",Reason=rng is null?HistoryCapture.SharedGenerator:HistoryCapture.SessionTables,Reads=reads},
            BatchAction.PersonalModify=>new("personal.modify",config){Potential="exact",Reads=reads,Embedded=embedded},
            _=>new("personal.ban-traps",config){Potential="exact",Reads=reads}
        };
    }
    private Dictionary<string,string> Parameters(BatchAction action,BatchSettings s,int[] ids,List<(string Path,byte[] Fingerprint)> dependencies,string? statPath,byte[]? statBytes,PokemonStatTemplates.PokemonStatPatchRow[] statRows)
    {
        var parameters=ProjectHistory.Settings(s,ids,dependencies,Entries.Count);
        // «Excluir Shadow Tag y Arena Trap» is the recipe action of the original engine.
        if(action==BatchAction.BanTrappingAbilities)parameters["ActionId"]="personal.ban-trapping-abilities";
        // The stats CSV travels with the history entry: recipes and profiles never need the original file.
        if(statPath is not null&&statBytes is not null&&s.TemplatePath is not null)
            TemplateApplicationHistory.Record(parameters,TemplateApplicationHistory.Stats,statPath,statBytes,statRows);
        return parameters;
    }

    public void ApplyPersonalPreview(BatchPreview preview)
    {
        if (preview.Owner != _batchOwner || !preview.Fingerprint.AsSpan().SequenceEqual(_diskFingerprint))
            throw new InvalidOperationException("La vista previa pertenece a otra sesión o quedó desactualizada.");
        foreach (var dependency in preview.Dependencies) GarcTransaction.ReadUnchanged(dependency.Path, dependency.Fingerprint);
        _diskFingerprint = History.CommitGarc(_personalPath, _config.GetGARCReference("personal"),
            preview.Fingerprint, preview.CopyRecords(),"Pokémon",preview.Action,preview.Changes,preview.Parameters,capture:preview.Capture);
        _config.InitializePersonal();
        if (preview.BanTraps) TrappingAbilitiesBanned = true;
    }
}
