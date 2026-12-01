using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace pk3DS.WinForms;

/// <summary>
/// Ordered recipes (ProgressiveApp.Sequence, version 1; contract in docs/3ds-progressive/HISTORIAL_PORTABLE_TEMPLATES.md).
/// Each step runs through the unchanged executor of its generation on the same staged project, one after another:
/// an «operations» step runs only its operations (the final phase of manual edits); the «actions» step runs the recipe's
/// actions with the fixed technical order of the engine and the operations that belong to the base recipe.
/// A recipe without a sequence runs exactly as before.
/// </summary>
internal static class BatchSequenceExecutor
{
    internal const string Marker = "recipe.ordered-sequence";
    private const string Manual = "manual-edits.apply";

    internal static void Execute(GlobalRandomizationTemplate template, Action<GlobalRandomizationTemplate> run)
    {
        var root = JsonNode.Parse(JsonSerializer.Serialize(template))!.AsObject();
        if (root["ProgressiveApp"]?["Sequence"] is not JsonObject sequence) { run(template); return; }
        if (sequence["Version"]?.GetValue<int>() != 1 || sequence["Steps"] is not JsonArray steps)
            throw new NotSupportedException("Versión de secuencia de receta no admitida.");
        var listed = steps.Where(s => s?["Kind"]?.GetValue<string>() == "operations")
            .SelectMany(s => s!["Keys"]!.AsArray().Select(k => k!.GetValue<string>())).ToHashSet(StringComparer.Ordinal);
        int index = 0;
        foreach (var step in steps)
        {
            index++;
            BatchRuntime.Log($"Receta ordenada · paso {index}/{steps.Count} · {step?["Kind"]?.GetValue<string>()}");
            run(Segment(root, step!.AsObject(), listed));
        }
    }

    private static GlobalRandomizationTemplate Segment(JsonObject root, JsonObject step, HashSet<string> listed)
    {
        var copy = (JsonObject)root.DeepClone();
        var app = copy["ProgressiveApp"]!.AsObject();
        app.Remove("Sequence");
        var manual = app["ManualEdits"] as JsonObject;
        var operations = manual?["Operations"] as JsonArray ?? new JsonArray();
        if (step["Kind"]?.GetValue<string>() == "operations")
        {
            var byKey = operations.OfType<JsonObject>().ToDictionary(o => o["Key"]!.GetValue<string>(), StringComparer.Ordinal);
            var chosen = step["Keys"]!.AsArray().Select(k => byKey[k!.GetValue<string>()].DeepClone()).ToArray();
            // Only the operations of this step: no engine action, no other recipe node runs here.
            copy["ProgressiveApp"] = new JsonObject
            {
                ["ManualEdits"] = new JsonObject
                {
                    ["Version"] = manual!["Version"]!.DeepClone(), ["Game"] = manual["Game"]!.DeepClone(), ["Generation"] = manual["Generation"]!.DeepClone(),
                    ["Entries"] = new JsonArray(), ["Operations"] = new JsonArray(chosen), ["MissingHistoryPayloads"] = new JsonArray(),
                },
            };
            copy["Trainer"] = null; copy["Wild"] = null; copy["LevelCaps"] = null;
            copy["Actions"] = new JsonArray(new JsonObject { ["Id"] = Manual, ["Parameters"] = new JsonObject() });
        }
        else
        {
            var actions = new JsonArray(copy["Actions"]!.AsArray().Where(a => a?["Id"]?.GetValue<string>() != Marker).Select(a => a!.DeepClone()).ToArray());
            if (manual is not null)
            {
                var own = new JsonArray(operations.OfType<JsonObject>().Where(o => !listed.Contains(o["Key"]!.GetValue<string>())).Select(o => o.DeepClone()).ToArray());
                manual["Operations"] = own;
                if (own.Count == 0 && (manual["Entries"] as JsonArray ?? new JsonArray()).Count == 0)
                {
                    app.Remove("ManualEdits");
                    actions = new JsonArray(actions.Where(a => a?["Id"]?.GetValue<string>() != Manual).Select(a => a!.DeepClone()).ToArray());
                }
            }
            copy["Actions"] = actions;
        }
        return JsonSerializer.Deserialize<GlobalRandomizationTemplate>(copy.ToJsonString())!;
    }
}
