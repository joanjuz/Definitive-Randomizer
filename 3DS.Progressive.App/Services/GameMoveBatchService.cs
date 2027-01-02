using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.CTR;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

public sealed partial class GameMoveService
{
    private readonly Guid _batchOwner = Guid.NewGuid();

    public BatchPreview PreviewMoves(BatchAction action, BatchSettings settings, IReadOnlyList<int> scope) => PreviewMoves(action, settings, scope, null);
    /// <summary>
    /// <paramref name="rng"/> is the <c>dr-seed-1</c> operation of «Randomizar movimientos» started in the editor: its 32-bit seed
    /// replaces <see cref="BatchSettings.Seed"/> and the draws run inside its scope. Null keeps the legacy seed, as before.
    /// </summary>
    internal BatchPreview PreviewMoves(BatchAction action, BatchSettings settings, IReadOnlyList<int> scope, RngContext? rng)
    {
        if (rng is not null && action != BatchAction.MoveRandomize) rng = null;
        if (rng is not null) settings = settings with { Seed = rng.Seed32 };
        using var isolated = rng?.Scope();
        if (action == BatchAction.MoveBalance) return PreviewMoveTemplate(settings, scope);
        if (action is not (BatchAction.MoveRandomize or BatchAction.Metronome))
            throw new ArgumentException("Acción de movimientos no reconocida.");
        int[] ids = scope.Distinct().Order().ToArray();
        byte[][] outer = new GARC.MemGARC(GarcTransaction.ReadUnchanged(_path, _sha)).Files;
        if (!_config.XY && outer.Length != 1) throw new InvalidDataException("GARC WD no reconocido.");
        byte[][] records = _config.XY ? outer : Mini.UnpackMini(outer[0], "WD");
        if (records is null || ids.Length == 0 || ids.Any(i => i < 1 || i >= records.Length))
            throw new ArgumentException("El alcance no contiene movimientos válidos.");
        var random = new Random(settings.Seed);
        var changes = new List<BatchChange>();
        foreach (int id in ids)
        {
            if (records[id].Length < (_config.Generation == 7 ? 0x28 : 0x22))
                throw new InvalidDataException($"Movimiento {id} incompleto.");
            Move before = _config.Generation == 7 ? new Move7((byte[])records[id].Clone()) : new Move6((byte[])records[id].Clone());
            Move after = _config.Generation == 7 ? new Move7(records[id]) : new Move6(records[id]);
            BatchAlgorithms.ChangeMove(after, id, action, settings, random, Types.Count);
            changes.AddRange(BatchDifferences.Moves(id,
                Entries.FirstOrDefault(e => e.Id == id)?.Name ?? $"Movimiento {id}", before, after, Types));
        }
        return new BatchPreview(_batchOwner, _sha, records,
            action == BatchAction.Metronome ? "Modo Metrónomo" : "Randomizar movimientos", settings.Seed, ids.Length, changes,
            parameters:ProjectHistory.Settings(settings,ids,total:Entries.Count)){Capture=Capture(action,settings,ids,rng)};
    }
    private CapturedOperation Capture(BatchAction action,BatchSettings s,int[] ids,RngContext? rng)
    {
        var config=new System.Text.Json.Nodes.JsonObject{["Action"]=action.ToString(),["Scope"]=HistoryCapture.Scope(ids,Entries.Count)};
        if(action==BatchAction.Metronome)return new("moves.metronome",config){Potential="exact"};
        config["MoveTypes"]=s.MoveTypes;config["MoveCategories"]=s.MoveCategories;config["TypeCount"]=Types.Count;
        if(s.MovePower)config["MovePower"]=true;if(s.MoveAccuracy)config["MoveAccuracy"]=true;if(s.MovePp)config["MovePp"]=true;
        return new("moves.randomize",config){Rng=rng??RngContext.Legacy(s.Seed,RngContext.LocalRandom),Potential="exact"};
    }

    public void ApplyMovePreview(BatchPreview preview)
    {
        if (preview.Owner != _batchOwner || !preview.Fingerprint.AsSpan().SequenceEqual(_sha))
            throw new InvalidOperationException("La vista previa pertenece a otra sesión o quedó desactualizada.");
        foreach (var dependency in preview.Dependencies)
            GarcTransaction.ReadUnchanged(dependency.Path, dependency.Fingerprint);
        byte[] source = GarcTransaction.ReadUnchanged(_path, preview.Fingerprint);
        byte[] output = GarcTransaction.Build(source, _config.GetGARCReference("move"), preview.CopyRecords(), !_config.XY);
        var files = new[] { new FileChange(_path, source, output) }.Concat(preview.AdditionalFiles).ToArray();
        _history.Commit(files,"Movimientos",preview.Action,preview.Changes,preview.Parameters,operation:HistoryCapture.Describe(_history.ProjectRoot,preview.Capture,files));
        _sha = SHA256.HashData(output);
        _config.InitializeMoves();
        if (_config.Language == 6 && preview.AdditionalFiles.Any(f => f.Path == Path.Combine(_config.RomFS, _config.GetGARCFileName("gametext"))))
            _config.InitializeGameText();
    }
}
