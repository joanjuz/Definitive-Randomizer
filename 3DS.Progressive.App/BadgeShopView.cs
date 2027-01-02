using System.IO;
using System.Windows.Controls;
using pk3DS.Core.BDSP;
using ThreeDS.Progressive.Services;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>
/// What the shops of a 3DS game sell by badges or trials. It is the shop template that adds products to those counters, with the groups already
/// made: the history, the profiles and the Batch keep it as that template.
/// </summary>
internal sealed class BadgeShopView:UserControl
{
    private readonly GameProjectSession _project;
    private readonly Func<Task> _back;
    internal MechanicView? Page{get;private set;}
    internal BadgeShopView(GameProjectSession project,Action back){_project=project;_back=()=>{back();return Task.CompletedTask;};Show(null);}

    internal static bool Supports(GameProjectSession project)=>project.Generation is 6 or 7;

    /// <summary>The groups of a game: only what it has and sells for a price, and the mints when they are installed.</summary>
    internal static IReadOnlyList<BdspBadgeShop.Group> Groups(GameProjectSession project)
    {
        var priced=ItemPrices.Buyable(project.GameConfiguration);int[] mints=[];
        if(project.Generation==7){if(project.MintItems.Inspect().Available)mints=[..UsumMintItemPolicy.Ids.Order()];}
        else if(new Gen6MintItemPolicy(project).Inspect().Available)mints=[..Gen6MintRuntimeDependencies.Capture(project).Map.Items.Select(m=>m.ItemId)];
        BdspBadgeShop.Group[] all=[BdspBadgeShop.Groups[0],
            new(project.Generation==7?"Piedras Día, Noche, Alba, Hielo y Oval":"Piedras Día, Noche, Alba y Oval",[107,108,109,..project.Generation==7?(int[])[849]:[],110],4),
            BdspBadgeShop.Groups[2] with{Items=[..BdspBadgeShop.Groups[2].Items,646,647]},new("Mentas",mints,6)];
        return [..all.Select(g=>g with{Items=[..g.Items.Where(i=>i<project.ItemNames.Count&&(mints.Contains(i)||priced(i)))]}).Where(g=>g.Items.Count>0)];
    }
    internal static IReadOnlyList<int[]> Stages(GameProjectSession project)
    {
        int count=AuthoredTemplate.ProgressionStageCount(project);
        return project.Generation==6?[..new GameMart6Service(project).ReadAllItems().Take(count)]:[..new GameMartService(project).RegularShops.Take(count).Select(s=>s.Rows.Select(r=>r.ItemId).ToArray())];
    }
    internal static string? Sold(GameProjectSession project)=>BdspBadgeShop.Sold(Stages(project),Groups(project));

    /// <summary>The template that sells those groups from those badges, or null when they already do.</summary>
    internal static AuthoredTemplate? Additions(GameProjectSession project,string wanted)
    {
        var groups=Groups(project);int[] badges=BdspBadgeShop.Parse(wanted,groups);var stages=Stages(project);var template=AuthoredTemplate.Create(project,"Shops");
        foreach(var (group,badge) in groups.Zip(badges))foreach(int item in group.Items)
        {
            int now=BdspBadgeShop.From(stages,item);if(now==badge)continue;
            if(now>=0&&(badge<0||badge>now))throw new ArgumentException("«"+group.Name+"» ya se vende. Para venderlo más tarde o quitarlo, deshaz la operación en el Historial o edita Tiendas.");
            if(badge>=stages.Count)throw new ArgumentException("El juego no tiene tantas etapas de tienda.");
            if(badge>=0)template.Rows.Add(new(){["Stage"]=badge.ToString(),["Item"]=item.ToString()});
        }
        return template.Rows.Count==0?null:template;
    }
    internal static string Apply(GameProjectSession project,string wanted)
    {
        if(Additions(project,wanted) is not {} template)return "Las tiendas ya venden eso.";
        var outcome=new TemplateGame3ds(project).Run(template,0,true);return outcome.Changes.Count+" cambios en las tiendas. Quedan en el Historial y se incluyen al reconstruir la ROM.";
    }

    private void Show(string? message)
    {
        bool trials=_project.Generation==7;
        try
        {
            string? now=Sold(_project);var groups=Groups(_project);
            Page=new(new("Prices","Tienda por medallas",Description(_project),v=>BdspMechanics.BadgeShop(v,now,groups,_project.ItemNames,
                "Conservan su precio. Las tiendas especiales y las de BP no cambian."+(groups.Any(g=>g.Name=="Mentas")?"":" Si instalas las mentas en Mecánicas, también aparecen aquí."),
                [..Enumerable.Range(0,AuthoredTemplate.ProgressionStageCount(_project))],trials)),[],o=>{string done=Apply(_project,o.BadgeShop!);Show(done);return done;},_back,message);
            Content=Page;
        }
        catch(Exception e)when(e is IOException or InvalidDataException or NotSupportedException){Page=null;Content=new Border{Padding=new System.Windows.Thickness(24,0,24,0),Child=MechanicView.Soft("Tienda por medallas no disponible: "+MechanicView.Problem(e),24)};}
    }
    internal static string Description(GameProjectSession project)=>project.Generation==7?"Vende piedras, objetos evolutivos y mentas en los Centros Pokémon según las pruebas que hayas superado.":"Vende piedras, objetos evolutivos y mentas en las tiendas según tus medallas.";
}
