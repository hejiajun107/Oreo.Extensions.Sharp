using System;
using System.Collections;
using System.Collections.Generic;

namespace Oreo.Extensions;

/// <summary>
/// Minimal deterministic DP-style component lifecycle on top of the native
/// hook surface: Awake -> Start (before first Update) -> Update ->
/// LateUpdate -> OnRender, with explicit Destroy.
/// </summary>
public abstract class OreoComponent
{
    public GameObject? GameObject { get; internal set; }
    public bool Enabled { get; private set; } = true;
    internal bool Started;

    public virtual void Awake() { }
    public virtual void Start() { }
    public virtual void Update() { }
    public virtual void LateUpdate() { }
    public virtual void OnRender() { }
    public virtual void OnDestroy() { }

    public void SetEnabled(bool enabled)
    {
        Enabled = enabled;
    }

    internal void InvokeAwake()
    {
        if (Enabled) Awake();
    }

    internal void InvokeStart()
    {
        if (!Enabled || Started) return;
        Started = true;
        Start();
    }

    internal void InvokeUpdate()
    {
        if (!Enabled) return;
        InvokeStart();
        Update();
    }

    internal void InvokeLateUpdate()
    {
        if (Enabled) LateUpdate();
    }

    internal void InvokeRender()
    {
        if (Enabled) OnRender();
    }

    internal void InvokeDestroy()
    {
        OnDestroy();
    }
}

/// <summary>Deterministic frame wait yielded from a coroutine.</summary>
public sealed class WaitFrames
{
    public int Frames { get; }

    public WaitFrames(int frames)
    {
        Frames = Math.Max(0, frames);
    }
}

/// <summary>
/// Owns a deterministic, insertion-ordered component list and a single-threaded
/// coroutine scheduler. Each call to <see cref="Update"/> runs all component
/// Updates, then advances coroutines once.
/// </summary>
public sealed class GameObject
{
    private sealed class CoroutineState
    {
        public readonly IEnumerator Routine;
        public int WaitFrames;

        public CoroutineState(IEnumerator routine)
        {
            Routine = routine;
        }
    }

    private readonly List<OreoComponent> _components = new();
    private readonly List<CoroutineState> _coroutines = new();

    public GameObject(string name = "")
    {
        Name = name;
    }

    public string Name { get; set; }
    public bool Active { get; set; } = true;
    public int ComponentCount => _components.Count;
    public int CoroutineCount => _coroutines.Count;

    public T AddComponent<T>(T component) where T : OreoComponent
    {
        ArgumentNullException.ThrowIfNull(component);
        component.GameObject = this;
        _components.Add(component);
        if (Active) component.InvokeAwake();
        return component;
    }

    public T? GetComponent<T>() where T : OreoComponent
    {
        foreach (var component in _components)
            if (component is T match)
                return match;
        return null;
    }

    public void StartCoroutine(IEnumerator routine)
    {
        ArgumentNullException.ThrowIfNull(routine);
        _coroutines.Add(new CoroutineState(routine));
    }

    public void Update()
    {
        if (!Active) return;
        foreach (var component in _components)
            component.InvokeUpdate();
        TickCoroutines();
    }

    public void LateUpdate()
    {
        if (!Active) return;
        foreach (var component in _components)
            component.InvokeLateUpdate();
    }

    public void Render()
    {
        if (!Active) return;
        foreach (var component in _components)
            component.InvokeRender();
    }

    public void Destroy()
    {
        foreach (var component in _components)
            component.InvokeDestroy();
        _components.Clear();
        _coroutines.Clear();
        Active = false;
    }

    private void TickCoroutines()
    {
        for (var i = _coroutines.Count - 1; i >= 0; i--)
        {
            var state = _coroutines[i];
            if (state.WaitFrames > 0)
            {
                state.WaitFrames -= 1;
                continue;
            }
            if (!state.Routine.MoveNext())
            {
                _coroutines.RemoveAt(i);
                continue;
            }
            state.WaitFrames = state.Routine.Current is WaitFrames wait
                ? wait.Frames
                : 0;
        }
    }
}
