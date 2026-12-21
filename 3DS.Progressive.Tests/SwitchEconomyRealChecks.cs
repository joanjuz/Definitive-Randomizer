using System.IO;
using pk3DS.Core.NX;

/// <summary>Shops and item prices with the 3DS choices on a real Sword/Shield extraction (read-only; not gameplay).</summary>
internal static class SwitchEconomyRealChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        string R(string relative)=>Path.Combine(root,"romfs",relative.Replace('/',Path.DirectorySeparatorChar));
        byte[] personal=File.ReadAllBytes(R(SwordShieldDataEditor.PersonalPath));
        var shops=new Dictionary<string,byte[]>(StringComparer.Ordinal){[SwordShieldDataEditor.ShopPath]=File.ReadAllBytes(R(SwordShieldDataEditor.ShopPath))};
        var rows=SwordShieldDataEditor.Read(SwordShieldDataSection.Shops,shops,personal);
        Dictionary<string,int> After(SwordShieldDataSection s,Dictionary<string,byte[]> files,SwordShieldDataOptions o)
        {var r=SwordShieldDataEditor.Randomize(s,files,personal,o);var d=new Dictionary<string,byte[]>(files);foreach(var p in r.Files())d[p.Key]=p.Value;return SwordShieldDataEditor.Read(s,d,personal).ToDictionary(c=>c.Key,c=>c.Value);}
        var all=After(SwordShieldDataSection.Shops,shops,new SwordShieldDataOptions(4){Shops=new()});
        check(rows.Where(c=>c.Value is >=55 and <=62).All(c=>all[c.Key]==c.Value)&&rows.Any(c=>c.Value is >=55 and <=62),"SwshShops_XItemsKept");
        check(rows.Where(c=>SwordShieldGameplay.IsAllowedItem(c.Value)&&c.Value is not (>=55 and <=62)).All(c=>all[c.Key]!=c.Value),"SwshShops_OthersRandomized");
        var unprotected=After(SwordShieldDataSection.Shops,shops,new SwordShieldDataOptions(4){Shops=new(ProtectX:false)});
        check(rows.Where(c=>c.Value is >=55 and <=62).Any(c=>unprotected[c.Key]!=c.Value),"SwshShops_XItemsRandomizedWhenUnprotected");
        var noCapsule=After(SwordShieldDataSection.Shops,shops,new SwordShieldDataOptions(4){Shops=new(Random:false,BanCapsule:true)});
        check(noCapsule.Values.All(v=>v!=645)&&rows.Where(c=>c.Value!=645).All(c=>noCapsule[c.Key]==c.Value)&&rows.Any(c=>c.Value==645),"SwshShops_AbilityCapsuleBanned");
        var randomNoCapsule=After(SwordShieldDataSection.Shops,shops,new SwordShieldDataOptions(8){Shops=new(BanCapsule:true)});
        check(randomNoCapsule.Values.All(v=>v!=645),"SwshShops_RandomNeverPicksTheCapsule");
        var special=SwordShieldShopClassification.SpecialShopIds(shops[SwordShieldDataEditor.ShopPath]).ToHashSet();
        var specialOnly=After(SwordShieldDataSection.Shops,shops,new SwordShieldDataOptions(4,SpecialShopsOnly:true){Shops=new()});
        check(rows.Where(c=>!special.Contains(c.Entry)).All(c=>specialOnly[c.Key]==c.Value)&&rows.Any(c=>special.Contains(c.Entry)&&specialOnly[c.Key]!=c.Value),"SwshShops_SpecialShopsOnly");

        var items=new Dictionary<string,byte[]>(StringComparer.Ordinal){[SwordShieldDataEditor.ItemPath]=File.ReadAllBytes(R(SwordShieldDataEditor.ItemPath))};
        var prices=SwordShieldDataEditor.Read(SwordShieldDataSection.Items,items,personal);var scaled=After(SwordShieldDataSection.Items,items,new SwordShieldDataOptions(1){Items=new(150)});
        check(prices.Where(c=>c.Field=="Precio").All(c=>scaled[c.Key]==Math.Clamp((int)(Math.Round(c.Value*1.5/10)*10),0,c.Max))&&prices.Where(c=>c.Field!="Precio").All(c=>scaled[c.Key]==c.Value),"SwshItems_PriceMultiplierRoundedToTen");
        check(prices.Where(c=>c.Field=="Precio"&&c.Value==0).All(c=>scaled[c.Key]==0),"SwshItems_FreeItemsKeptByDefault");
    }
}
