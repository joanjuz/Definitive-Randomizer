using System.IO;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services.Switch;

/// <summary>
/// Sword/Shield editors with the options, labels and rules of their 3DS counterparts (synthetic, not gameplay). One block per editor.
/// </summary>
internal static class SwitchEditorParityChecks
{
    private static string Path4(int id)=>$"bin/pml/waza/waza{id:0000}.wazabin";
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        byte[] personal=SwordShieldChecks.Table();
        Moves(check,personal);
        Events(check);
        Machines(check);
        Trainers(check);
        EggMoves(check);
    }

    // Moves: 3DS «Randomizar movimientos» (types; physical/special only, status kept; Struggle/Curse protected) and «Modo Metrónomo».
    private static void Moves(Action<bool,string> check,byte[] personal)
    {
        var files=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(var (id,cat,power) in new[]{(1,1,40),(2,2,80),(3,0,0),(33,1,40),(118,0,0),(165,1,50),(174,0,0),(200,2,90)})files[Path4(id)]=SwitchParityChecks.Move(id,cat,power);
        var rows=SwordShieldDataEditor.Read(SwordShieldDataSection.Moves,files,personal);
        int V(SwordShieldDataResult r,int id,string field){var c=rows.Single(x=>x.Entry==id&&x.Field==field);return r.Changes.LastOrDefault(x=>x.Location==c.Location&&x.Field==field)?.After??c.Value;}
        var draws=Enumerable.Range(1,40).Select(seed=>SwordShieldDataEditor.Randomize(SwordShieldDataSection.Moves,files,personal,new SwordShieldDataOptions((uint)seed){ClassicMoves=true})).ToArray();
        check(draws.All(r=>V(r,3,"Categoría")==0&&V(r,118,"Categoría")==0&&new[]{1,2,33,200}.All(id=>V(r,id,"Categoría") is 1 or 2)),"SwshMoves_StatusMovesKeepTheirCategory");
        check(draws.All(r=>r.Changes.All(c=>!c.Location.StartsWith("165")&&!c.Location.StartsWith("174"))),"SwshMoves_StruggleAndCurseProtected");
        check(draws.Any(r=>V(r,1,"Tipo")!=11)&&draws.Any(r=>V(r,1,"Categoría")==2),"SwshMoves_TypesAndCategoriesStillVary");
        var legacy=Enumerable.Range(1,40).Select(seed=>SwordShieldDataEditor.Randomize(SwordShieldDataSection.Moves,files,personal,new SwordShieldDataOptions((uint)seed))).ToArray();
        check(legacy.Any(r=>V(r,3,"Categoría")!=0||r.Changes.Any(c=>c.Location.StartsWith("165"))),"SwshMoves_OldRecipesKeepTheEarlierRandomizer");
        var metronome=SwordShieldDataEditor.Randomize(SwordShieldDataSection.Moves,files,personal,new SwordShieldDataOptions(1){Metronome=true});
        check(V(metronome,118,"PP")==40&&V(metronome,33,"PP")==1&&new[]{1,2,3,165,174,200}.All(id=>V(metronome,id,"PP")==0)&&metronome.Changes.All(c=>c.Field=="PP"),"SwshMoves_MetronomeOnlyChangesPp");

        string temp=Path.Combine(Path.GetTempPath(),"swsh-editors-"+Guid.NewGuid().ToString("N"));
        try
        {
            string root=SwordShieldChecks.Fixture(temp,"Espada");foreach(var p in files){string path=Path.Combine(root,"romfs",p.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,p.Value);}
            var editor=new SwordShieldRecordEditor(SwordShieldProject.Open(root),SwordShieldDataSection.Moves);var fields=editor.RandomOptions.SelectMany(g=>g.Fields).ToArray();
            check(fields.Select(f=>$"{f.Key}/{f.Label}/{f.Value}").SequenceEqual(["Types/Tipos de movimientos/1","Categories/Categoría física/especial (conservar movimientos de estado)/1","Power/Potencia (de 20 a 150)/0","Accuracy/Precisión (de 50 a 100)/0","PP/PP (de 5 a 40)/0"]),"SwshMoves_EditorShowsThe3dsChoices");
            var proposal=editor.Preview(EditorValues.Flatten(editor.RandomOptions),editor.Entries.Select(e=>e.Id).ToArray());
            check(proposal.Changes.All(c=>c.Id is not (165 or 174))&&!proposal.Changes.Any(c=>c.Id is 3 or 118&&c.Field=="Categoría"),"SwshMoves_EditorUsesThe3dsRules");
            var metro=editor.PreviewMetronome(editor.Entries.Select(e=>e.Id).ToArray());editor.Apply(metro);
            check(editor.HasMetronomeAction&&metro.Changes.Count>0&&metro.Changes.All(c=>c.Field=="PP"),"SwshMoves_MetronomeActionPreviewsAndApplies");
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }
    // Statics/gifts/trades: the 3DS groups and choices; old templates (before these fields) still import.
    private static void Events(Action<bool,string> check)
    {
        string temp=Path.Combine(Path.GetTempPath(),"swsh-events-"+Guid.NewGuid().ToString("N"));
        try
        {
            string root=SwordShieldChecks.Fixture(temp,"Espada");string path=Path.Combine(root,"romfs",SwordShieldDataEditor.EventPath(SwordShieldDataSection.Gifts));Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,SwitchTableChecks.Gift(1));
            var editor=new SwordShieldRecordEditor(SwordShieldProject.Open(root),SwordShieldDataSection.Gifts);
            check(editor.RandomOptions.Select(g=>g.Name).SequenceEqual(["Especies permitidas","Tipos y fuerza de los iniciales","Alcance de randomización"]),"SwshEvents_EditorShowsThe3dsGroups");
            var keys=editor.RandomOptions.SelectMany(g=>g.Fields).Select(f=>f.Key).ToArray();
            check(new[]{"Enabled","BasicStarter","G1","G8","Legends","Events","SimilarBST","BST","NoLegendGifts","ScaleLevels","LevelScale","LevelFlat"}.All(keys.Contains)&&!keys.Contains("LegendToLegend"),"SwshEvents_GiftsShowTheirChoices");
            var labels=editor.RandomOptions.SelectMany(g=>g.Fields).ToDictionary(f=>f.Key);
            check(labels["Legends"].Label=="Permitir Pokémon legendarios"&&labels["BST"].Label=="Tolerancia BST (%) · 0 = libre"&&labels["BST"].Value==30&&labels["Enabled"].Value==1&&labels["LevelScale"].Max==300,"SwshEvents_LabelsAndDefaultsOf3ds");
            string json=editor.CaptureOptions(EditorValues.Flatten(editor.RandomOptions));
            var node=System.Text.Json.Nodes.JsonNode.Parse(json)!;node["Options"]=new System.Text.Json.Nodes.JsonObject{["Enabled"]=1,["SimilarBST"]=1,["ThreeStage"]=0};
            editor.RestoreOptions(node.ToJsonString());var restored=EditorValues.Flatten(editor.RandomOptions);
            check(restored["SimilarBST"]==1&&restored["G8"]==1&&restored["BST"]==30,"SwshEvents_OldTemplatesStillImport");
            var proposal=editor.Preview(EditorValues.Flatten(editor.RandomOptions),editor.Entries.Select(e=>e.Id).ToArray());
            check(proposal.Changes.All(c=>c.Field is "Especie" or "Forma" or "Gigantamax" or "Nivel"),"SwshEvents_EditorPreviewUsesTheEventEngine");
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }
    // Trainers: the 3DS (pk3DS SMTE) groups and labels; recipes keep the chosen options for replay.
    private static void Trainers(Action<bool,string> check)
    {
        string temp=Path.Combine(Path.GetTempPath(),"swsh-trainers-"+Guid.NewGuid().ToString("N"));
        try
        {
            string root=SwordShieldChecks.Fixture(temp,"Espada");foreach(var p in SwitchParityChecks.Inputs()){string path=Path.Combine(root,"romfs",p.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,p.Value);}
            var project=SwordShieldProject.Open(root);var editor=new SwordShieldRecordEditor(project,SwordShieldDataSection.TrainerTeams);
            var names=editor.RandomOptions.Select(g=>g.Name).ToArray();
            check(names.Take(4).SequenceEqual(["Pokémon y equipos","Reglas de los equipos","Estadísticas y movimientos","Clase, regalos e IA"]),"SwshTrainers_EditorShowsThe3dsGroups");
            var fields=editor.RandomOptions.SelectMany(g=>g.Fields).ToDictionary(f=>f.Key);
            check(fields["CHK_G8"].Label=="Generación 8"&&fields["CHK_L"].Label=="Legendarios del juego"&&fields["CHK_MaxDiffPKM"].Label=="IV al máximo"&&fields["CHK_MaxDiffPKM"].Value==1&&fields["CHK_RandomClass"].Value==0
                &&fields["NUD_Shiny"].Value==3&&fields["CHK_RandomAbilities"].Label=="Randomizar habilidades (1, 2 u oculta)","SwshTrainers_EditorShowsThe3dsLabelsAndDefaults");
            {string encounters=Path.Combine(root,"romfs",SwordShieldGameplay.EncountersPath);Directory.CreateDirectory(Path.GetDirectoryName(encounters)!);File.WriteAllBytes(encounters,SwitchWorldChecks.Pack(("encount_symbol_k.bin",SwordShieldGameplayChecks.Encounter()),("encount_k.bin",SwordShieldGameplayChecks.Encounter())));}
            var world=new SwordShieldWorldEditor(SwordShieldProject.Open(root),false);var worldFields=world.RandomOptions.SelectMany(g=>g.Fields).ToDictionary(f=>f.Key);
            check(world.RandomOptions.Any(g=>g.Name=="Especies permitidas")&&worldFields["G8"].Label=="Generación 8"&&worldFields["Legends"].Label=="Incluir legendarios"&&worldFields["Legends"].Value==0,"SwshWild_EditorShowsThe3dsSpeciesSources");
            check(fields["CHK_RandomMegaForm"].Value==0&&worldFields["MegaForms"].Value==0&&worldFields["AlolanForms"].Value==1&&worldFields["AlolanForms"].Label=="Permitir formas regionales (Alola y Galar)"&&worldFields["Surprise"].Value==0&&worldFields["SurpriseVisible"].Choices?.Count==6&&worldFields["SurpriseBattle"].Choices?.Count==4&&worldFields["Raids"].Value==0&&worldFields["RaidSimilarBST"].Value==1&&worldFields["RaidLegends"].Value==0,"SwshForms_EditorsShowThe3dsFormOptions");
            var values=EditorValues.Flatten(editor.RandomOptions);values["Species"]=0;
            var proposal=editor.Preview(values,editor.Entries.Select(e=>e.Id).ToArray());
            check(!project.HasChanges&&proposal.Changes.Any(c=>c.Field=="IV")&&proposal.Changes.Any(c=>c.Field=="IA"),"SwshTrainers_PreviewUsesThe3dsOptions");
            editor.Apply(proposal);var recipe=project.CaptureGlobal();var fresh=SwordShieldProject.Open(root);fresh.ApplyGlobal(fresh.PreviewGlobal(recipe));
            var replayed=fresh.GameplayHistory.Single().Options;
            check(replayed.TrainerExtras is {MaxIVs:true,MaxAI:true,RandomClass:false}&&replayed.SpeciesFilter is {Generations:0x1FE},"SwshTrainers_RecipeKeepsTheOptions");
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }
    // Egg Moves: the 3DS «Opciones originales»; the editor scope limits the tables even when they grow.
    private static void EggMoves(Action<bool,string> check)
    {
        string temp=Path.Combine(Path.GetTempPath(),"swsh-egg-"+Guid.NewGuid().ToString("N"));
        try
        {
            string root=SwordShieldChecks.Fixture(temp,"Espada");foreach(var p in SwitchParityChecks.Inputs()){string path=Path.Combine(root,"romfs",p.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,p.Value);}
            string egg=Path.Combine(root,"romfs","bin","pml","tamagowaza");Directory.CreateDirectory(egg);
            File.WriteAllBytes(Path.Combine(egg,"tamagowaza_0001.bin"),SwordShieldEggMoves.Write(1,[33]));File.WriteAllBytes(Path.Combine(egg,"tamagowaza_0002.bin"),SwordShieldEggMoves.Write(2,[33]));
            var editor=new SwordShieldRecordEditor(SwordShieldProject.Open(root),SwordShieldDataSection.EggMoves);
            check(editor.RandomOptions.Select(g=>g.Name+":"+string.Join(",",g.Fields.Select(f=>f.Label+"="+f.Value))).SequenceEqual(["Opciones originales:Ampliar lista de movimientos=1,Movimientos por especie=18,Priorizar movimientos STAB=1,Porcentaje STAB=33"]),"SwshEgg_EditorShowsThe3dsOptions");
            var values=EditorValues.Flatten(editor.RandomOptions);values["Count"]=1;values["STAB"]=0;
            var proposal=editor.Preview(values,[1]);
            check(proposal.Changes.Count>0&&proposal.Changes.All(c=>c.Id==1),"SwshEgg_EditorScopeLimitsTheTables");
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }
    // Machines: the 3DS TM and tutor compatibility cards plus the Switch percent randomizer.
    private static void Machines(Action<bool,string> check)
    {
        string temp=Path.Combine(Path.GetTempPath(),"swsh-machines-"+Guid.NewGuid().ToString("N"));
        try
        {
            var editor=new SwordShieldRecordEditor(SwordShieldProject.Open(SwordShieldChecks.Fixture(temp,"Espada")),SwordShieldDataSection.Machines);
            check(editor.RandomOptions.Select(g=>g.Name+":"+string.Join(",",g.Fields.Select(f=>f.Label))).SequenceEqual(["Compatibilidad de MT:Compatibilidad garantizada · movimientos aprendidos por nivel,Las evoluciones heredan la compatibilidad",
                "Compatibilidad de tutores:Compatibilidad garantizada · movimientos aprendidos por nivel,Las evoluciones heredan la compatibilidad","Randomizar compatibilidad:Randomizar compatibilidad,Probabilidad (%)"]),"SwshMachines_EditorShowsThe3dsCards");
            var options=EditorValues.Flatten(editor.RandomOptions);
            check(editor.Preview(options,editor.Entries.Select(e=>e.Id).ToArray()).Changes.Count==0,"SwshMachines_NothingCheckedChangesNothing");
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }
}
