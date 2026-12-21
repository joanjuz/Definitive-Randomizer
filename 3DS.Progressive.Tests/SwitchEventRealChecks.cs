using System.IO;
using pk3DS.Core.NX;

/// <summary>Static/gift/trade randomization with the 3DS options on a real Sword/Shield extraction (read-only; not gameplay).</summary>
internal static class SwitchEventRealChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        string R(string relative)=>Path.Combine(root,"romfs",relative.Replace('/',Path.DirectorySeparatorChar));
        byte[] personal=File.ReadAllBytes(R(SwordShieldDataEditor.PersonalPath));
        var present=new SwordShieldPersonalTable(personal).Entries().Where(e=>e.Form==0&&e.Species>0).ToDictionary(e=>e.Species);
        bool Rare(int s)=>SwordShieldEvolutions.IsLegend(s)||SwordShieldEvolutions.IsMythical(s);
        foreach(var section in new[]{SwordShieldDataSection.Statics,SwordShieldDataSection.Gifts,SwordShieldDataSection.Trades})
        {
            string path=SwordShieldDataEditor.EventPath(section);var files=new Dictionary<string,byte[]>(StringComparer.Ordinal){[path]=File.ReadAllBytes(R(path))};
            if(section==SwordShieldDataSection.Gifts)files[SwordShieldGameplay.PlacementPath]=File.ReadAllBytes(R(SwordShieldGameplay.PlacementPath));
            var rows=SwordShieldDataEditor.Read(section,files,personal);var species=rows.Where(c=>c.Field=="Especie").ToArray();string name=section.ToString();
            IEnumerable<(SwordShieldDataCell Cell,int After)> Run(SwordShieldEventOptions o,uint seed=5)
            {var r=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(seed){Event=o});var after=SwordShieldDataEditor.Read(section,r.Files().Aggregate(new Dictionary<string,byte[]>(files),(d,p)=>{d[p.Key]=p.Value;return d;}),personal).ToDictionary(c=>c.Key);return species.Select(c=>(c,after[c.Key].Value));}
            var kept=species.Where(c=>section!=SwordShieldDataSection.Gifts||c.Value is not (891 or 896 or 897)).ToArray();
            check(Run(new(Legends:false,Mythicals:false,NoLegendGifts:false)).Where(x=>kept.Contains(x.Cell)).All(x=>!Rare(x.After)&&present.ContainsKey(x.After)),"SwshEvents_"+name+"_NoLegendsOrMythicalsWhenFiltered");
            check(Run(new(Generations:1<<8)).Where(x=>kept.Contains(x.Cell)).All(x=>SwordShieldEvents.Generation(x.After)==8||section==SwordShieldDataSection.Gifts&&x.Cell.Value is 891 or 896 or 897),"SwshEvents_"+name+"_GenerationFilter");
            check(Run(new(SimilarBst:true,BstTolerance:10)).Where(x=>kept.Contains(x.Cell)).All(x=>Math.Abs(present[x.After].BST-present[x.Cell.Value].BST)*100<=present[x.Cell.Value].BST*10),"SwshEvents_"+name+"_BstTolerance");
            var levels=rows.Where(c=>c.Field=="Nivel"&&c.Value>0&&kept.Any(k=>k.Entry==c.Entry)).ToArray();var scaled=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(5){Event=new(Species:false,ScaleLevels:true,LevelScale:150,LevelFlat:2)});
            check(scaled.Changes.All(c=>c.Field=="Nivel")&&levels.All(l=>(scaled.Changes.FirstOrDefault(c=>c.Location==l.Location&&c.Field=="Nivel")?.After??l.Value)==Math.Clamp((int)Math.Round(l.Value*1.5)+2,1,100)),"SwshEvents_"+name+"_LevelScaling");
            if(section==SwordShieldDataSection.Statics)
                check(Run(new(LegendToLegend:true)).Where(x=>Rare(x.Cell.Value)).All(x=>Rare(x.After))&&species.Any(c=>Rare(c.Value)),"SwshEvents_Statics_LegendToLegend");
            else
                check(Run(new()).Where(x=>kept.Contains(x.Cell)).All(x=>!Rare(x.After)&&x.After is not (772 or 789 or 790 or 803)),"SwshEvents_"+name+"_NoLegendGiftsByDefault");
            if(section==SwordShieldDataSection.Gifts)
            {
                var r=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(9){Event=new(BasicStarter:true)});var after=SwordShieldStarterModels.Gifts(r.Files()[path]);
                check(after.All(g=>SwordShieldEvents.BasicStarters.Contains(g.Species))&&SwordShieldStarterModels.Models(r.Files()[SwordShieldGameplay.PlacementPath]).SequenceEqual(after.Select(g=>g.Species)),"SwshEvents_Gifts_BasicStartersAndSceneModels");
                check(Run(new()).Where(x=>x.Cell.Value is 891 or 896 or 897).All(x=>x.After==x.Cell.Value),"SwshEvents_Gifts_DlcGiftsProtected");
            }
            check(Run(new(),11).SequenceEqual(Run(new(),11)),"SwshEvents_"+name+"_Deterministic");
        }
    }
}
