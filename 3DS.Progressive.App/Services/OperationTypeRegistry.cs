using System.Globalization;

namespace ThreeDS.Progressive.Services;

internal sealed record OperationType(string Id,string Kind,int AlgorithmVersion=1)
{
    internal string Algorithm=>Id+"@"+AlgorithmVersion.ToString(CultureInfo.InvariantCulture);
    /// <summary>True for this version or an earlier one; a later one was written by a newer application.</summary>
    internal bool Knows(string? algorithm)=>algorithm is not null&&algorithm.StartsWith(Id+"@",StringComparison.Ordinal)&&
        int.TryParse(algorithm.AsSpan(Id.Length+1),NumberStyles.None,CultureInfo.InvariantCulture,out int version)&&version>=1&&version<=AlgorithmVersion&&
        algorithm==Id+"@"+version.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Single registry of the operation types that the history extension can describe.</summary>
internal static class OperationTypeRegistry
{
    internal const string Random="random",Deterministic="deterministic",FixedValues="fixed-values",MapEdit="map-edit",NativePatch="native-patch";
    private static readonly Dictionary<string,OperationType> Types=Build(
        (Random,["moves.randomize","personal.randomize","evolutions.customize","evolutions.randomize","evolutions.every-level","egg-moves.randomize","level-up-moves.randomize",
            "trainers.randomize","machines.randomize","tutors.randomize","shops.randomize","trades.randomize","statics.randomize","field-items.randomize",
            "encounters.randomize","pickup.randomize","type-chart.randomize","statics.totem-bst","text.randomize","garc.shuffle","template.authored","global-template.apply"]),
        (Deterministic,["machines.compatibility","tutors.compatibility","shops.presets","machines.presets","tutors.presets",
            "statics.totem-level-caps","statics.gift-baseline","records.without-megas","moves.metronome","level-up-moves.metronome","level-up-moves.pre-evolutions","evolutions.remove-trade","personal.modify","personal.ban-traps","template.csv","template.stats"]),
        (FixedValues,["record.edit","resource.replace","text.edit","local.restore","analysis.values"]),
        (MapEdit,["map.npc-view","map.restore","map.catch-zone","map.visible-grass","map.nurse","map.npc-move","map.move-reminder","map.trainer-facing"]),
        (NativePatch,["trades.accept-any","patch.nature-mints-icons","patch.catch-zones","patch.move-relearner","patch.mega-unlock","patch.trainer-classes","patch.cro-recipes","patch.player-level-caps","patch.nature-mints","patch.persistent-items","patch.rare-candy","patch.code-tweaks","patch.disguise","patch.multitype",
            "patch.alpha-system","patch.mega-ability-sync","patch.o-power","patch.shiny-rate","patch.gen7-adjustments","patch.cro-integrity"]));
    private static Dictionary<string,OperationType> Build(params (string Kind,string[] Ids)[] groups)=>
        groups.SelectMany(g=>g.Ids.Select(id=>new OperationType(id,g.Kind))).ToDictionary(t=>t.Id,StringComparer.Ordinal);
    internal static IReadOnlyCollection<OperationType> All=>Types.Values;
    internal static OperationType? Find(string? id)=>id is not null&&Types.TryGetValue(id,out var type)?type:null;
    internal static OperationType Get(string id)=>Find(id)??throw new ArgumentException("Tipo de operación no registrado: "+id,nameof(id));
}
