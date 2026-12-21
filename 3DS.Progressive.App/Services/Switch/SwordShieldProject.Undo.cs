namespace ThreeDS.Progressive.Services.Switch;

/// <summary>
/// Undo and redo by operation (SWSH-009, I08): each applied operation keeps a snapshot of the whole session state before it (drafts,
/// histories and the recipe journal), up to <see cref="UndoLimit"/>. Only the project the user works on enables it: the isolated
/// sessions of a preview, a Global Template or a Batch never keep snapshots.
/// </summary>
internal sealed partial class SwordShieldProject
{
    internal const int UndoLimit=10;
    private readonly List<SwordShieldProject> _undo=new(),_redo=new();
    internal bool UndoEnabled {get;set;}
    internal bool CanUndo=>_undo.Count>0;
    internal bool CanRedo=>_redo.Count>0;
    internal int UndoCount=>_undo.Count;
    internal int RedoCount=>_redo.Count;
    private SwordShieldProject Snapshot(){var copy=Open(Root);CopyStateTo(copy);return copy;}
    // Runs one mutation; when it changed the session, the state before it becomes the last undo step and the redo steps lapse.
    private void Guarded(Action body)
    {
        if(!UndoEnabled){body();return;}
        var before=Snapshot();long epoch=_mutationEpoch;body();if(_mutationEpoch==epoch&&RevisionHash==before.RevisionHash)return;
        _undo.Add(before);if(_undo.Count>UndoLimit)_undo.RemoveAt(0);_redo.Clear();
    }
    internal void Undo()
    {
        RequireEditable();VerifySource();if(_undo.Count==0)throw new InvalidOperationException("No hay operaciones que deshacer.");
        var now=Snapshot();var previous=_undo[^1];_undo.RemoveAt(_undo.Count-1);Restore(previous);_redo.Add(now);
    }
    internal void Redo()
    {
        RequireEditable();VerifySource();if(_redo.Count==0)throw new InvalidOperationException("No hay operaciones que rehacer.");
        var now=Snapshot();var next=_redo[^1];_redo.RemoveAt(_redo.Count-1);Restore(next);_undo.Add(now);
    }
    // A restored state never revives a preview prepared on another state: the epoch keeps growing.
    private void Restore(SwordShieldProject state){long epoch=_mutationEpoch;state.VerifySource();state.CopyStateTo(this);_mutationEpoch=epoch+1;}
}
