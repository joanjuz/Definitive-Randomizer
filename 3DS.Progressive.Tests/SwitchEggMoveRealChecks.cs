using System.IO;
using pk3DS.Core.NX;

/// <summary>Egg moves with the 3DS options on a real Sword/Shield extraction (read-only; not gameplay).</summary>
internal static class SwitchEggMoveRealChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        string R(string relative)=>Path.Combine(root,"romfs",relative.Replace('/',Path.DirectorySeparatorChar));
        byte[] personal=File.ReadAllBytes(R(SwordShieldDataEditor.PersonalPath));var files=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(var (folder,pattern) in new[]{("bin/pml/tamagowaza","*.bin"),("bin/pml/waza","*.wazabin")})foreach(string f in Directory.GetFiles(R(folder),pattern))files[folder+"/"+Path.GetFileName(f)]=File.ReadAllBytes(f);
        var cells=SwordShieldDataEditor.Read(SwordShieldDataSection.EggMoves,files,personal);
        check(cells.Count>1000&&cells.Where(c=>c.Entry==1).Select(c=>c.Value).SequenceEqual([130,80,174,275,267,92]),"SwshEgg_ReadsTheRealTables");
        var owners=SwordShieldEggMoves.Owners(files,personal);var table=new SwordShieldPersonalTable(personal);
        check(owners[25].Species==25&&owners.Where(p=>p.Value.Species==52&&p.Value.Form==1).Select(p=>p.Key).SequenceEqual([SwordShieldEggMoves.Parse(files[SwordShieldEggMoves.PathOf(52)]).FormTable]),"SwshEgg_FormsFollowTheFormTable");
        var types=SwordShieldDataEditor.Read(SwordShieldDataSection.Moves,files,personal).Where(c=>c.Field=="Tipo").ToDictionary(c=>c.Entry,c=>c.Value);
        var usable=SwordShieldDataEditor.UsableMoves(files).ToHashSet();
        var expanded=SwordShieldDataEditor.Randomize(SwordShieldDataSection.EggMoves,files,personal,new SwordShieldDataOptions(7){EggMoves=new()});var output=expanded.Files();
        var sets=output.ToDictionary(p=>p.Key,p=>SwordShieldEggMoves.Parse(p.Value));
        check(sets.Count>300&&sets.Values.All(s=>s.Moves.Length==18&&s.Moves.Distinct().Count()==18&&s.Moves.All(m=>usable.Contains(m)&&m is not (165 or 621 or 464)&&m is <743 or >774)),"SwshEgg_ExpandTo18UniqueUsableMoves");
        check(sets.All(p=>SwordShieldEggMoves.TryFile(p.Key,out int file)&&p.Value.FormTable==SwordShieldEggMoves.Parse(files[p.Key]).FormTable&&owners[file].Present),"SwshEgg_FormTablesKeptAndOnlyPresentPokemon");
        check(sets.All(p=>{SwordShieldEggMoves.TryFile(p.Key,out int file);var o=owners[file];int[] t=[o.Values[(int)SwordShieldField.Type1],o.Values[(int)SwordShieldField.Type2]];return p.Value.Moves.Count(m=>t.Contains(types[m]))>=33*18/100;}),"SwshEgg_StabShare");
        var kept=SwordShieldDataEditor.Randomize(SwordShieldDataSection.EggMoves,files,personal,new SwordShieldDataOptions(7){EggMoves=new(Expand:false)}).Files();
        check(kept.All(p=>SwordShieldEggMoves.Parse(p.Value).Moves.Length==SwordShieldEggMoves.Parse(files[p.Key]).Moves.Length)&&kept.Values.All(v=>v.Length==4+SwordShieldEggMoves.Parse(v).Moves.Length*2),"SwshEgg_WithoutExpandKeepsTheCount");
        var scoped=SwordShieldDataEditor.Randomize(SwordShieldDataSection.EggMoves,files,personal,new SwordShieldDataOptions(7){EggMoves=new(){Entries=[1,4]}}).Files();
        check(scoped.Keys.OrderBy(k=>k).SequenceEqual([SwordShieldEggMoves.PathOf(1),SwordShieldEggMoves.PathOf(4)]),"SwshEgg_ScopeLimitsTheFiles");
        var again=SwordShieldDataEditor.Randomize(SwordShieldDataSection.EggMoves,files,personal,new SwordShieldDataOptions(7){EggMoves=new()}).Files();
        check(again.Count==output.Count&&again.All(p=>p.Value.AsSpan().SequenceEqual(output[p.Key])),"SwshEgg_Deterministic");
        var edited=SwordShieldDataEditor.Edit(SwordShieldDataSection.EggMoves,files,personal,[new(cells.First(c=>c.Entry==1&&c.Slot==0).Key,33)]).Files();
        check(edited.Count==1&&SwordShieldEggMoves.Parse(edited[SwordShieldEggMoves.PathOf(1)]).Moves.SequenceEqual([33,80,174,275,267,92]),"SwshEgg_ManualEditInPlace");
    }
}
