#nullable enable
using System;

namespace ForesTycoon.Editor.Core;

/// <summary>A mutable working model with isolated snapshots. Only the document keeps a history.</summary>
internal sealed class EditorBuffer<T> where T : notnull
{
    private readonly Func<T, string> serialize;
    private readonly Func<string, T> deserialize;
    internal T Value { get; private set; }
    internal event Action? Changing;
    internal event Action? Replaced;

    internal EditorBuffer(T initial, Func<T, string> serialize, Func<string, T> deserialize)
    {
        this.serialize = serialize; this.deserialize = deserialize;
        Value = Copy(initial);
    }

    private T Copy(T value) => deserialize(serialize(value));
    internal T Capture() => Copy(Value);
    internal void Load(T value) { Value = Copy(value); Replaced?.Invoke(); }
    internal void Touch() => Changing?.Invoke();
}
