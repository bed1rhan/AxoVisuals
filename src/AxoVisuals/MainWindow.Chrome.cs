using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace AxoVisuals;
public sealed partial class MainWindow
{
    private void InitializeChrome()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleStrip);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
            presenter.SetBorderAndTitleBar(true, false);
        captionInput = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        captionInput.PointerEntered += (_, args) => PaintCaption(args.RegionKind, 25);
        captionInput.PointerMoved += (_, args) => PaintCaption(args.RegionKind, captionPressed == args.RegionKind ? (byte)46 : (byte)25);
        captionInput.PointerPressed += (_, args) => { captionPressed = args.RegionKind; PaintCaption(args.RegionKind, 46); };
        captionInput.PointerReleased += (_, args) => { captionPressed = null; PaintCaption(args.RegionKind, 25); };
        captionInput.PointerExited += (_, _) => { captionPressed = null; PaintCaption(null, 0); };
        Root.Loaded += (_, _) =>
        {
            Root.XamlRoot.Changed += (_, _) => UpdateCaptionLayout();
            UpdateCaptionLayout();
        };
    }
    private InputNonClientPointerSource? captionInput;
    private NonClientRegionKind? captionPressed;
    private (int Width, int Height, int ButtonWidth) captionLayout;
    private readonly SolidColorBrush captionHover = new(Windows.UI.Color.FromArgb(25, 255, 255, 255));
    private readonly SolidColorBrush captionDown = new(Windows.UI.Color.FromArgb(46, 255, 255, 255));
    private void PaintCaption(NonClientRegionKind? region, byte alpha)
    {
        var highlight = alpha == 46 ? captionDown : captionHover;
        MinimizeDot.Background = region == NonClientRegionKind.Minimize ? highlight : null;
        MaximizeDot.Background = region == NonClientRegionKind.Maximize ? highlight : null;
        CloseDot.Background = region == NonClientRegionKind.Close ? highlight : null;
    }
    private void UpdateCaptionLayout()
    {
        if (captionInput is null || Root.XamlRoot is not { } root || TitleStrip.ActualWidth < 138) return;
        var scale = root.RasterizationScale;
        var layout = ((int)Math.Round(TitleStrip.ActualWidth * scale), (int)Math.Round(TitleStrip.ActualHeight * scale), (int)Math.Round(46 * scale));
        if (layout == captionLayout) return;
        captionLayout = layout;
        var (width, height, buttonWidth) = layout;
        var left = width - 3 * buttonWidth;
        captionInput.SetRegionRects(NonClientRegionKind.Caption, [new RectInt32(0, 0, left, height)]);
        captionInput.SetRegionRects(NonClientRegionKind.Minimize, [new RectInt32(left, 0, buttonWidth, height)]);
        captionInput.SetRegionRects(NonClientRegionKind.Maximize, [new RectInt32(left + buttonWidth, 0, buttonWidth, height)]);
        captionInput.SetRegionRects(NonClientRegionKind.Close, [new RectInt32(left + 2 * buttonWidth, 0, buttonWidth, height)]);
    }
    private void TitleSizeChanged(object sender, SizeChangedEventArgs e) => UpdateCaptionLayout();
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

