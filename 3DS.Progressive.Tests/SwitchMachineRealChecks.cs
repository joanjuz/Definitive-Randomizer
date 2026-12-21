using System.IO;
using pk3DS.Core.NX;

/// <summary>TM/TR and tutor compatibility with the 3DS choices on a real Sword/Shield extraction (read-only; not gameplay).</summary>
internal static class SwitchMachineRealChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        string R(string relative)=>Path.Combine(root,"romfs",relative.Replace('/',Path.DirectorySeparatorChar));
        byte[] personal=File.ReadAllBytes(R(SwordShieldDataEditor.PersonalPath));
        var files=new Dictionary<string,byte[]>(StringComparer.Ordinal){[SwordShieldDataEditor.LearnPath]=File.ReadAllBytes(R(SwordShieldDataEditor.LearnPath))};
        foreach(string f in Directory.GetFiles(R("bin/pml/evolution"),"evo_*.bin"))files["bin/pml/evolution/"+Path.GetFileName(f)]=File.ReadAllBytes(f);
        var rows=SwordShieldDataEditor.Read(SwordShieldDataSection.Machines,files,personal);
        var learned=SwordShieldLearnsets.ReadAll(files[SwordShieldDataEditor.LearnPath]);
        var edges=SwordShieldMachines.Edges(SwordShieldDataEditor.Read(SwordShieldDataSection.Evolutions,files,personal),new SwordShieldPersonalTable(personal));
        Dictionary<string,int> After(SwordShieldMachineOptions o,out byte[] output)
        {var r=SwordShieldDataEditor.Randomize(SwordShieldDataSection.Machines,files,personal,new SwordShieldDataOptions(3){Machines=o});output=r.Files().TryGetValue(SwordShieldDataEditor.PersonalPath,out var p)?p:personal;var d=new Dictionary<string,byte[]>(files);return SwordShieldDataEditor.Read(SwordShieldDataSection.Machines,d,output).ToDictionary(c=>c.Key,c=>c.Value);}
        bool OnlyCompatibilityBytes(byte[] output)=>Enumerable.Range(0,personal.Length).Where(i=>personal[i]!=output[i]).All(i=>(i%176) is >=0x28 and <0x38 or >=0x3C and <0x50 or >=0xA8 and <0xAB);

        var sane=After(new(Sanity:true),out var saneBytes);
        check(rows.Where(c=>c.Field is "MT" or "TR").All(c=>sane[c.Key]>=c.Value&&(!learned.TryGetValue(c.Entry,out var m)||!m.Any(x=>x.Move==SwordShieldMachines.Move(c.Field,c.Slot))||sane[c.Key]==1)),"SwshMachines_SanityMarksLevelUpMoves");
        check(rows.Where(c=>c.Field is "Tutor" or "Tutor Armadura").All(c=>sane[c.Key]==c.Value),"SwshMachines_SanityLeavesTutors");
        check(OnlyCompatibilityBytes(saneBytes),"SwshMachines_SanityOnlyCompatibilityBytes");
        // Vanilla is already complete: remove Pikachu's Thunder Wave (TM 86 move, learned by level) and Sanity puts it back.
        var cell=rows.Single(c=>c.Entry==25&&c.Field=="MT"&&SwordShieldMachines.Move("MT",c.Slot)==86);var trimmed=(byte[])personal.Clone();trimmed[cell.Offset]&=(byte)~cell.Mask;
        var repaired=SwordShieldDataEditor.Randomize(SwordShieldDataSection.Machines,files,trimmed,new SwordShieldDataOptions(3){Machines=new(Sanity:true)});
        check(repaired.Changes.Count==1&&repaired.Files()[SwordShieldDataEditor.PersonalPath].AsSpan().SequenceEqual(personal),"SwshMachines_SanityRestoresAMissingFlag");
        var follow=After(new(Follow:true,TutorFollow:true),out var followBytes);var byKey=rows.ToDictionary(c=>(c.Entry,c.Field,c.Slot),c=>c.Key);
        check(edges.Count>100&&edges.All(e=>rows.Where(c=>c.Entry==e.Source).All(c=>follow[c.Key]==0||!byKey.TryGetValue((e.Target,c.Field,c.Slot),out var t)||follow[t]==1)),"SwshMachines_FollowEvolutionsInherits");
        check(rows.All(c=>follow[c.Key]>=c.Value)&&OnlyCompatibilityBytes(followBytes),"SwshMachines_FollowOnlyAdds");
        var tutor=After(new(TutorSanity:true),out _);
        check(rows.Where(c=>c.Field is "MT" or "TR").All(c=>tutor[c.Key]==c.Value),"SwshMachines_TutorSanityLeavesTms");
    }
}
