using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace pk3DS.Core.Randomizers;

/// <summary>How a scope prepares a registered static state.</summary>
public enum RngStaticMode
{
    /// <summary>The canonical initial state: an operation of the new scheme does not see what ran before it.</summary>
    Reset,
    /// <summary>A copy of the outer state: a legacy block keeps the shared flow it had, without leaking it outside.</summary>
    Inherit,
}

/// <summary>
/// A static state that random engines keep between calls. <paramref name="capture"/> returns the outer state untouched,
/// <paramref name="enter"/> installs a separate one for the scope and <paramref name="restore"/> puts the captured one back.
/// </summary>
public sealed class RngStaticState(string name, Func<object> capture, Action<RngStaticMode> enter, Action<object> restore)
{
    public string Name { get; } = string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("Nombre vacío.", nameof(name)) : name;
    internal object Capture() => capture();
    internal void Enter(RngStaticMode mode) => enter(mode);
    internal void Restore(object state) => restore(state);
}

/// <summary>
/// Isolates the legacy global generator <see cref="Util.Rand"/> and the registered static states for one operation or legacy block.
/// The outer generator and states are kept as they were (the same objects, never reseeded) and come back when the scope ends,
/// also after an exception. Scopes nest on one thread; another thread waits until the outermost scope of the first one ends, so
/// two scopes never share <see cref="Util.Rand"/>. A scope is synchronous: it must end on the thread that opened it.
/// Engines that capture <see cref="Util.Rand"/> when they are constructed (for example <see cref="PersonalRandomizer"/>) must be
/// constructed inside the scope.
/// </summary>
public sealed class RngScope : IDisposable
{
    private static readonly object Gate = new();
    private static readonly List<RngStaticState> States = [MoveRandomizer.FirstMoveSequenceState];
    [ThreadStatic] private static RngScope current;

    private readonly RngScope _outer;
    private readonly Random _outerRandom;
    private readonly RngStaticState[] _states;
    private readonly object[] _captured;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private bool _disposed;

    /// <summary>The innermost open scope of this thread, or null.</summary>
    public static RngScope Current => current;
    /// <summary>The 32-bit seed of the scoped generator.</summary>
    public int Seed { get; }
    public RngStaticMode Mode { get; }
    /// <summary>Names of the static states this scope isolates.</summary>
    public IReadOnlyList<string> Isolated => _states.Select(s => s.Name).ToArray();

    /// <summary>An operation of the new scheme: fresh generator <c>new Random(seed)</c> and canonical static states.</summary>
    public static RngScope Enter(int seed) => new(seed, RngStaticMode.Reset);

    /// <summary>
    /// A legacy engine block: <c>new Random(seed)</c> exactly as <see cref="Util.ReseedRand"/> creates it, any <see cref="int"/>
    /// included, with the static states it would have shared. Nothing inside it is derived per operation.
    /// </summary>
    public static RngScope EnterLegacyBlock(int seed) => new(seed, RngStaticMode.Inherit);

    /// <summary>
    /// Holds the generator without replacing it, for code that still reseeds <see cref="Util.Rand"/> itself: it cannot run while a
    /// scope of another thread is open.
    /// </summary>
    public static IDisposable Exclusive()
    {
        Monitor.Enter(Gate);
        return new Release();
    }

    /// <summary>
    /// Whether this thread holds the generator (an open scope or <see cref="Exclusive"/>). Code that waits for another thread
    /// which needs the generator must not do so while holding it.
    /// </summary>
    public static bool HeldByCurrentThread => Monitor.IsEntered(Gate);

    /// <summary>Registers a static state to isolate in every scope opened afterwards. Names are unique.</summary>
    public static void Register(RngStaticState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (Gate)
        {
            if (States.Any(s => s.Name == state.Name))
                throw new InvalidOperationException("Ya hay un estado estático registrado con el nombre " + state.Name + ".");
            States.Add(state);
        }
    }

    public static IReadOnlyList<string> Registered()
    {
        lock (Gate)
            return States.Select(s => s.Name).ToArray();
    }

    private RngScope(int seed, RngStaticMode mode)
    {
        Monitor.Enter(Gate);
        try
        {
            Seed = seed;
            Mode = mode;
            _outer = current;
            _outerRandom = Util.Rand;
            _states = [.. States];
            _captured = new object[_states.Length];
            int entered = 0;
            try
            {
                for (; entered < _states.Length; entered++)
                {
                    _captured[entered] = _states[entered].Capture();
                    _states[entered].Enter(mode);
                }
            }
            catch (Exception failure)
            {
                // Every state already captured is put back, even when one of them cannot be.
                var failures = new List<Exception>();
                for (int i = Math.Min(entered, _states.Length - 1); i >= 0; i--)
                {
                    if (_captured[i] is not { } state)
                        continue;
                    try { _states[i].Restore(state); }
                    catch (Exception e) { failures.Add(e); }
                }
                if (failures.Count > 0)
                    throw new AggregateException("No se pudo preparar el ámbito de aleatoriedad ni restaurar el estado exterior.", [failure, .. failures]);
                throw;
            }
            Util.Rand = new Random(seed);
            current = this;
        }
        catch
        {
            Monitor.Exit(Gate);
            throw;
        }
    }

    /// <summary>
    /// Restores what was outside. Ending an outer scope first ends the scopes still open inside it, innermost first, so the order
    /// of disposal can never leave a scoped generator behind.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        if (Environment.CurrentManagedThreadId != _thread)
            throw new InvalidOperationException("Un ámbito de aleatoriedad debe terminar en el hilo que lo abrió.");
        var failures = new List<Exception>();
        // An inner scope always ends (its generator, current scope and lock come back) even when it reports a failure: collect
        // it and go on, so the outer scope never stays open holding the lock.
        while (current is { } inner && inner != this && inner.Encloses(this))
        {
            try { inner.Dispose(); }
            catch (AggregateException e) { failures.AddRange(e.InnerExceptions); }
        }
        _disposed = true;
        try
        {
            for (int i = _states.Length - 1; i >= 0; i--)
            {
                try { _states[i].Restore(_captured[i]); }
                catch (Exception e) { failures.Add(e); }
            }
        }
        finally
        {
            Util.Rand = _outerRandom;
            current = _outer;
            Monitor.Exit(Gate);
        }
        if (failures.Count > 0)
            throw new AggregateException("No se pudo restaurar el estado aleatorio exterior.", failures);
    }

    private bool Encloses(RngScope outer)
    {
        for (var scope = _outer; scope is not null; scope = scope._outer)
        {
            if (scope == outer)
                return true;
        }
        return false;
    }

    private sealed class Release : IDisposable
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private bool _released;
        /// <summary>Only the thread that took the lock can give it back; it is marked released only after a valid release.</summary>
        public void Dispose()
        {
            if (Environment.CurrentManagedThreadId != _thread)
                throw new InvalidOperationException("El acceso exclusivo al generador debe liberarse en el hilo que lo obtuvo.");
            if (_released)
                return;
            Monitor.Exit(Gate);
            _released = true;
        }
    }
}
