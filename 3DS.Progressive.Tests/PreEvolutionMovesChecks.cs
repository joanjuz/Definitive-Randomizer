using System.IO;
using pk3DS.Core.BDSP;
using pk3DS.Core.Modding.Research;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.Switch;

/// <summary>«Recordar movimientos de las preevoluciones»: the shared rule with made-up lists, and every engine on a real game (read only).</summary>
internal static class PreEvolutionMovesChecks
{
    internal static void Run(Action<bool,string> check)
    {
        static IReadOnlyList<(int,int)> L(params (int,int)[] m)=>m;
        var lists=new Dictionary<int,IReadOnlyList<(int,int)>>{[1]=L((10,1),(11,5),(12,20)),[2]=L((30,0),(10,1),(20,1),(21,30)),[3]=L((10,1),(40,50)),[4]=L(),[5]=L((50,1))};
        (int,int)[] edges=[(1,2),(2,3),(1,4)];
        Dictionary<int,IReadOnlyList<(int,int)>> With(IReadOnlyDictionary<int,PreEvolutionLearnset> m)=>lists.ToDictionary(p=>p.Key,p=>m.TryGetValue(p.Key,out var x)?x.Moves:p.Value);
        // Where the reminder cannot be changed: plain rows at level 1.
        var made=PreEvolutionMoves.Build(lists,edges,25,marked:false);
        check(made.Keys.Order().SequenceEqual([2,3])&&made.Values.All(v=>v.Changed),"PreEvolutions_OnlyEvolvedPokemonWithAListChange");
        check(made[2].Moves.SequenceEqual(L((30,0),(11,1),(12,1),(10,1),(20,1),(21,30)))&&made[2].Added==2,"PreEvolutions_Plain_GoAfterTheEvolutionMovesAndBeforeTheOwnOnes");
        check(made[3].Moves.Select(m=>m.Item1).ToHashSet().SetEquals([10,40,30,20,21,11,12])&&made[3].Moves.Select(m=>m.Item1).Distinct().Count()==made[3].Moves.Count&&made[3].Moves.TakeLast(2).SequenceEqual(lists[3]),"PreEvolutions_Plain_TheWholeChainWithoutRepeats");
        check(PreEvolutionMoves.Build(With(made),edges,25,marked:false).Values.All(v=>v.Added==0&&!v.Changed),"PreEvolutions_Plain_ASecondRunAddsNothing");
        var tight=PreEvolutionMoves.Build(lists,[(1,2),(2,3)],4)[3];
        check(tight.Moves.Count==4&&tight.LeftOut==3&&tight.Moves.Select(m=>m.Item1).ToHashSet().SetEquals([10,40,21,20]),"PreEvolutions_WithoutRoomTheNearestAndLatestStay");
        var loop=PreEvolutionMoves.Build(lists,[(1,2),(2,3),(3,1),(5,5)],25);
        check(loop.Count==3&&loop[1].Moves.Select(m=>m.Item1).Contains(40),"PreEvolutions_ACycleOfRandomEvolutionsEnds");
        var full=PreEvolutionMoves.Build(lists,[(1,3)],2);check(full[3].Added==0&&!full[3].Changed&&full[3].LeftOut==2&&full[3].Moves.SequenceEqual(lists[3]),"PreEvolutions_AFullListStaysAsItIs");
        // Only for the reminder: the own list as it was and the others at the end.
        var start=PreEvolutionMoves.Build(lists,edges,25);var kept=PreEvolutionMoves.Build(lists,edges,25,true);
        check(start[2].Moves.SequenceEqual(L((30,0),(10,1),(20,1),(21,30),(11,0x102),(12,0x102))),"PreEvolutions_FromTheStart");
        check(kept[2].Moves.SequenceEqual(L((30,0),(10,1),(20,1),(21,30),(11,0x105),(12,0x114)))&&kept[3].Moves.SequenceEqual(L((10,1),(40,50),(30,0x102),(20,0x102),(11,0x105),(12,0x114),(21,0x11E))),"PreEvolutions_WithTheirLevels");
        check(PreEvolutionMoves.Build(lists,edges,25,true,true)[3].Moves.SequenceEqual(L((10,1),(40,50),(30,101),(20,101),(11,102),(12,105),(21,108))),"PreEvolutions_Gen4KeepsAQuarterOfTheLevel");
        // They are told apart: again, with the other option or after the own moves or the evolutions change, nothing is left over.
        check(PreEvolutionMoves.Build(With(kept),edges,25,true).Values.All(v=>!v.Changed)&&PreEvolutionMoves.Build(With(start),edges,25).Values.All(v=>!v.Changed),"PreEvolutions_ASecondRunChangesNothing");
        check(PreEvolutionMoves.Build(With(start),edges,25,true).All(p=>p.Value.Changed&&p.Value.Moves.SequenceEqual(kept[p.Key].Moves))&&PreEvolutionMoves.Build(With(kept),edges,25).All(p=>p.Value.Moves.SequenceEqual(start[p.Key].Moves)),"PreEvolutions_TheOptionCanChange");
        check(PreEvolutionMoves.Build(With(kept),[(5,2)],25,true) is var moved&&moved[2].Moves.SequenceEqual(L((30,0),(10,1),(20,1),(21,30),(50,0x102)))&&moved[3].Changed&&moved[3].Moves.SequenceEqual(lists[3]),"PreEvolutions_TheOnesOfOldEvolutionsGoAway");
        check(PreEvolutionMoves.KeepsLevels(lists.Values) is null&&PreEvolutionMoves.KeepsLevels(With(start).Values)==false&&PreEvolutionMoves.KeepsLevels(With(kept).Values)==true&&PreEvolutionMoves.KeepsLevels(With(PreEvolutionMoves.Build(lists,edges,25,false,true)).Values,true)==false,"PreEvolutions_TheListsTellTheOption");
        check(Enumerable.Range(1,100).All(l=>ReminderLevels.Decode(ReminderLevels.Encode(l,false),false)==Math.Max(2,l)&&ReminderLevels.Decode(ReminderLevels.Encode(l,true),true) is var g&&g>=l&&g<=l+3&&ReminderLevels.Encode(l,true)<=125
            &&ReminderLevels.IsValid(ReminderLevels.Encode(l,false),false)&&ReminderLevels.IsValid(ReminderLevels.Encode(l,true),true)&&ReminderLevels.Encode(l,true)>100),"Reminder_LevelsComeBack");
        check(new[]{0,-1,101,0x100,0x101,0x165,0xFFFF}.All(l=>!ReminderLevels.IsValid(l,false))&&new[]{0,126,127}.All(l=>!ReminderLevels.IsValid(l,true)),"Reminder_OtherLevelsAreRefused");
        var typed=new ReminderLevelConverter(false);
        check((string)typed.Convert(0x11E,typeof(string),null,null!)=="Recordar 30"&&(string)typed.Convert(30,typeof(string),null,null!)=="30"&&(int)typed.ConvertBack("Recordar 30",typeof(int),null,null!)==0x11E&&(int)typed.ConvertBack("30",typeof(int),null,null!)==30,"Reminder_TheEditorShowsAndReadsThem");
        foreach(bool seven in new[]{false,true})
        {
            byte[] code=[..new byte[0x40],..Reminder(seven)],done=ReminderLevels3ds.Apply(code);string name=seven?"Gen7":"Gen6";
            check(ReminderLevels3ds.Read(code)==false&&ReminderLevels3ds.Read(done)==true&&ReferenceEquals(ReminderLevels3ds.Apply(done),done)&&done.Length==code.Length&&ReminderLevels3ds.Original(done).AsSpan().SequenceEqual(code)&&ReferenceEquals(ReminderLevels3ds.Original(code),code)&&!done.AsSpan().SequenceEqual(code),"Reminder_"+name+"_AppliedOnce");
            // Gen7 with one instruction changed; Gen6 with two places that look like it.
            byte[] other=seven?(byte[])code.Clone():[..code,..code];if(seven)other[0x40+ReminderAt-0xE8]^=1;
            bool refused=false;try{ReminderLevels3ds.Apply(other);}catch(InvalidDataException){refused=true;}check(refused&&ReminderLevels3ds.Read(other) is null,"Reminder_"+name+"_OtherCodeIsRefused");
        }
        check(kept.All(k=>k.Value.Added==made[k.Key].Added&&k.Value.Moves.Select(m=>m.Move).ToHashSet().SetEquals(made[k.Key].Moves.Select(m=>m.Move))),"PreEvolutions_TheSameMovesWithAnyLevel");
    }

    private const int ReminderAt=0x100;
    /// <summary>The instructions of the move reminder that the engine looks for, alone.</summary>
    internal static byte[] Reminder(bool seven)
    {
        var w=new uint[0x100];
        void Put(int at,params uint[] words)=>words.CopyTo(w,at/4);
        if(!seven)Put(0x10,0xE1A06000,0xE1A00007,0xEB000010,0xE1560000,0x93A06000);
        else
        {
            uint[] idle=[0xE5950004,0xE35000FF,0x3A000004,0xE3A03000,0xE1A02003,0xE1A01003,0xE1A00003,0xE1A00000];
            uint Call(int from,int to)=>0xEB000000u|(uint)(to-from-8>>2)&0xFFFFFF;
            Put(ReminderAt-0xE8,0xE320F000);Put(ReminderAt-0x2C,idle);Put(ReminderAt+0x114,idle);
            Put(ReminderAt,0xE3A06000,0xE5950208,0xE3A04000,0xE5D00008,0xE3500000,0xE320F000,0xDA00004B,0xE5950208,0xE6FF1074,0xE3560002,0x0A000004,Call(ReminderAt+0x2C,0x300),
                0xE1500006,0xE320F000,0x1A00003D,0xEA000004,0xE320F000,Call(ReminderAt+0x44,0x300));
            Put(0x340,0xE92D4070,0xE1A04000,0xE590000C,0xEB000010,0xE3500000,0xE594000C,0x0A000001,0xE8BD4070,0xEA000010,0xE320F000,0xEB000010,0xE1A06000);
        }
        return [..w.SelectMany(BitConverter.GetBytes)];
    }

    /// <summary>A real game through the source of the Level Up view. Nothing is written in it.</summary>
    internal static void Real(string path,Action<bool,string> check)
    {
        ILevelUpSource source;string game;NdsProject? ds=null;BdspSession? bdsp=null;SwordShieldProject? swsh=null;
        if(File.Exists(path)){ds=NdsProject.Open(path,true);game="Gen"+ds.Generation;source=new NdsLevelUpSource(ds);}
        else if(BdspProject.LooksLike(path)){game="BDSP";source=new NdsLevelUpSource(bdsp=BdspSession.Open(path,null));}
        else if(File.Exists(Path.Combine(path,"romfs","bin","pml","waza_oboe","wazaoboe_total.bin")))
        {
            game="SwSh";source=new SwordShieldLevelUpSource(swsh=SwordShieldProject.Open(path));
        }
        else{var session=GameProjectSession.Open(path,false);game=session.GameName;source=new GameLevelUpService(session);}
        // The lists of the open project, in one read.
        Dictionary<int,(int Move,int Level)[]> Lists()
        {
            var rows=source.ExportCsv().Split(Environment.NewLine).Skip(1).Select(l=>System.Text.RegularExpressions.Regex.Match(l,"^(\\d+),\".*?\",(\\d+),(\\d+),\"")).Where(m=>m.Success).ToLookup(m=>int.Parse(m.Groups[1].Value),m=>(int.Parse(m.Groups[3].Value),int.Parse(m.Groups[2].Value)));
            // Saved lists are sorted by level; a few original ones are not.
            return source.Entries.Where(e=>e.Index>0).ToDictionary(e=>e.Index,e=>source is GameLevelUpService?rows[e.Index].ToArray():rows[e.Index].OrderBy(m=>m.Item2).ToArray());
        }
        var original=source.PreparePreEvolutions();
        check(original.Changes.Count>0&&original.Changes.Count<source.Entries.Count,$"{game}: in the original game {original.Changes.Count} evolved Pokémon get moves");
        // In Sword/Shield and BDSP nearly every evolved Pokémon already has them; after randomizing, none does. 3DS writes on applying: only its original is read.
        if(source is not GameLevelUpService)source.ApplyRandomization(source.PrepareRandomization(new(false,false,0,false,1,false,false,1,true)));
        var before=Lists();
        var preview=source.PreparePreEvolutions();var after=source.PreviewLearnsets(preview).ToDictionary(p=>p.Key,p=>p.Value.Select(m=>(m.Move,m.Level)).ToArray());
        var changed=before.Keys.Where(k=>after[k].Length!=before[k].Length).ToArray();
        check(changed.Length>50&&preview.Changes.Select(c=>c.Id).ToHashSet().SetEquals(changed),$"{game}: {changed.Length} evolved Pokémon get moves");
        check(changed.All(k=>after[k].Length<=source.MaxMoves)&&after.Values.Max(a=>a.Length)<=Math.Max(source.MaxMoves,before.Values.Max(b=>b.Length)),$"{game}: no list goes over {source.MaxMoves} (longest {changed.Max(k=>after[k].Length)}, {preview.LeftOut} moves left out)");
        check(changed.All(k=>after[k].Length>before[k].Length&&after[k].Take(before[k].Length).SequenceEqual(before[k])&&after[k].Skip(before[k].Length).All(m=>m.Level==ReminderLevels.First(source.ShortLevels)&&before[k].All(b=>b.Move!=m.Move))),game+": the own list does not change and the others go last, from the start");
        // Charmeleon and Charizard with what Charmander learns.
        var charizard=after[6].Select(m=>m.Move).ToHashSet();
        if(before[4].Length>0&&preview.LeftOut==0)check(before[4].Concat(before[5]).All(m=>charizard.Contains(m.Move)),game+": Charizard remembers all of Charmander and Charmeleon");
        // What a wild Pokémon with four moves of its own at its level knows does not change.
        static int[] Known((int Move,int Level)[] list,int level){var k=new List<int>();foreach(var m in list.Where(m=>m.Level<=level)){if(k.Contains(m.Move))continue;k.Add(m.Move);}return [..k.TakeLast(4)];}
        check(changed.All(k=>new[]{20,40,60}.All(level=>before[k].Where(m=>m.Level>0&&m.Level<=level&&!before[k].Any(z=>z.Level==0&&z.Move==m.Move)).Select(m=>m.Move).Distinct().Count()<4||Known(before[k],level).SequenceEqual(Known(after[k],level)))),game+": the moves of wild Pokémon with four of their own stay");
        // At the level of the pre-evolution: the same moves, the own list as it was and the others at the end, only for the reminder.
        var marked=source.PreparePreEvolutions(true);var levels=source.PreviewLearnsets(marked).ToDictionary(p=>p.Key,p=>p.Value.Select(m=>(m.Move,m.Level)).ToArray());
        check(changed.All(k=>levels[k].Select(m=>m.Move).ToHashSet().SetEquals(after[k].Select(m=>m.Move))&&levels[k].Length==after[k].Length),game+": with their levels the moves are the same");
        check(before.Keys.Where(k=>!changed.Contains(k)).All(k=>levels[k].SequenceEqual(after[k])),game+": with their levels nobody else changes");
        bool quarter=source.ShortLevels;var all=before.Values.SelectMany(b=>b).Select(m=>(m.Move,ReminderLevels.Encode(m.Level,quarter))).ToHashSet();
        int only=changed.Sum(k=>levels[k].Length-before[k].Length);
        check(changed.All(k=>levels[k].Take(before[k].Length).SequenceEqual(before[k])&&levels[k].Skip(before[k].Length).All(all.Contains)),$"{game}: only the reminder offers them, from the level of the pre-evolution ({only} rows)");
        if(source is GameLevelUpService)
        {
            var program=marked.Program.Single();
            check(preview.Program.Single().Proposed().AsSpan().SequenceEqual(program.Proposed())&&ReminderLevels3ds.Read(program.Original())==false&&ReminderLevels3ds.Read(program.Proposed())==true&&CodeTweaks3ds.OriginalCode(GameCodeTweaksService.FamilyOf(GameProjectSession.Open(path,false))!,program.Proposed()).AsSpan().SequenceEqual(program.Original()),game+": the reminder reads them "+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(program.Proposed()))[..16].ToLowerInvariant());
        }
        if(source is not GameLevelUpService)
        {
            // In memory: applied, a second run finds nothing, and the program goes with the lists.
            check(bdsp?.Data.HasReminderLevels!=true&&swsh?.HasReminderLevels!=true,game+": the program does not change before");
            source.ApplyRandomization(marked);check(source.PreparePreEvolutions(true).Changes.Count==0&&source.PreparePreEvolutions().Changes.Count>0,game+": once applied there is nothing left to add, and the option can change");
            Again();
        }
        if(bdsp is not null)
        {
            byte[] patch=bdsp.Data.CodePatch()!;
            check(bdsp.Data.HasReminderLevels&&bdsp.Files.CodeMatches()&&BdspCodePatch.Read(bdsp.Files.Game,patch,out _),game+": the patch of the reminder goes with the lists and is recognised");
        }
        if(swsh is not null)
        {
            byte[] patch=pk3DS.Core.NX.SwordShieldCodeTweaks.Build(swsh.Identity.TitleId,File.ReadAllBytes(Path.Combine(path,"exefs","main")),new(){ReminderLevels=true});
            check(swsh.HasReminderLevels&&patch.Length==5+4*10+4,game+": the patch of the reminder is four instructions");
        }
        if(ds is not null)
        {
            string output=Path.Combine(Path.GetTempPath(),"dr-reminder-"+Guid.NewGuid().ToString("N")+".nds");
            try
            {
                ds.Export(output);using var made=pk3DS.Core.NDS.NdsRom.Open(output);bool gen4=ds.Generation==4;
                byte[] program=gen4?made.ReadArm9():made.ReadOverlay(ds.GameCode.StartsWith("IRE",StringComparison.Ordinal)||ds.GameCode.StartsWith("IRD",StringComparison.Ordinal)?12:10);
                check(pk3DS.Core.NDS.NdsReminderLevels.Apply(program,gen4) is null,game+": the exported ROM has the lists and its reminder reads them");
            }
            finally{File.Delete(output);File.Delete(Path.ChangeExtension(output,".cambios.txt"));}
        }
        // A randomization takes them out and adds the ones of the new lists, with the same option.
        void Again()
        {
            foreach(bool expand in new[]{false,true})
            {
                var random=source.PrepareRandomization(new(false,false,0,expand,Math.Min(source.MaxMoves,expand?18:1),false,false,1,true));
                check(random.Restored,game+": a randomization says that it adds them again");source.ApplyRandomization(random);
                var now=Lists();var own=now.ToDictionary(p=>p.Key,p=>p.Value.Where(m=>!ReminderLevels.IsMarked(m.Level)).ToArray());
                check(changed.Count(k=>!own[k].Select(m=>m.Move).SequenceEqual(before[k].Select(m=>m.Move)))>changed.Length*9/10&&(expand||changed.All(k=>own[k].Select(m=>m.Level).SequenceEqual(before[k].Select(m=>m.Level)))),game+": the own moves are other ones, at the same levels");
                check(now.Values.All(l=>l.Length<=source.MaxMoves)&&now.Values.SelectMany(l=>l).Any(m=>ReminderLevels.IsMarked(m.Level)),$"{game}: no list goes over the limit (longest {now.Values.Max(l=>l.Length)} of {source.MaxMoves}, {now.Values.Sum(l=>l.Count(m=>ReminderLevels.IsMarked(m.Level)))} only for the reminder)");
                // What the button would add is exactly what there is.
                check(source.PreparePreEvolutions(true).Changes.Count==0,game+": and they are the ones of the new lists"+(expand?" (longer)":""));
            }
            var metronome=source.PrepareRandomization(new(false,false,0,false,1,false,false,1,true),true);
            check(!metronome.Restored&&source.PreviewLearnsets(metronome).Values.Where(l=>l.Count>0).All(l=>l.All(m=>m.Move==118&&m.Level==1)),game+": the Metronome mode leaves none");
        }
        ds?.Dispose();
    }
}
