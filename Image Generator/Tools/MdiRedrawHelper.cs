using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;

namespace Image_Generator.Tools;

/// <summary>
/// Works around a rendering defect (Avalonia issue #21277) where changing
/// <c>Panel.ZIndex</c> at runtime reorders visuals without dirtying the
/// newly-exposed pixels. Dock's MDI mode raises a window purely by renumbering
/// <c>MdiZIndex</c> and calling <c>InvalidateArrange()</c> on the layout panel;
/// every window re-arranges at an unchanged rect, so the arrange pass is
/// skipped and nothing repaints the area the raised window just uncovered.
/// Hover/focus events dirty only small interior rects, which matches the
/// observed symptom of windows painting in patches.
///
/// The fix forces a real layout+render pass on the raised window's content:
/// <see cref="LayoutHelper.Measure"/> invalidates measure from the content
/// down (overriding the skip), and the subsequent arrange dirties the window's
/// full render bounds. Subscribed to <see cref="ViewModels.DockFactory.ActiveDocumentChanged"/>
/// so it runs exactly when a window is brought to the front.
/// </summary>
public static class MdiRedrawHelper
{
    /// <summary>
    /// Forces a redraw of <paramref name="doc"/> itself (the window raised to
    /// the front — sufficient, since what is stale is the area now behind it)
    /// by invalidating its measure from its content upward. Must be called on
    /// the UI thread after the dock has renumbered MdiZIndex.
    /// </summary>
    public static void ForceRedraw(Control? doc)
    {
        if (doc is null)
            return;

        // Queue after the z-index/arrange pass so we invalidate on top of it.
        Dispatcher.UIThread.Post(() =>
        {
            // Measure the window's descendants bottom-up (Measure skips the
            // control itself) so the next arrange pass actually runs — and
            // dirties the whole window rect — instead of being skipped as a
            // no-op after a ZIndex-only change.
            foreach (var child in doc.GetVisualDescendants().OfType<Control>())
                child.InvalidateMeasure();

            doc.InvalidateVisual();
        }, DispatcherPriority.Loaded);
    }
}
