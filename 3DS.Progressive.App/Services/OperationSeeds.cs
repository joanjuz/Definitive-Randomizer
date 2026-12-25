using System.Security.Cryptography;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// The application layer's single place that creates the random source of a randomization started in an editor: the main
/// ones (Pokémon, moves, evolutions, egg moves, Level Up moves, trainers and wild encounters) and the secondary ones (statics,
/// trades, shops, TM/HM, tutors, Pickup, field items, Totem BST and the grass of a catch zone).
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
    internal static RngContext NewOperation()=>Fixed is {} master?RngContext.ForOperation(master,new Guid(1,2,3,4,5,6,7,8,9,10,11)):RngContext.ForOperation(DrSeed.NewMaster(),Guid.NewGuid());
    /// <summary>Test hook: every new operation of the editors gets this master, so two previews differ only by their options.</summary>
    internal static ulong? Fixed {get;set;}
    /// <summary>A new operation for a direct editor action; null for a replay, which keeps creating its own legacy seed.</summary>
    internal static RngContext? ForEditor()=>Applies?NewOperation():null;
    /// <summary>
    /// The random source of a secondary editor whose engine draws from its own local generator: a new operation for a direct
    /// action; for a replay, the new <c>legacy-int32</c> seed it always created.
    /// </summary>
    internal static RngContext ForLocalEditor()=>ForEditor()??RngContext.Legacy(RandomNumberGenerator.GetInt32(int.MaxValue),RngContext.LocalRandom);
    /// <summary>
    /// <see cref="ForLocalEditor()"/> when the chosen options draw; an action whose options draw nothing keeps the unused legacy seed
    /// it always had and receives no <c>dr-seed-1</c> operation.
    /// </summary>
    internal static RngContext ForLocalEditor(bool draws)=>draws?ForLocalEditor():RngContext.Legacy(RandomNumberGenerator.GetInt32(int.MaxValue),RngContext.LocalRandom);
    /// <summary>
    /// The isolation a local-generator draw needs: the scope of a <c>dr-seed-1</c> operation (its record requires one), nothing
    /// for a legacy seed, whose local generator shares no state and keeps running as it always did.
    /// </summary>
    internal static IDisposable? Isolate(RngContext rng)=>rng.Scheme==RngContext.LegacyScheme?null:rng.Scope();
    /// <summary>
    /// The same operation prepared again (an editor that rebuilds its preview without drawing a new seed): the same identity and
    /// seeds, with the streams recorded anew, so a step left out of the new preview no longer appears as used.
    /// </summary>
    internal static RngContext Again(RngContext rng)=>rng.Scheme==RngContext.LegacyScheme?RngContext.Legacy(rng.Seed32,rng.Isolation):
        rng.Mode==RngContext.ExplicitMode?RngContext.Reproduce(rng.Describe()):RngContext.ForOperation(rng.Master!.Value,rng.OperationKey!.Value,rng.Rom);
}
