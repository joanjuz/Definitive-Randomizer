using System.IO;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Switch;

/// <summary>
/// SWSH-003 (synthetic, not gameplay): the Sword/Shield evolution editor shows the very options of the 3DS one, and its engines follow the
/// 3DS rules: custom BST tolerance and trade level, the original randomizer's filters (legends, mythicals, growth, type, BST window),
/// «every level» and the original trade conversion. Old recipes without evolution options keep the earlier randomizer.
/// </summary>
internal static class SwitchEvolutionChecks
{
    // Species: 1–3 a family, 4 alone; 150 legend, 151 mythical; 292 Shedinja; 10 a different growth and type; 600 a far BST.
    private static readonly (int Species,int Bst,int Type1,int Type2,int Growth)[] Table=
        [(1,318,11,3,3),(2,405,11,3,3),(3,525,11,3,3),(4,309,9,9,3),(5,405,9,9,3),(10,195,6,6,0),(150,680,13,13,5),(151,600,13,13,3),(292,236,6,7,1),(600,520,8,8,3),(588,315,6,6,0),(616,305,6,6,0)];

    private static Dictionary<int,SwordShieldPersonalEntry> Personal()=>Table.ToDictionary(t=>t.Species,t=>
    {
        var v=new int[SwordShieldPersonalTable.FieldCount];int each=t.Bst/6;for(int i=0;i<6;i++)v[i]=each;v[0]+=t.Bst-each*6;
        v[(int)SwordShieldField.Type1]=t.Type1;v[(int)SwordShieldField.Type2]=t.Type2;v[(int)SwordShieldField.Growth]=t.Growth;
        return new SwordShieldPersonalEntry(t.Species,t.Species,0,true,v);
    });

    private static List<SwordShieldDataCell> Rows(params (int Entry,int Slot,int Method,int Argument,int Species,int Form,int Level)[] slots)
    {
        var rows=new List<SwordShieldDataCell>();
        foreach(var s in slots)
        {
            string file=$"bin/pml/evolution/evo_{s.Entry:000}.bin";int at=s.Slot*8;
            rows.Add(new(file,s.Entry,s.Slot,"Método",s.Method,0,49,at,2));rows.Add(new(file,s.Entry,s.Slot,"Argumento",s.Argument,0,65535,at+2,2));
            rows.Add(new(file,s.Entry,s.Slot,"Especie",s.Species,1,898,at+4,2));rows.Add(new(file,s.Entry,s.Slot,"Forma",s.Form,0,255,at+6,1));rows.Add(new(file,s.Entry,s.Slot,"Nivel",s.Level,0,100,at+7,1));
        }
        return rows;
    }

    private static Func<string,int,int> Seeded(int seed)=>(key,n)=>(int)((uint)HashCode.Combine(seed,key)%(uint)n);
    private static int Value(List<SwordShieldDataCell> rows,Dictionary<string,int> edits,int entry,int slot,string field)
    {var c=rows.Single(r=>r.Entry==entry&&r.Slot==slot&&r.Field==field);return edits.TryGetValue(c.Key,out int v)?v:c.Value;}

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        var personal=Personal();
        var rows=Rows((1,0,4,16,2,0,16),(2,0,4,32,3,1,32),(4,0,5,0,5,0,0),(5,0,6,221,600,0,0),(588,0,7,0,1,0,0),(616,0,7,0,2,0,0));

        // Custom settings: BST tolerance, form 0 and trade → the chosen level, exactly as the 3DS custom editor.
        var custom=SwordShieldEvolutions.Randomize(rows,personal,new(Operation:0,BstTolerance:10),Seeded(1));
        check(Enumerable.Range(0,40).All(seed=>SwordShieldEvolutions.Randomize(rows,personal,new(Operation:0,BstTolerance:10),Seeded(seed)) is var e&&
            Math.Abs(personal[Value(rows,e,1,0,"Especie")].Bst()-405)*100<=405*10),"SwshEvo_Custom_DestinationKeepsTheBstTolerance");
        check(Value(rows,custom,2,0,"Forma")==0,"SwshEvo_Custom_FormIsZeroAsInGen7");
        var trade=SwordShieldEvolutions.Randomize(rows,personal,new(Operation:0,Species:false,Trade:true,TradeLevel:42),Seeded(1));
        check(Value(rows,trade,4,0,"Método")==4&&Value(rows,trade,4,0,"Nivel")==42&&Value(rows,trade,5,0,"Método")==4&&Value(rows,trade,4,0,"Especie")==5&&
            Value(rows,trade,1,0,"Método")==4&&Value(rows,trade,1,0,"Argumento")==16,"SwshEvo_Custom_TradeBecomesTheChosenLevelAndDestinationsStay");

        // C11: friendship (day and night kept) and special methods become level-ups; towers, items and plain levels stay.
        var hard=Rows((1,0,1,0,2,0,0),(2,0,2,0,3,0,0),(4,0,3,0,5,0,0),(5,0,29,18,2,0,0),(588,0,25,0,3,0,0),(616,0,45,0,5,0,0),(1,1,48,0,2,0,0),(2,1,8,80,3,0,0),(4,1,4,0,5,0,30),(5,1,28,0,3,0,30));
        var easy=SwordShieldEvolutions.Randomize(hard,personal,new(Operation:0,Species:false){Friendship=true,FriendshipLevel=18,Special=true,SpecialLevel=33},Seeded(1));
        check(Value(hard,easy,1,0,"Método")==4&&Value(hard,easy,2,0,"Método")==32&&Value(hard,easy,4,0,"Método")==33&&Value(hard,easy,5,0,"Método")==4&&Value(hard,easy,5,0,"Argumento")==0&&
            new[]{(1,0),(2,0),(4,0),(5,0)}.All(p=>Value(hard,easy,p.Item1,p.Item2,"Nivel")==18),"SwshEvo_FriendshipBecomesLevelKeepingDayAndNight");
        check(Value(hard,easy,588,0,"Método")==4&&Value(hard,easy,616,0,"Método")==4&&Value(hard,easy,588,0,"Nivel")==33&&Value(hard,easy,616,0,"Nivel")==33,"SwshEvo_SpecialMethodsBecomeLevel");
        check(Value(hard,easy,5,1,"Método")==4&&Value(hard,easy,5,1,"Nivel")==30,"SwshEvo_SpecialKeepsItsOwnLevel");
        check(Value(hard,easy,1,1,"Método")==48&&Value(hard,easy,2,1,"Método")==8&&Value(hard,easy,4,1,"Nivel")==30&&new[]{(1,0),(2,0),(4,0),(5,0),(588,0),(616,0)}.All(p=>Value(hard,easy,p.Item1,p.Item2,"Especie")==hard.First(r=>r.Entry==p.Item1&&r.Slot==p.Item2&&r.Field=="Especie").Value),
            "SwshEvo_TowersItemsLevelsAndDestinationsStay");
        check(SwordShieldEvolutions.Randomize(hard,personal,new(Operation:0,Species:false),Seeded(1)).Count==0&&SwordShieldEvolutions.Randomize(hard,personal,new(Operation:0,Species:false){Special=true},Seeded(1)) is var onlySpecial&&Value(hard,onlySpecial,1,0,"Método")==1,
            "SwshEvo_ConversionsOnlyWhenChosen");

        // Original randomizer: never itself, Shedinja, a filtered legend or mythical; shared type and growth when asked.
        var draws=Enumerable.Range(0,60).Select(seed=>SwordShieldEvolutions.Randomize(rows,personal,new(Operation:1,Legends:false,Mythicals:false),Seeded(seed))).ToArray();
        check(draws.All(e=>rows.Where(r=>r.Field=="Especie").All(r=>Value(rows,e,r.Entry,r.Slot,"Especie") is var s&&s!=r.Value&&s is not (150 or 151 or 292))),
            "SwshEvo_Original_NoSelfShedinjaOrFilteredLegends");
        check(Enumerable.Range(0,200).Select(seed=>Value(rows,SwordShieldEvolutions.Randomize(rows,personal,new(Operation:1),Seeded(seed)),1,0,"Especie")).Any(s=>s is 150 or 151),
            "SwshEvo_Original_LegendsAndMythicalsAllowedByDefault");
        check(Enumerable.Range(0,40).All(seed=>Value(rows,SwordShieldEvolutions.Randomize(rows,personal,new(Operation:1,SharedType:true,SameGrowth:true),Seeded(seed)),1,0,"Especie") is var s&&
            personal[s].Values[(int)SwordShieldField.Growth]==3&&(personal[s].Values[6] is 11 or 3||personal[s].Values[7] is 11 or 3)),"SwshEvo_Original_SharedTypeAndGrowth");
        check(Enumerable.Range(0,40).All(seed=>Value(rows,SwordShieldEvolutions.Randomize(rows,personal,new(Operation:1,SimilarBst:true),Seeded(seed)),1,0,"Especie") is var s&&
            personal[s].Bst()>=405*10/11&&personal[s].Bst()<=405*11/10),"SwshEvo_Original_SimilarBstUsesTheOriginalWindow");

        // Every level: first branch at level 1 by level-up, the other branches removed.
        var branched=Rows((1,0,4,16,2,0,16),(1,1,8,80,3,0,0));
        var every=SwordShieldEvolutions.Randomize(branched,personal,new(Operation:2),Seeded(3));
        check(Value(branched,every,1,0,"Método")==4&&Value(branched,every,1,0,"Nivel")==1&&Value(branched,every,1,0,"Argumento")==0&&Value(branched,every,1,1,"Método")==0,
            "SwshEvo_EveryLevel_FirstBranchAtLevelOne");

        // Original trade removal: trade → level 30, with an item → level up holding it by day, Shelmet/Karrablast → with the other in the party.
        var original=SwordShieldEvolutions.Randomize(rows,personal,new(Operation:3),Seeded(1));
        check(Value(rows,original,4,0,"Método")==4&&Value(rows,original,4,0,"Nivel")==30&&Value(rows,original,5,0,"Método")==19&&Value(rows,original,5,0,"Argumento")==221&&
            Value(rows,original,588,0,"Método")==22&&Value(rows,original,588,0,"Argumento")==616&&Value(rows,original,616,0,"Argumento")==588&&Value(rows,original,1,0,"Especie")==2,
            "SwshEvo_OriginalTrade_SameConversionAs3DS");
        check(SwordShieldEvolutions.Randomize(rows,personal,new(Operation:1),Seeded(9)).Count==SwordShieldEvolutions.Randomize(rows,personal,new(Operation:1),Seeded(9)).Count&&
            SwordShieldEvolutions.Randomize(rows,personal,new(Operation:1),Seeded(9)).SequenceEqual(SwordShieldEvolutions.Randomize(rows,personal,new(Operation:1),Seeded(9))),"SwshEvo_Deterministic");
        reject(()=>SwordShieldEvolutions.Randomize(rows,personal,new(Operation:4),Seeded(1)),"SwshEvo_RejectsUnknownOperation");
        check(SwordShieldEvolutions.IsLegend(890)&&SwordShieldEvolutions.IsLegend(898)&&SwordShieldEvolutions.IsMythical(893)&&SwordShieldEvolutions.IsMythical(809)&&!SwordShieldEvolutions.IsLegend(887),
            "SwshEvo_Gen8LegendsAndMythicals");

        // Visual parity: the Sword/Shield editor shows the 3DS evolution groups, labels, ranges, defaults and choices.
        string temp=Path.Combine(Path.GetTempPath(),"swsh-evo-"+Guid.NewGuid().ToString("N"));
        try
        {
            string root=SwordShieldChecks.Fixture(temp,"Espada");string evo=Path.Combine(root,"romfs","bin","pml","evolution");Directory.CreateDirectory(evo);
            var bytes=new byte[72];bytes[0]=4;bytes[2]=16;bytes[4]=2;bytes[7]=16;File.WriteAllBytes(Path.Combine(evo,"evo_001.bin"),bytes);
            var project=SwordShieldProject.Open(root);
            var editor=new SwordShieldRecordEditor(project,SwordShieldDataSection.Evolutions);
            static string Shape(IReadOnlyList<EditorGroup> groups)=>string.Join("|",groups.Select(g=>g.Name+":"+string.Join(",",g.Fields.Select(f=>$"{f.Key}/{f.Label}/{f.Value}/{f.Min}/{f.Max}/{string.Join(";",f.Choices?.Select(c=>c.Id+"="+c.Name)??[])}"))));
            var shared=GameEvolutionService.Options.Select(g=>g with{Fields=g.Fields.Where(o=>o.Key is not ("EvoFriendship" or "EvoSpecial")).ToArray()}).ToArray();
            check(Shape(editor.RandomOptions.Take(shared.Length).ToArray())==Shape(shared)&&editor.RandomOptions.Count==GameEvolutionService.Options.Count+1&&
                editor.RandomOptions[^1].Name=="Evoluciones difíciles"&&editor.RandomOptions[^1].Fields.Where(f=>f.Key.EndsWith("ToLevel",StringComparison.Ordinal)).All(f=>f.Value==0),"SwshEvo_EditorShowsThe3dsOptions");
            // E03/E04: the 3DS «Template de evoluciones» only in this editor; it adds a route and keeps the original one.
            check(editor.TemplateButton=="Template de evoluciones"&&File.Exists(editor.DefaultTemplatePath)==File.Exists(SwitchEvolutionTemplateRealChecks.Csv()),"SwshEvo_TemplateOnlyInEvolutions");
            string csv=Path.Combine(temp,"evo.csv");File.WriteAllText(csv,"Source,Target,Method,Level,Argument,Form\n1,2,UsedItem,,80,-1\n");
            var proposal=editor.PreviewTemplate(csv,editor.Entries.Select(e=>e.Id).ToArray());editor.Apply(proposal);
            var after=File.ReadAllBytes(Path.Combine(evo,"evo_001.bin"));var routes=editor.Read(1).SelectMany(g=>g.Fields).ToArray();
            check(proposal.Changes.Any(c=>c.Field=="Método"&&c.After=="8")&&project.CaptureGlobal()["Actions"]!.AsArray().Any(x=>x!["Parameters"]?["Options"]?["EvolutionTemplate"] is System.Text.Json.Nodes.JsonArray {Count:1}),"SwshEvo_TemplateAppliedAndRecordedWithItsRoutes");
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }

    private static int Bst(this SwordShieldPersonalEntry e)=>e.BST;
}
