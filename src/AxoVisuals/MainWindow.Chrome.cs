using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;

namespace AxoVisuals;
public sealed partial class MainWindow
{
    private void InitializeChrome()
    {
        ExtendsContentIntoTitleBar = true;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
            presenter.SetBorderAndTitleBar(true, false);
        SetTitleBar(TitleDragRegion);
        var input = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        RectInt32 lastBounds = default;
        Root.Loaded += (_, _) =>
        {
            void UpdateCaptionInput()
            {
                // Use the actual XAML bounds, including the restored window frame and DPI.
                var origin = CaptionButtons.TransformToVisual(null).TransformPoint(new(0, 0));
                var scale = Root.XamlRoot.RasterizationScale;
                var left = (int)Math.Floor(origin.X * scale);
                var top = (int)Math.Floor(origin.Y * scale);
                var right = (int)Math.Ceiling((origin.X + CaptionButtons.ActualWidth) * scale);
                var bottom = (int)Math.Ceiling((origin.Y + CaptionButtons.ActualHeight) * scale);
                var bounds = new RectInt32(left, top, right - left, bottom - top);
                if (bounds.Width <= 0 || bounds.Height <= 0 || bounds.Equals(lastBounds)) return;
                input.SetRegionRects(NonClientRegionKind.Passthrough, [bounds]);
                lastBounds = bounds;
            }
            TitleStrip.SizeChanged += (_, _) => UpdateCaptionInput();
            Root.XamlRoot.Changed += (_, _) => UpdateCaptionInput();
            UpdateCaptionInput();
        };
    }
    private void MinimizeClick(object sender, RoutedEventArgs args)
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.Minimize();
    }
    private void MaximizeClick(object sender, RoutedEventArgs args)
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter) return;
        if (presenter.State == OverlappedPresenterState.Maximized) presenter.Restore();
        else presenter.Maximize();
    }
    private void CloseClick(object sender, RoutedEventArgs args) => Close();
    private void UpdateHistoryControls() { UndoButton.IsEnabled = !busy && model.CanUndo; RedoButton.IsEnabled = !busy && model.CanRedo; }
    private async Task ChangeHistoryAsync(bool redo)
    {
        if(redo) await model.RedoAsync(); else await model.UndoAsync();
        beforeBackground = null;
        await ShowPreviewAsync(); BuildInspector();
    }
    private async void UndoClick(object sender, RoutedEventArgs e) => await RunAsync(()=>ChangeHistoryAsync(false));
    private async void RedoClick(object sender, RoutedEventArgs e) => await RunAsync(()=>ChangeHistoryAsync(true));
    private async void UndoAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        // Text fields retain their native text undo behavior.
        if(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Root.XamlRoot) is Microsoft.UI.Xaml.Controls.TextBox) return;
        args.Handled=true; if(model.CanUndo) await RunAsync(()=>ChangeHistoryAsync(false));
    }
    private async void RedoAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Root.XamlRoot) is Microsoft.UI.Xaml.Controls.TextBox) return;
        args.Handled=true; if(model.CanRedo) await RunAsync(()=>ChangeHistoryAsync(true));
    }
    private async void BeforePressed(object sender, PointerRoutedEventArgs args)
    {
        if(model.Document == null || busy) return;
        await RunAsync(async () => await DisplayBytesAsync(await Task.Run(model.Document.Preview)));
    }
    private async void BeforeReleased(object sender, PointerRoutedEventArgs args)
    {
        if(model.Document != null && !busy) await ShowPreviewAsync();
    }
}

