using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>The choice of story chronology, the same field in every game. New settings start with the latest one.</summary>
internal static class StoryVersions
{
    private const string First="La anterior (plantillas antiguas)",Access="Por accesibilidad: cada entrenador, en el primer punto de la historia en que puedes llegar a él";
    internal static EditorField Field(string key,string game,int? value=null)
    {
        int last=TrainerStoryProfile.LatestVersion(game);
        MoveChoice[] choices=last==3?[new(1,First),new(2,"Kalos V2 (orden de la guía)"),new(3,Access)]:[new(1,First),new(2,Access)];
        return new(key,"Cronología de la historia",Math.Clamp(value??last,1,last),1,last,choices);
    }
    /// <summary>What a recipe stores: nothing for the first chronology, so the recipes that use it keep their bytes.</summary>
    internal static int Of(int value)=>value>=2?value:0;
}
