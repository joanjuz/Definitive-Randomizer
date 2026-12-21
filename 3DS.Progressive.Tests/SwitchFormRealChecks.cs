using System.Buffers.Binary;
using System.IO;
using pk3DS.Core.NX;

/// <summary>P08: alternate forms of trainers, wild encounters and events on a real Sword/Shield extraction (read-only; not gameplay).</summary>
internal static class SwitchFormRealChecks
{
    internal static void Run(string root,bool shield,Action<bool,string> check)
    {
        string R(string relative)=>Path.Combine(root,"romfs",relative.Replace('/',Path.DirectorySeparatorChar));
        byte[] personal=File.ReadAllBytes(R(SwordShieldDataEditor.PersonalPath));
        var present=new SwordShieldPersonalTable(personal).Entries().GroupBy(e=>(e.Species,e.Form)).ToDictionary(g=>g.Key,g=>g.First());
        bool Safe(int species,int form,bool battle=false)=>present.ContainsKey((species,form))&&!SwordShieldForms.IsUnsafe(species,form)&&(battle||form==0||species is not (646 or 800 or 898));

        // Picker rules on the real table.
        var all=new SwordShieldFormOptions(true,true,true);
        check(SwordShieldForms.Allowed(555,present,all).All(f=>f is 0 or 2)&&SwordShieldForms.Allowed(888,present,all).SequenceEqual([0])&&SwordShieldForms.Allowed(890,present,all).SequenceEqual([0]),"SwshForms_BattleOnlyFormsNeverPlaced");
        check(SwordShieldForms.Allowed(52,present,new(true,false,false)).SequenceEqual([0])&&SwordShieldForms.Allowed(52,present,new()).Length>1,"SwshForms_RegionalFormsFollowTheOption");
        check(SwordShieldForms.Allowed(898,present,new()).SequenceEqual([0])&&SwordShieldForms.Allowed(898,present,all).Length>1,"SwshForms_FusionsOnlyWhenAllowed");
        check(SwordShieldForms.Pick(52,present,null,_=>1)==0,"SwshForms_NoOptionsKeepFormZero");

        // Trainers.
        var source=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(string f in Directory.GetFiles(R("bin/trainer/trainer_poke"),"*.bin"))source["bin/trainer/trainer_poke/"+Path.GetFileName(f)]=File.ReadAllBytes(f);
        foreach(string f in Directory.GetFiles(R("bin/trainer/trainer_data"),"*.bin"))source["bin/trainer/trainer_data/"+Path.GetFileName(f)]=File.ReadAllBytes(f);
        IEnumerable<(int Species,int Form)> Team(SwordShieldFormOptions? forms)
        {
            var r=SwordShieldGameplay.Generate(source,personal,shield,new SwordShieldGameplayOptions(31,Trainers:true){RandomizeTrainerSpecies=true,Forms=forms});
            foreach(var p in r.Files().Where(p=>p.Key.Contains("trainer_poke")))for(int i=0;i+32<=p.Value.Length;i+=32)yield return(BinaryPrimitives.ReadUInt16LittleEndian(p.Value.AsSpan(i+12)),BinaryPrimitives.ReadUInt16LittleEndian(p.Value.AsSpan(i+14)));
        }
        var withForms=Team(new()).ToArray();
        check(withForms.All(m=>Safe(m.Species,m.Form))&&withForms.Count(m=>m.Form!=0)>10,"SwshForms_TrainerFormsArePresentAndSafe");
        check(withForms.Where(m=>m.Form!=0).Any(m=>SwordShieldForms.IsRegional(m.Species,m.Form)),"SwshForms_TrainersReceiveRegionalForms");
        check(Team(null).All(m=>m.Form==0),"SwshForms_TrainersOldRecipesKeepFormZero");
        check(Team(new()).SequenceEqual(withForms),"SwshForms_TrainersDeterministic");

        // Wild encounters.
        var world=new Dictionary<string,byte[]>(StringComparer.Ordinal){[SwordShieldGameplay.EncountersPath]=File.ReadAllBytes(R(SwordShieldGameplay.EncountersPath))};
        (int Species,int Form)[] Wild(SwordShieldFormOptions? forms)
        {
            var r=SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(31,VisibleEncounters:true,HiddenEncounters:true){Forms=forms});
            var byLocation=r.Changes.GroupBy(c=>c.Location).ToArray();
            return byLocation.Where(g=>g.Any(c=>c.Field=="Forma")&&g.Any(c=>c.Field=="Especie")).Select(g=>(g.First(c=>c.Field=="Especie").After,g.First(c=>c.Field=="Forma").After)).ToArray();
        }
        var wild=Wild(new());
        check(wild.Length>20&&wild.All(m=>Safe(m.Species,m.Form)),"SwshForms_WildFormsArePresentAndSafe");
        check(Wild(new(true,false,false)).All(m=>!SwordShieldForms.IsRegional(m.Species,m.Form)),"SwshForms_WildWithoutRegionalForms");
        check(Wild(null).All(m=>m.Form==0),"SwshForms_WildOldRecipesKeepFormZero");

        // Events (statics and gifts); the three starters keep form 0.
        foreach(var section in new[]{SwordShieldDataSection.Statics,SwordShieldDataSection.Gifts})
        {
            string path=SwordShieldDataEditor.EventPath(section);var files=new Dictionary<string,byte[]>(StringComparer.Ordinal){[path]=File.ReadAllBytes(R(path))};
            if(section==SwordShieldDataSection.Gifts)files[SwordShieldGameplay.PlacementPath]=File.ReadAllBytes(R(SwordShieldGameplay.PlacementPath));
            (int Entry,int Species,int Form)[] Events(SwordShieldFormOptions? forms)
            {
                var r=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(31){Event=new(){Forms=forms}});
                var after=SwordShieldDataEditor.Read(section,r.Files().Aggregate(new Dictionary<string,byte[]>(files),(d,p)=>{d[p.Key]=p.Value;return d;}),personal);
                return after.GroupBy(c=>c.Entry).Where(g=>g.Any(c=>c.Field=="Forma")&&g.Any(c=>c.Field=="Especie")).Select(g=>(g.Key,g.First(c=>c.Field=="Especie").Value,g.First(c=>c.Field=="Forma").Value)).ToArray();
            }
            var events=Events(new());var original=Events(null);
            if(section==SwordShieldDataSection.Statics)
            {
                var story=SwordShieldDataEditor.Read(section,files,personal).Where(c=>c.Field=="Especie"&&c.Value is 888 or 889 or 890).ToArray();
                var kept=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(31){Event=new(){ProtectStoryLegends=true}});
                var old=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(31){Event=new()});
                check(story.Length>0&&!kept.Changes.Any(c=>story.Any(s=>s.Location==c.Location))&&old.Changes.Any(c=>story.Any(s=>s.Location==c.Location)),"SwshEvents_StoryLegendsProtectedOnlyWithTheOption");
            }
            check(events.All(e=>Safe(e.Species,e.Form)||original.Contains(e)),"SwshForms_"+section+"_FormsArePresentAndSafe");
            if(section==SwordShieldDataSection.Gifts)
            {
                var r=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(31){Event=new(){Forms=new(true,true,true)}});
                check(SwordShieldStarterModels.Gifts(r.Files()[path]).All(g=>g.Form==0),"SwshForms_StartersKeepFormZero");
            }
        }
    }
}
