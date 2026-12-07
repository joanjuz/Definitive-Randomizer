using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// The application layer's single place that creates the random source of a main randomization started in an editor:
/// Pokémon (Personal), moves, evolutions, egg moves, Level Up moves, trainers and wild encounters.
/// <list type="bullet">
/// <item>A direct action of the editor is a new operation: a new <c>dr-seed-1</c> master and a new operation identity, created
/// before anything is drawn. The services run inside its <see cref="RngContext.Scope"/> and only consume it.</item>
/// <item>A replay of a recipe, a template, a profile or Batch (<see cref="HistoryCapture.IsSuppressed"/>) keeps the
/// <c>legacy-int32</c> seed it always created and its shared flow: it is not a new editor operation.</item>
/// </list>
/// </summary>
internal static class OperationSeeds
{
    /// <summary>Whether a direct editor action is running now, the only case that receives <c>dr-seed-1</c> seeds.</summary>
    internal static bool Applies=>!HistoryCapture.IsSuppressed;
    /// <summary>A new operation of the editor: fresh master, its own identity, no Batch ROM index.</summary>
    internal static RngContext NewOperation()=>RngContext.ForOperation(DrSeed.NewMaster(),Guid.NewGuid());
    /// <summary>A new operation for a direct editor action; null for a replay, which keeps creating its own legacy seed.</summary>
    internal static RngContext? ForEditor()=>Applies?NewOperation():null;
}
