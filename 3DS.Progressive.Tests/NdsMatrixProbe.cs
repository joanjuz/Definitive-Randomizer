using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services.Nds;

/// <summary>
/// <c>--nds-matrix-single &lt;ROM&gt; &lt;salida .nds nueva&gt;</c>: every DS randomizer once with fixed seeds, stacked and exported. Two builds that
/// write the same ROM generate the same game. The source ROM is only read.
/// </summary>
internal static class NdsMatrixProbe
{
    internal static IEnumerable<(string Name,NdsSection? Section,Func<NdsProject,NdsPreview> Preview)> Steps(uint seed)
    {
        yield return ("Pokémon",NdsSection.Pokemon,p=>p.PreviewData("Pokémon",NdsSection.Pokemon,new(seed){Stats=NdsStatsMode.Vary,Types=true,Abilities=true,BanTrapAbilities=true,StandardizeGrowth=true,WildHeldItems=true}));
        yield return ("Movimientos",NdsSection.Moves,p=>p.PreviewData("Movimientos",NdsSection.Moves,new(seed+1){MovePower=true,MoveTypes=true,MovePp=true}));
        yield return ("Level Up",NdsSection.Learnsets,p=>p.PreviewData("Level Up",NdsSection.Learnsets,new(seed+2){Learnsets=NdsLearnsetMode.Random,StartWithFour=true}));
        yield return ("Movimientos huevo",NdsSection.EggMoves,p=>p.PreviewData("Huevo",NdsSection.EggMoves,new(seed+3){EggMoves=NdsLearnsetMode.Random}));
        yield return ("Evoluciones",NdsSection.Evolutions,p=>p.PreviewData("Evoluciones",NdsSection.Evolutions,new(seed+4){RandomEvolutions=true,RemoveTradeEvolutions=true}));
        yield return ("Compatibilidad MT",NdsSection.Machines,p=>p.PreviewData("MT",NdsSection.Machines,new(seed+5){Machines=NdsMachineMode.TypeBased}));
        yield return ("Tutores",NdsSection.Tutors,p=>p.PreviewData("Tutores",NdsSection.Tutors,new(seed+6){Tutors=NdsMachineMode.Random}));
        yield return ("Movimientos de tutor",NdsSection.MoveLists,p=>p.PreviewData("Lista",NdsSection.MoveLists,new(seed+7){RandomTmMoves=true,RandomTutorMoves=true}));
        yield return ("Salvajes",NdsSection.Encounters,p=>p.PreviewRandom("Salvajes",new(seed+8){Wild=Gen5SpeciesMode.SimilarBst,UniqueWildPerTable=true}));
        yield return ("Entrenadores",NdsSection.Trainers,p=>p.PreviewTrainers("Entrenadores",new(seed+9){Trainers=Gen5SpeciesMode.Random,TrainerLevelPercent=10,ForceFullyEvolvedLevel=45,TypeThemedTrainers=true},
            new(seed+10){MinTeamSize=3,Moves=NdsTrainerMoveMode.Better,Items=NdsTrainerItemMode.Smart,MaxIvs=true}));
        yield return ("Iniciales",NdsSection.Starters,p=>p.PreviewRandom("Iniciales",new(seed+11){Starters=Gen5StarterMode.Random,ThreeStageStarters=true}));
        yield return ("Estáticos",NdsSection.Statics,p=>p.PreviewData("Estáticos",NdsSection.Statics,new(seed+12){Statics=NdsStaticMode.Random,StaticLegendToLegend=true}));
        yield return ("Intercambios",NdsSection.Trades,p=>p.PreviewData("Intercambios",NdsSection.Trades,new(seed+13){TradeGiven=true,TradeRequested=true,TradeItems=true}));
        yield return ("Objetos de campo",NdsSection.FieldItems,p=>p.PreviewRandom("Objetos",new(seed+14){FieldItems=Gen5ItemMode.Random}));
        yield return ("Tiendas",NdsSection.Shops,p=>p.PreviewRandom("Tiendas",new(seed+15){Shops=Gen5ItemMode.Random}));
    }

    /// <summary>Applies every step the ROM supports; the others are named with their reason.</summary>
    internal static void Randomize(NdsProject project,uint seed)
    {
        foreach(var (name,section,preview) in Steps(seed))
        {
            if(section is {} s&&project.SectionProblem(s) is {} problem){Console.WriteLine($"{name}: {problem}");continue;}
            var made=preview(project);project.Apply(made);Console.WriteLine($"{name}: {made.Result.Changes.Count} cambios");
        }
    }
    internal static string Sha(string file){using var stream=File.OpenRead(file);return Convert.ToHexString(SHA256.HashData(stream));}

    internal static void Single(string rom,string output)
    {
        if(File.Exists(output))throw new IOException("Use a new output file.");
        string before=Sha(rom);
        using(var project=NdsProject.Open(rom,true)){Console.WriteLine(project.Game+(project.IsRomhack?" · romhack":""));Randomize(project,20261223);project.Export(output);}
        if(Sha(rom)!=before)throw new InvalidDataException("The source ROM changed.");
        Console.WriteLine("SHA-256 "+Sha(output));
    }
}
