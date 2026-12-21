using System.IO;
using pk3DS.Core.NX;

/// <summary>
/// Starter scene models (read-only on a real Sword/Shield extraction; not gameplay). The three Pokémon placed in the Postwick choice
/// follow the starter gifts whenever the gifts change, and nothing else in the placement pack moves. Field TMs still compose with them.
/// </summary>
internal static class SwitchStarterModelChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        string R(string relative)=>Path.Combine(root,"romfs",relative.Replace('/',Path.DirectorySeparatorChar));
        byte[] placement=File.ReadAllBytes(R(SwordShieldGameplay.PlacementPath)),gifts=File.ReadAllBytes(R(SwordShieldDataEditor.EventPath(SwordShieldDataSection.Gifts)));
        byte[] personal=File.ReadAllBytes(R(SwordShieldDataEditor.PersonalPath)),hashes=File.ReadAllBytes(R(SwordShieldGameplay.ItemHashesPath));
        check(SwordShieldStarterModels.IsVanilla(placement)&&SwordShieldStarterModels.Gifts(gifts).Select(g=>g.Species).SequenceEqual([810,813,816]),"SwshStarters_VanillaSceneAndGiftsMatch");
        check(ReferenceEquals(SwordShieldStarterModels.Sync(placement,gifts),placement),"SwshStarters_VanillaNeedsNoChange");

        var files=new Dictionary<string,byte[]>(StringComparer.Ordinal){[SwordShieldDataEditor.EventPath(SwordShieldDataSection.Gifts)]=gifts,[SwordShieldGameplay.PlacementPath]=placement};
        var rows=SwordShieldDataEditor.Read(SwordShieldDataSection.Gifts,files,personal);
        string Key(int entry)=>rows.Single(c=>c.Entry==entry&&c.Field=="Especie").Key;
        // Grookey → Charmander, Scorbunny → Squirtle, Sobble → Pikachu (all present in the base game).
        var result=SwordShieldDataEditor.Edit(SwordShieldDataSection.Gifts,files,personal,[new(Key(0),4),new(Key(3),7),new(Key(4),25)]).Files();
        check(result.TryGetValue(SwordShieldGameplay.PlacementPath,out var synced)&&SwordShieldStarterModels.Models(synced).SequenceEqual([4,7,25]),"SwshStarters_GiftEditMovesTheSceneModels");

        var before=new SwitchGfPack(placement);var after=new SwitchGfPack(synced!);int area=before.Find(SwordShieldStarterModels.Area);
        check(before.Count==after.Count&&Enumerable.Range(0,before.Count).Where(i=>i!=area).All(i=>before.Read(i).AsSpan().SequenceEqual(after.Read(i))),"SwshStarters_OtherPlacementMembersUntouched");
        byte[] a=before.Read(area),b=after.Read(area);
        check(a.Length==b.Length&&Enumerable.Range(0,a.Length).Count(i=>a[i]!=b[i]) is >0 and <=12,"SwshStarters_OnlyTheThreeSpeciesFieldsChange");

        // Back to the original starters → byte-identical scene; a second sync is a no-op.
        var back=SwordShieldStarterModels.Sync(synced!,gifts);
        check(new SwitchGfPack(back).Read(area).AsSpan().SequenceEqual(a),"SwshStarters_RevertRestoresTheScene");
        check(ReferenceEquals(SwordShieldStarterModels.Sync(synced!,result[SwordShieldDataEditor.EventPath(SwordShieldDataSection.Gifts)]),synced),"SwshStarters_Idempotent");

        // A non-starter gift edit leaves the placement out of the result.
        var other=SwordShieldDataEditor.Edit(SwordShieldDataSection.Gifts,files,personal,[new(Key(1),4)]).Files();
        check(!other.ContainsKey(SwordShieldGameplay.PlacementPath),"SwshStarters_OtherGiftsDoNotTouchPlacement");

        // Field TMs on top keep the starter models, and the starter sync on top of TMs keeps the TMs.
        var tms=SwordShieldFieldTms.Generate(synced!,hashes,7,null);
        check(SwordShieldStarterModels.Models(tms.Placement).SequenceEqual([4,7,25]),"SwshStarters_FieldTmsKeepTheModels");
        var tmsFirst=SwordShieldFieldTms.Generate(placement,hashes,7,null);var both=SwordShieldStarterModels.Sync(tmsFirst.Placement,result[SwordShieldDataEditor.EventPath(SwordShieldDataSection.Gifts)]);
        check(SwordShieldStarterModels.Models(both).SequenceEqual([4,7,25])&&new SwitchGfPack(both).Read(area).Length==new SwitchGfPack(tmsFirst.Placement).Read(area).Length&&
            SwordShieldFieldTms.Inventory(both,hashes).Locations.Select(l=>l.ToString()).SequenceEqual(SwordShieldFieldTms.Inventory(tmsFirst.Placement,hashes).Locations.Select(l=>l.ToString())),"SwshStarters_SyncKeepsFieldTms");
    }
}
