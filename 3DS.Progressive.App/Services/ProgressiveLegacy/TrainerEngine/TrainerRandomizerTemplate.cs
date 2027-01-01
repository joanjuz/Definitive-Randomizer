// Copied from pk3DS Progressive at 2a0db04. Original randomization logic; isolated app adapters.
#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ThreeDS.Progressive.Services.ProgressiveLegacy;

public enum TrainerMoveSource
{
    DontModify = 0,
    RandomizeAll = 1,
    LevelUpOnly = 2,
    Metronome = 3,
}

public sealed class TrainerRandomizerTemplate
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "Trainer randomizer template";
    public string Game { get; set; } = "ANY";
    public ProgressiveBSTTemplate ProgressiveBST { get; set; }
    public TrainerMoveSettingsTemplate MoveSettings { get; set; }
    public TrainerLevelCapsTemplate LevelCaps { get; set; }
    public TrainerMoveRulesTemplate TrainerMoveRules { get; set; }

    // Progressive Move Power: maximum power of trainer moves by final level. Absent in templates captured before it
    // existed (and when off with the initial table), so those templates keep their JSON and replay with the option off.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public pk3DS.Core.Randomizers.TrainerMovePowerSettings MovePower { get; set; }

    // Evolution stages by level and which trainers double battles are for. Absent when not used, as in every template captured before.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TrainerStageSettings Stages { get; set; }
}

public sealed class TrainerStageSettings
{
    /// <summary>A Pokémon below the level of its evolution is the one it comes from.</summary>
    public bool NoEarlyEvolutions { get; set; }
    /// <summary>From this level the first of a line of three is the second; 0 leaves it.</summary>
    public int MiddleLevel { get; set; }
    /// <summary>Double battles in 0: every trainer, 1: bosses, 2: bosses and important ones, 3: the rest.</summary>
    public int DoubleFor { get; set; }

    // What a whole team has to meet (TrainerTeamRules), and random natures and EVs of Gen7. Written only when used.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoRepeats { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool DiverseTypes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool LocalSpecies { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RivalStarter { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RandomNatures { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RandomEvs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ShuffleNames { get; set; }

    [JsonIgnore]
    public pk3DS.Core.Randomizers.TrainerTeamOptions Team => new(NoRepeats, DiverseTypes, LocalSpecies, RivalStarter);

    [JsonIgnore]
    public bool IsDefault => !NoEarlyEvolutions && MiddleLevel == 0 && DoubleFor == 0 && !Team.Active && !RandomNatures && !RandomEvs && !ShuffleNames;

    public bool Doubles(bool boss, bool important) => DoubleFor switch { 1 => boss, 2 => boss || important, 3 => !boss && !important, _ => true };

    /// <summary>The species by its level, or the same one. A line that has to be fully evolved by now is left as it is.</summary>
    public int Species(pk3DS.Core.NDS.NdsStages stages, int species, int level, bool final)
    {
        if (NoEarlyEvolutions && !final)
            species = stages.NotBefore(species, level);
        return MiddleLevel > 0 && level >= MiddleLevel ? stages.Middle(species) : species;
    }
}

public sealed class ProgressiveBSTTemplate
{
    public bool Enabled { get; set; } = true;
    public List<ProgressiveBSTTemplateRule> Ranges { get; set; } = [];
}

public sealed class ProgressiveBSTTemplateRule
{
    public int MinLevel { get; set; }
    public int MaxLevel { get; set; }
    public int MinBST { get; set; }
    public int MaxBST { get; set; }
    public bool FullRandom { get; set; }
}

public sealed class TrainerMoveSettingsTemplate
{
    public TrainerMoveSource Source { get; set; } = TrainerMoveSource.RandomizeAll;

    // Gen7 global Rules settings.
    // Nullable so older JSON templates do not silently overwrite the current UI.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RandomDoubleBattles { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DoubleBattleChance { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? MaxTrainerAI { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RandomHeldItems { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? BanBadItems { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ItemClause { get; set; }
    public bool BetterMovesets { get; set; }

    // When enabled, Better Movesets may also use compatible TMs/HMs from the
    // current ROM. When disabled, the pool is level-up-only up to current level.
    public bool BetterMovesetsIncludeTMs { get; set; }

    // Gen7 global Better Movesets category selectors.
    // Defaults preserve the behavior of older templates when BetterMovesets is enabled.
    public bool BetterMovesetsNormalTrainers { get; set; } = true;
    public bool BetterMovesetsImportantTrainers { get; set; } = true;
    public bool BetterMovesetsBosses { get; set; } = true;

    // Gen7 global Strong Stat settings.
    // Nullable fields preserve legacy templates that stored Strong Stat per trainer.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? StrongStat { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StrongStatTolerance { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? StrongStatNormalTrainers { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? StrongStatImportantTrainers { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? StrongStatBosses { get; set; }

    // Gen7 global Smart Items settings.
    public bool SmartItems { get; set; }
    public bool SmartItemsNormalTrainers { get; set; } = true;
    public bool SmartItemsImportantTrainers { get; set; } = true;
    public bool SmartItemsBosses { get; set; } = true;

    // 0 = Normal, 1 = Strong, 2 = Competitive.
    // Legacy single quality value. Kept so older trainer templates still load.
    public int SmartItemMode { get; set; } = 1;

    // -1 means: use the legacy SmartItemMode value.
    public int SmartItemModeNormalTrainers { get; set; } = -1;
    public int SmartItemModeImportantTrainers { get; set; } = -1;
    public int SmartItemModeBosses { get; set; } = -1;
    public bool ForceHighPower { get; set; }
    public int HighPowerLevel { get; set; } = 30;
    // Better Movesets chance for every level (rule "Any | 1 | 100 | chance | Better"); null keeps the
    // trainer_better_movesets.txt template, so older recipes and custom rules are unchanged.
    public int? BetterMovesetChance { get; set; }
    public bool NoFixedDamage { get; set; } = true;
    public bool EnsureDamagingMoves { get; set; } = true;
    public int DamagingMoveCount { get; set; } = 2;
    public bool EnsureSTABMoves { get; set; } = true;
    public int STABMoveCount { get; set; } = 1;
}

public sealed class TrainerLevelCapsTemplate
{
    public bool Enabled { get; set; } = true;
    public bool ApplyToPreviousTrainers { get; set; } = true;
    // Regular trainers follow the game's story chronology (WikiDex) instead of the caps by level (XY, ORAS, SM).
    // Null in templates captured before it existed: they replay with the caps by level.
    public bool? StoryScaling { get; set; }
    // Version of the story scaling: 2 is the X/Y chronology placed by evidence (XY.v2) with its team model. Null in templates
    // captured before it existed: they replay version 1, so older recipes keep their results.
    // The last version of each game (X/Y 3, the others 2) places every trainer where it can first be reached.
    public int? StoryScalingVersion { get; set; }
    // X/Y: power of the curve inside each story window. Null in templates captured before it was saved: they replay the
    // historical 1.6, the only value those recipes could use.
    public decimal? CurvePower { get; set; }
    public int PreviousTrainerGap { get; set; } = 2;
    // P2.2-F, Gen7 (SM, USUM): story guard of Important/Boss trainers placed by the story (never more than PreviousTrainerGap below
    // their original ace, always below the cap of the window after their own) and, in USUM, Totem milestones read from the project's
    // static levels without Ultra Necrozma. Null in templates captured before it existed (and when off): they keep their results.
    // XY and ORAS ignore it.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? StoryGuard { get; set; }
    public bool ResetUnlistedTrainers { get; set; } = true;
    public List<TrainerLevelCapTemplateEntry> Trainers { get; set; } = [];
}

public sealed class TrainerLevelCapTemplateEntry
{
    public int TrainerID { get; set; }
    public bool Use { get; set; } = true;

    // 0 means dynamic Ace. In USUM main story, trainer randomization resolves
    // it from the audited story position; unmapped/postgame rows fall back to
    // the globally scaled ace. CurrentAceLevel remains persisted for compatibility/imports.
    public int LevelCap { get; set; }
    public int CurrentAceLevel { get; set; }

    // Per-trainer Level Caps option: reduce this team to at most 3 Pokémon.
    public bool NerfTeam { get; set; }

    // Per-trainer Level Caps option: six Pokémon for this team. Not written when off: earlier templates keep their text.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SixTeam { get; set; }

    public bool Mega { get; set; }
    public bool ZMove { get; set; }
}

public sealed class TrainerMoveRulesTemplate
{
    public bool ResetUnlistedTrainers { get; set; } = true;
    public List<TrainerMoveRuleTemplateEntry> Trainers { get; set; } = [];
}

public sealed class TrainerMoveRuleTemplateEntry
{
    public int TrainerID { get; set; }
    public bool Use { get; set; } = true;
    public int MinMovePower { get; set; }
    public bool StrongStat { get; set; }
    public int MixedTolerance { get; set; } = 15;
    public bool AllowStatusMoves { get; set; } = true;
    public bool BetterMovesets { get; set; } = true;
    public bool SmartItems { get; set; } = true;
    public int EVs { get; set; } = -1;
}

public sealed class TrainerTemplateApplyResult
{
    public int LevelCapsApplied { get; set; }
    public int MoveRulesApplied { get; set; }
    public List<int> UnknownLevelCapTrainerIDs { get; } = [];
    public List<int> UnknownMoveRuleTrainerIDs { get; } = [];
}

public static class TrainerRandomizerTemplateFile
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    private static readonly Dictionary<string, TrainerRandomizerTemplate> CurrentTemplates =
        new(StringComparer.OrdinalIgnoreCase);

    public static string TemplateDirectory => CustomBalanceTemplates.GetTemplateDirectory();

    public static void SetCurrent(TrainerRandomizerTemplate template, string currentGame)
    {
        Validate(template, currentGame);
        CurrentTemplates[NormalizeGame(currentGame)] = Clone(template);
    }

    public static bool TryGetCurrent(string currentGame, out TrainerRandomizerTemplate template)
    {
        if (CurrentTemplates.TryGetValue(NormalizeGame(currentGame), out var current))
        {
            template = Clone(current);
            return true;
        }

        template = null;
        return false;
    }

    public static void ClearCurrent(string currentGame = null)
    {
        if (string.IsNullOrWhiteSpace(currentGame))
        {
            CurrentTemplates.Clear();
            return;
        }

        CurrentTemplates.Remove(NormalizeGame(currentGame));
    }

    public static TrainerRandomizerTemplate Load(string path, string currentGame)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Template path is empty.", nameof(path));

        string json = File.ReadAllText(path);
        var template = JsonSerializer.Deserialize<TrainerRandomizerTemplate>(json, JsonOptions)
            ?? throw new InvalidDataException("The template file is empty or invalid.");

        Validate(template, currentGame);
        return template;
    }

    public static void Save(string path, TrainerRandomizerTemplate template, string currentGame)
    {
        Validate(template, currentGame);

        string folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(folder))
            Directory.CreateDirectory(folder);

        File.WriteAllText(path, JsonSerializer.Serialize(template, JsonOptions));
    }

    public static TrainerTemplateApplyResult ApplyTrainerRules(
        TrainerRandomizerTemplate template,
        IList<TrainerLevelCapRule> levelCapRules,
        IList<TrainerMoveRule> moveRules,
        int trainerCount = 0)
    {
        var result = new TrainerTemplateApplyResult();

        // The lists only bring Important trainers and Bosses. An ordinary one joins them when the template asks something of it.
        var asked = (template.LevelCaps?.Trainers ?? []).Where(e => e.Use).Select(e => e.TrainerID)
            .Concat((template.TrainerMoveRules?.Trainers ?? []).Where(e => e.Use || e.EVs >= 0).Select(e => e.TrainerID));
        foreach (int id in asked.Where(id => id > 0 && id < trainerCount).Distinct().ToArray())
        {
            if (levelCapRules.All(r => r.TrainerID != id))
                levelCapRules.Add(new TrainerLevelCapRule { Enabled = false, TrainerID = id, Group = TrainerLevelCapRule.Regular, Trainer = "#" + id });
            if (moveRules.All(r => r.TrainerID != id))
                moveRules.Add(new TrainerMoveRule { Enabled = false, TrainerID = id, Group = TrainerLevelCapRule.Regular, Trainer = "#" + id });
        }

        if (template.LevelCaps is not null)
        {
            var section = template.LevelCaps;
            if (section.ResetUnlistedTrainers)
            {
                foreach (var rule in levelCapRules)
                    rule.Enabled = false;
            }

            var byID = levelCapRules.ToDictionary(r => r.TrainerID);
            foreach (var entry in section.Trainers ?? [])
            {
                if (!byID.TryGetValue(entry.TrainerID, out var rule))
                {
                    result.UnknownLevelCapTrainerIDs.Add(entry.TrainerID);
                    continue;
                }

                rule.Enabled = entry.Use;
                rule.LevelCap = entry.LevelCap;
                rule.NerfTeam = entry.NerfTeam;
                rule.SixTeam = entry.SixTeam;
                rule.GuaranteeMega = entry.Mega;
                rule.GuaranteeZMove = entry.ZMove;
                result.LevelCapsApplied++;
            }
        }

        if (template.TrainerMoveRules is not null)
        {
            var section = template.TrainerMoveRules;
            if (section.ResetUnlistedTrainers)
            {
                foreach (var rule in moveRules)
                    rule.Enabled = false;
            }

            var byID = moveRules.ToDictionary(r => r.TrainerID);
            foreach (var entry in section.Trainers ?? [])
            {
                if (!byID.TryGetValue(entry.TrainerID, out var rule))
                {
                    result.UnknownMoveRuleTrainerIDs.Add(entry.TrainerID);
                    continue;
                }

                rule.Enabled = entry.Use;
                rule.MinMovePower = entry.MinMovePower;
                rule.UseStrongestAttackStat = entry.StrongStat;
                rule.MixedTolerance = entry.MixedTolerance;
                rule.AllowStatusMoves = entry.AllowStatusMoves;
                rule.BetterMovesets = entry.BetterMovesets;
                rule.SmartItems = entry.SmartItems;
                rule.OverrideEVs = entry.EVs;
                result.MoveRulesApplied++;
            }
        }

        return result;
    }

    public static void Validate(TrainerRandomizerTemplate template, string currentGame)
    {
        if (template.Version != 1)
            throw new InvalidDataException($"Unsupported trainer template version {template.Version}. Expected version 1.");

        string wantedGame = NormalizeGame(template.Game);
        string actualGame = NormalizeGame(currentGame);
        if (wantedGame.Length != 0 && wantedGame != "ANY" && wantedGame != actualGame)
            throw new InvalidDataException($"This template is for {template.Game}, but the current game is {currentGame}.");

        if (template.ProgressiveBST is not null)
        {
            var ranges = template.ProgressiveBST.Ranges ?? [];
            if (template.ProgressiveBST.Enabled && ranges.Count == 0)
                throw new InvalidDataException("Progressive BST is enabled, but the template has no BST ranges.");

            foreach (var range in ranges)
            {
                if (range.MinLevel < 1 || range.MaxLevel > 100 || range.MinLevel > range.MaxLevel)
                    throw new InvalidDataException("Invalid Progressive BST level range. Levels must be between 1 and 100 and may not be reversed.");

                if (!range.FullRandom && (range.MinBST < 1 || range.MaxBST > 999 || range.MinBST > range.MaxBST))
                    throw new InvalidDataException("Invalid Progressive BST value range. BST must be between 1 and 999 and may not be reversed.");
            }

            var sorted = ranges.OrderBy(r => r.MinLevel).ToList();
            for (int i = 1; i < sorted.Count; i++)
            {
                if (sorted[i].MinLevel <= sorted[i - 1].MaxLevel)
                    throw new InvalidDataException("Progressive BST ranges overlap.");
            }
        }

        if (template.MovePower is not null)
        {
            var errors = template.MovePower.Validate();
            if (errors.Count != 0)
                throw new InvalidDataException("Invalid Progressive Move Power table: " + string.Join(" ", errors));
        }

        if (template.Stages is { } stages && (stages.MiddleLevel is < 0 or > 100 || stages.DoubleFor is < 0 or > 3))
            throw new InvalidDataException("Stages: MiddleLevel must be between 0 and 100, and DoubleFor between 0 and 3.");

        if (template.MoveSettings is not null)
        {
            var moves = template.MoveSettings;
            if (!Enum.IsDefined(moves.Source))
                throw new InvalidDataException("Invalid move source in template.");

            if (moves.DoubleBattleChance is < 0 or > 100)
                throw new InvalidDataException("DoubleBattleChance must be between 0 and 100.");
            if (moves.HighPowerLevel < 1 || moves.HighPowerLevel > 100)
                throw new InvalidDataException("HighPowerLevel must be between 1 and 100.");
            if (moves.DamagingMoveCount < 0 || moves.DamagingMoveCount > 4)
                throw new InvalidDataException("DamagingMoveCount must be between 0 and 4.");
            if (moves.STABMoveCount < 0 || moves.STABMoveCount > 4)
                throw new InvalidDataException("STABMoveCount must be between 0 and 4.");

            if (moves.StrongStatTolerance is < 0 or > 255)
                throw new InvalidDataException("StrongStatTolerance must be between 0 and 255.");
            if (moves.BetterMovesetChance is < 0 or > 100)
                throw new InvalidDataException("BetterMovesetChance must be between 0 and 100.");

            if (moves.SmartItemMode < 0 || moves.SmartItemMode > 2)
                throw new InvalidDataException("SmartItemMode must be 0 (Normal), 1 (Strong), or 2 (Competitive).");

            if (moves.SmartItemModeNormalTrainers < -1 || moves.SmartItemModeNormalTrainers > 2)
                throw new InvalidDataException("SmartItemModeNormalTrainers must be -1 (legacy), 0 (Normal), 1 (Strong), or 2 (Competitive).");
            if (moves.SmartItemModeImportantTrainers < -1 || moves.SmartItemModeImportantTrainers > 2)
                throw new InvalidDataException("SmartItemModeImportantTrainers must be -1 (legacy), 0 (Normal), 1 (Strong), or 2 (Competitive).");
            if (moves.SmartItemModeBosses < -1 || moves.SmartItemModeBosses > 2)
                throw new InvalidDataException("SmartItemModeBosses must be -1 (legacy), 0 (Normal), 1 (Strong), or 2 (Competitive).");
        }

        if (template.LevelCaps is not null)
        {
            var caps = template.LevelCaps;
            if (caps.PreviousTrainerGap < 0 || caps.PreviousTrainerGap > 20)
                throw new InvalidDataException("PreviousTrainerGap must be between 0 and 20.");
            if (caps.StoryScalingVersion is not null and not (1 or 2 or 3))
                throw new InvalidDataException("StoryScalingVersion must be 1, 2 or 3.");
            if (caps.CurvePower is not null and (< 0.5m or > 4m))
                throw new InvalidDataException("CurvePower must be between 0.5 and 4.");

            var entries = caps.Trainers ?? [];
            if (entries.Any(e => e.TrainerID <= 0))
                throw new InvalidDataException("Level Cap trainer IDs must be greater than 0.");
            if (entries.Any(e => e.LevelCap < 0 || e.LevelCap > 100))
                throw new InvalidDataException("Level caps must be 0 (use current ace) or between 1 and 100.");
            if (entries.Any(e => e.CurrentAceLevel < 0 || e.CurrentAceLevel > 100))
                throw new InvalidDataException("CurrentAceLevel must be between 0 and 100.");
            if (entries.GroupBy(e => e.TrainerID).Any(g => g.Count() > 1))
                throw new InvalidDataException("Duplicate trainer IDs found in Level Caps.");
        }

        if (template.TrainerMoveRules is not null)
        {
            var entries = template.TrainerMoveRules.Trainers ?? [];
            if (entries.Any(e => e.TrainerID <= 0))
                throw new InvalidDataException("Move Rule trainer IDs must be greater than 0.");
            if (entries.Any(e => e.MinMovePower < 0 || e.MinMovePower > 250))
                throw new InvalidDataException("MinMovePower must be between 0 and 250.");
            if (entries.Any(e => e.MixedTolerance < 0 || e.MixedTolerance > 255))
                throw new InvalidDataException("MixedTolerance must be between 0 and 255.");
            if (entries.Any(e => e.EVs < -1 || e.EVs > 252))
                throw new InvalidDataException("EVs must be -1 (off) or between 0 and 252.");
            if (entries.GroupBy(e => e.TrainerID).Any(g => g.Count() > 1))
                throw new InvalidDataException("Duplicate trainer IDs found in Trainer Move Rules.");
        }
    }

    private static TrainerRandomizerTemplate Clone(TrainerRandomizerTemplate template)
    {
        string json = JsonSerializer.Serialize(template, JsonOptions);
        return JsonSerializer.Deserialize<TrainerRandomizerTemplate>(json, JsonOptions)
            ?? throw new InvalidDataException("Could not clone trainer template.");
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static string NormalizeGame(string game)
    {
        if (string.IsNullOrWhiteSpace(game))
            return string.Empty;

        return new string(game.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
    }
}
