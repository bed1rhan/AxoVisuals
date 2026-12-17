using AxoVisuals.Core.Imaging;
using AxoVisuals.Core.Infrastructure;
using AxoVisuals.ViewModels;

namespace AxoVisuals;

public sealed partial class MainWindow
{
    private CancellationTokenSource? adjustmentPreviewCancellation;
    private bool adjustmentPreviewVisible;
    private Task<byte[]>? adjustmentRender;

    private void CancelAdjustmentPreview() => adjustmentPreviewCancellation?.Cancel();

    private async Task PreviewAdjustmentsAsync(ColorAdjustEdit value, Func<Task<WorkspaceViewModel.AdjustmentPreview>> getBaseline)
    {
        CancelAdjustmentPreview();
        using var cancellation = new CancellationTokenSource();
        adjustmentPreviewCancellation = cancellation;
        var token = cancellation.Token;
        try
        {
            if (value == model.Adjustments)
            {
                await DisplayBytesAsync(model.PreviewBytes!, fit: false, token);
                adjustmentPreviewVisible = false;
                return;
            }
            await Task.Delay(70, token);
            var baseline = await getBaseline();
            if (adjustmentRender is { IsCompleted: false } previous)
            {
                // The previous request owns error reporting. Wait for its native work
                // to finish so rapid slider moves do not stack background renders.
                await Task.WhenAny(previous).WaitAsync(token);
            }
            token.ThrowIfCancellationRequested();
            adjustmentRender = Task.Run(() => baseline.Render(value, token), token);
            var bytes = await adjustmentRender;
            token.ThrowIfCancellationRequested();
            await DisplayBytesAsync(bytes, fit: false, token);
            adjustmentPreviewVisible = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested) StatusText.Text = UserErrors.Describe(error);
            Diagnostics.Record("adjustment-preview", error);
        }
        finally
        {
            if (ReferenceEquals(adjustmentPreviewCancellation, cancellation))
                adjustmentPreviewCancellation = null;
        }
    }
}
