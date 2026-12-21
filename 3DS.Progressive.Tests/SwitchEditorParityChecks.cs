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
            check(fields.Select(f=>$"{f.Key}/{f.Label}/{f.Value}").SequenceEqual(["Types/Tipos de movimientos/1","Categories/Categoría física/especial (conservar movimientos de estado)/1"]),"SwshMoves_EditorShowsThe3dsChoices");
            var proposal=editor.Preview(EditorValues.Flatten(editor.RandomOptions),editor.Entries.Select(e=>e.Id).ToArray());
            check(proposal.Changes.All(c=>c.Id is not (165 or 174))&&!proposal.Changes.Any(c=>c.Id is 3 or 118&&c.Field=="Categoría"),"SwshMoves_EditorUsesThe3dsRules");
            var metro=editor.PreviewMetronome(editor.Entries.Select(e=>e.Id).ToArray());editor.Apply(metro);
            check(editor.HasMetronomeAction&&metro.Changes.Count>0&&metro.Changes.All(c=>c.Field=="PP"),"SwshMoves_MetronomeActionPreviewsAndApplies");
        }
        finally{try{Directory.Delete(temp,true);}catch(IOException){}}
    }
}
