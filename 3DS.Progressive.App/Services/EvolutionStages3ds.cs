using pk3DS.Core;
using pk3DS.Core.NDS;

namespace ThreeDS.Progressive.Services;

/// <summary>From which level each species of a 3DS game is to be expected, by the evolutions the project has now.</summary>
internal static class EvolutionStages3ds
{
    // Methods that ask for a level; Gen6 keeps it in the argument, Gen7 in a field of its own.
    private static readonly HashSet<int> ByLevel=[4,9,10,11,12,13,14,15,23,24,28,30,31,32,33];

    internal static NdsStages Read(GameConfig config,uint seed)=>
        new((config.Evolutions??throw new System.IO.InvalidDataException("El proyecto no tiene la tabla de evoluciones."))
            .Take(config.MaxSpeciesID+1).SelectMany((set,species)=>set.PossibleEvolutions.Where(e=>e.Method!=0&&e.Species<=config.MaxSpeciesID)
                .Select(e=>(species,e.Species,Level(config,e.Method,e.Argument,e.Level)))),seed);
    private static int? Level(GameConfig config,int method,int argument,int level)
    {
        int asked=config.Generation==7?level:ByLevel.Contains(method)?argument:0;
        return asked is >0 and <=100?asked:null;
    }
}
