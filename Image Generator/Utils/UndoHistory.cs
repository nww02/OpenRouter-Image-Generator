using System;
using System.Collections.Generic;
using Avalonia.Media.Imaging;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator.Utils;

/// <summary>
/// One undoable document state: the pixel bitmap AND the floating-text
/// annotation stack. Tool strokes snapshot the current annotations (which
/// they don't touch); text gestures snapshot the current bitmap (which they
/// don't touch). Restoring a state puts both halves back together.
/// </summary>
public sealed record ImageState(Bitmap Image, IReadOnlyList<TextAnnotationViewModel.Snapshot> Texts)
{
    public static readonly IReadOnlyList<TextAnnotationViewModel.Snapshot> EmptyTexts =
        Array.Empty<TextAnnotationViewModel.Snapshot>();
}

/// <summary>
/// Per-image undo stack. Slot 0 is the newest <em>pre-edit</em> state; the
/// "working" (most recently edited) state lives outside the stack, held by
/// the document. The pointer counts how many undos have been applied: 0 shows
/// the working state, p shows stack[p-1], growing p walks back through
/// history.
///
/// There is exactly ONE code path that modifies the stack on the way into a
/// tool — <see cref="PrepareEdit"/> — which first truncates any redo tail
/// (pointer &gt; 0), then unconditionally pushes a copy of the current state.
/// Undo and Redo only move the pointer; they never push. Load / generate /
/// restore calls <see cref="Reset"/> (empty stack).
/// </summary>
public class UndoHistory
{
    private readonly List<ImageState> _stack = new();

    public UndoHistory(int maxSlots) => MaxSlots = Math.Max(1, maxSlots);

    /// <summary>Maximum number of pre-edit snapshots kept. Oldest is dropped.
    /// Changeable at runtime (Preferences); overflow is trimmed on next push.</summary>
    public int MaxSlots { get; private set; }

    /// <summary>Changes the undo depth at runtime; trims any existing overflow.</summary>
    public void SetMaxSlots(int slots)
    {
        MaxSlots = Math.Max(1, slots);
        while (_stack.Count > MaxSlots)
        {
            _stack[^1].Image.Dispose();
            _stack.RemoveAt(_stack.Count - 1);
        }
    }

    /// <summary>How many undos are currently applied (0 = viewing the working image).</summary>
    public int Pointer { get; private set; }

    /// <summary>Number of snapshots in the stack (available undos from the pointer).</summary>
    public int Count => _stack.Count;

    public bool CanUndo => Pointer < _stack.Count;
    public bool CanRedo => Pointer > 0;

    /// <summary>
    /// Clears the stack (new image loaded / generated / restored). Disposes
    /// the bitmaps; callers must have already replaced the displayed bitmap.
    /// </summary>
    public void Reset()
    {
        foreach (var state in _stack)
            state.Image.Dispose();
        _stack.Clear();
        Pointer = 0;
    }

    /// <summary>
    /// Phase 1 of the single edit entry point. If the pointer is beyond 0
    /// (viewing an old state), the redo tail is destroyed and the viewed
    /// state is REMOVED from the stack and returned — the caller adopts it
    /// as the working state. Returns null when the pointer is already 0
    /// (nothing to adopt; the working state stays as it is).
    /// </summary>
    public ImageState? TrimToCurrent()
    {
        if (Pointer == 0)
            return null;

        var keep = _stack[Pointer - 1];
        for (int i = 0; i < Pointer; i++)
        {
            if (!ReferenceEquals(_stack[i], keep))
                _stack[i].Image.Dispose();
        }
        _stack.RemoveRange(0, Pointer); // 'keep' comes out of the list too
        Pointer = 0;
        return keep;
    }

    /// <summary>
    /// Phase 2 of the single edit entry point: pushes a snapshot of the
    /// pre-edit state so the (soon-to-be-edited) working state stays
    /// "current" at pointer 0. Overflow drops the oldest snapshot.
    /// Runs unconditionally — whether or not a truncation just happened —
    /// so undo-then-edit can never leave duplicate states in the stack.
    /// </summary>
    public void Push(ImageState state)
    {
        _stack.Insert(0, state);

        while (_stack.Count > MaxSlots)
        {
            _stack[^1].Image.Dispose();
            _stack.RemoveAt(_stack.Count - 1);
        }
    }

    /// <summary>
    /// Removes the most recent pre-edit state (slot 0) and disposes its
    /// bitmap. Only valid immediately after a Push with no undo applied
    /// (pointer 0) — used by tools that are cancelled without making any
    /// edit, so a cancelled stroke never consumes an undo slot.
    /// </summary>
    public void DiscardLast()
    {
        if (Pointer != 0 || _stack.Count == 0)
            return;
        _stack[0].Image.Dispose();
        _stack.RemoveAt(0);
    }

    /// <summary>Steps one state back. No-op when already at the oldest state.</summary>
    public void Undo()
    {
        if (CanUndo)
            Pointer++;
    }

    /// <summary>Steps one state forward. No-op when already at the working image.</summary>
    public void Redo()
    {
        if (CanRedo)
            Pointer--;
    }

    /// <summary>
    /// The state the user should be viewing at the current pointer: the
    /// working state at 0, otherwise the pointed-to snapshot.
    /// </summary>
    public ImageState? Displayed(ImageState working) =>
        Pointer == 0 ? working : _stack[Pointer - 1];
}
