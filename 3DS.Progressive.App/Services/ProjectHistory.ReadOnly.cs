using System.IO;
using System.Text.Json;

namespace ThreeDS.Progressive.Services;

public sealed partial class ProjectHistory
{
    /// <summary>Read saved evidence without recovering, initializing or rewriting the journal.</summary>
    internal HistoryDocument ReadForDataExport()
    {
        lock (_gate)
        {
            RejectPending();
            if (!File.Exists(_path)) return new(1, _game, "", []);
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 16 * 1024 * 1024) throw new InvalidDataException("Historial demasiado grande para procedencia.");
            var doc = JsonSerializer.Deserialize<HistoryDocument>(stream, new JsonSerializerOptions { MaxDepth = 32 })
                ?? throw new InvalidDataException("Historial no disponible.");
            if (doc.Version is not (1 or 2) || doc.Game != _game || doc.Entries is null ||
                doc.Entries.Any(e => e is null || e.Parameters is null || e.Files is null))
                throw new InvalidDataException("Historial no compatible.");
            return doc;
        }
    }

    /// <summary>
    /// The journal as <see cref="Read"/> gives it, but an interrupted save (of the journal or a standalone transaction) is refused, never
    /// recovered: what a Profile V2 application reads up to its commit (P1.4-D1).
    /// </summary>
    internal HistoryDocument ReadWithoutRecovery()
    {
        lock (_gate)
        {
            RejectPending();
            return File.Exists(_path)
                ? Normalize(JsonSerializer.Deserialize<HistoryDocument>(File.ReadAllBytes(_path), Json) ?? throw new InvalidDataException("El historial no tiene un formato válido."))
                : new(1, _game, Path.GetFileName(_root), []);
        }
    }

    /// <summary>
    /// The journal with its verified extension and a reader of its embedded contents, for a document built from the history (P1.4-C1).
    /// Unlike <see cref="ReadExtended"/> it never recovers an interrupted save: it is refused, and nothing in the project or the state
    /// folder is written.
    /// </summary>
    internal (HistoryExtensionSnapshot Snapshot,Func<string,byte[]?> Blob) ReadExtendedWithoutRecovery()
    {
        lock (_gate)
        {
            RejectPending();
            if (Directory.Exists(_path + ".pending")) throw new InterruptedSaveException("El historial tiene un guardado interrumpido. Ábrelo en la aplicación para recuperarlo antes de crear un perfil.", _path + ".pending");
            var document = File.Exists(_path)
                ? Normalize(JsonSerializer.Deserialize<HistoryDocument>(File.ReadAllBytes(_path), Json) ?? throw new InvalidDataException("El historial no tiene un formato válido."))
                : new(1, _game, Path.GetFileName(_root), []);
            var (state, root, problem) = LoadExtension(out _);
            return (HistoryExtensionFile.Link(document, root, state, problem, ReadBlob), ReadBlob);
        }
    }
}
