using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Image_Generator.Tools;
using Image_Generator.ViewModels.Documents;

namespace Image_Generator;

public partial class MainWindow : Window
{
    /// <summary>The splitter column (6px) and toolbox column (240px) widths,
    /// applied when the toolbox is shown.</summary>
    private const double SplitterWidth = 6;
    private const double ToolboxWidth = 240;

    /// <summary>Toolbox column width to restore when re-shown: the default
    /// until the user drags the splitter, then their chosen width.</summary>
    private double _toolboxWidth = ToolboxWidth;

    private bool _subscribed;

    public MainWindow()
    {
        InitializeComponent();

        // DataContext is assigned by App after construction.
        DataContextChanged += (_, _) => SubscribeToolboxToggle();
    }

    private void SubscribeToolboxToggle()
    {
        if (_subscribed || DataContext is not ViewModels.MainWindowViewModel vm)
            return;

        _subscribed = true;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsToolboxVisible))
                ApplyToolboxColumns(vm.IsToolboxVisible);
        };
        ApplyToolboxColumns(vm.IsToolboxVisible);

        // Redraw workaround: raising an MDI window only renumbers its ZIndex,
        // which Avalonia doesn't translate into a repaint of the newly-exposed
        // area (see MdiRedrawHelper). Force one on the raised window itself.
        vm.DockFactory.ActiveDocumentChanged += OnActiveDocumentChanged;

        // Delete removes the focused text annotation of the focused document.
        // (Bubble: the in-place editor's TextBox handles Delete first, so
        // typing a delete never removes the annotation.)
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete
                && vm.DockFactory.ActiveDocument?.SelectedAnnotation is not null)
            {
                vm.DockFactory.ActiveDocument.DeleteSelectedAnnotation();
                e.Handled = true;
            }
        };
    }

    private void OnActiveDocumentChanged(ImageDocumentViewModel? doc)
    {
        // Find the MdiDocumentWindow template instance whose DataContext is
        // this document, and force a real layout+render pass on it.
        var window = DockControl.GetVisualDescendants()
            .OfType<MdiDocumentWindow>()
            .FirstOrDefault(w => ReferenceEquals(w.DataContext, doc));
        MdiRedrawHelper.ForceRedraw(window);
    }

    /// <summary>
    /// Collapses the splitter and toolbox columns when the toolbox is hidden
    /// (zero-width, so the MDI area gets the space back) and restores the
    /// toolbox width when shown. The splitter freely resizes the toolbox
    /// column; the user's chosen width survives toggling within a session.
    /// </summary>
    private void ApplyToolboxColumns(bool visible)
    {
        var cols = MiddleGrid.ColumnDefinitions;

        if (visible)
        {
            cols[1].Width = new GridLength(SplitterWidth);
            cols[2].Width = new GridLength(_toolboxWidth);
        }
        else
        {
            // Remember the user's splitter-resized width for next time.
            if (cols[2].Width.IsAbsolute)
                _toolboxWidth = Math.Max(180, cols[2].Width.Value);

            cols[1].Width = new GridLength(0);
            cols[2].Width = new GridLength(0);
        }
    }
}
