using AxoVisuals.Core.AI;
using AxoVisuals.Core.Imaging;
using AxoVisuals.ViewModels;
using ImageMagick;

internal static class EditingRegressionTests
{
    public static async Task RunAsync(string root, string? modelPath)
    {
        var source = Path.Combine(root, "editing-regression.png");
        using (var image = new MagickImage(MagickColors.Coral, 640, 480))
        {
            image.AddNoise(NoiseType.Gaussian);
            image.Write(source);
        }

        using var workspace = new WorkspaceViewModel();
        await workspace.OpenAsync(source);
        await workspace.ApplyAsync(new RotateEdit(90));
        await workspace.SetFilterAsync(FilterPreset.Sepia);
        ExpectPreview(workspace, [new RotateEdit(90), new FilterEdit(FilterPreset.Sepia)]);
        var first = workspace.PreviewBytes;
        await workspace.SetFilterAsync(FilterPreset.Sepia);
        Check(ReferenceEquals(first, workspace.PreviewBytes), "Repeated filter rendered again");
        await workspace.UndoAsync();
        Check(workspace.ActiveFilter is null, "Repeated filter created a history entry");
        await workspace.RedoAsync();
        await workspace.SetFilterAsync(FilterPreset.Grayscale);
        ExpectPreview(workspace, [new RotateEdit(90), new FilterEdit(FilterPreset.Grayscale)]);
        await workspace.SetFilterAsync(null);
        ExpectPreview(workspace, [new RotateEdit(90)]);
        await workspace.UndoAsync();
        Check(workspace.ActiveFilter == FilterPreset.Grayscale, "Undo did not restore the previous filter");
        await workspace.RedoAsync();
        Check(workspace.ActiveFilter is null, "Redo did not remove the filter");

        var baseline = await workspace.PrepareAdjustmentPreviewAsync();
        foreach (var brightness in new[] { 20, 30, 0 })
        {
            var pending = new ColorAdjustEdit(Brightness: brightness);
            var preview = baseline.Render(pending);
            using var actual = new MagickImage(preview);
            using var expected = RenderExpected(workspace, [new RotateEdit(90), pending]);
            EqualPixels(expected, actual, "Brightness preview accumulated an earlier value");
            Check(workspace.Adjustments == new ColorAdjustEdit(), "Preview committed a history change");
        }
        var combined = new ColorAdjustEdit(Brightness: 30, Contrast: 12, Saturation: -18, Temperature: 8);
        var live = baseline.Render(combined);
        await workspace.SetAdjustmentsAsync(combined);
        using (var actual = new MagickImage(workspace.PreviewBytes!))
        using (var expected = new MagickImage(live))
            EqualPixels(expected, actual, "Apply doubled the preview effect");

        var crop = new CropEdit(5, 10, 360, 480);
        await workspace.ApplyAsync(crop);
        var replacement = combined with { Brightness = 0, Shadows = 10 };
        var replacementBaseline = await workspace.PrepareAdjustmentPreviewAsync();
        using (var actual = new MagickImage(replacementBaseline.Render(replacement)))
        using (var expected = RenderExpected(workspace, [new RotateEdit(90), replacement, crop]))
            EqualPixels(expected, actual, "Reopened adjustment preview changed edit order");
        await workspace.SetAdjustmentsAsync(replacement);
        ExpectPreview(workspace, [new RotateEdit(90), replacement, crop]);
        await workspace.UndoAsync();
        ExpectPreview(workspace, [new RotateEdit(90), combined, crop]);
        await workspace.RedoAsync();
        ExpectPreview(workspace, [new RotateEdit(90), replacement, crop]);
        await workspace.SetAdjustmentsAsync(new());
        ExpectPreview(workspace, [new RotateEdit(90), crop]);
        Console.WriteLine("PASS: filter replacement, None, live adjustment preview, single Apply, and undo/redo");

        using (var mask = new MagickImage(MagickColors.Gray, 320, 320))
        using (var cancel = new CancellationTokenSource())
        {
            await workspace.UndoAsync();
            var unchanged = workspace.PreviewBytes;
            var edit = new BackgroundEdit(mask.ToByteArray(MagickFormat.Png));
            var dispatcher = new PausedDispatcher();
            var previousDispatcher = SynchronizationContext.Current;
            Task operation;
            SynchronizationContext.SetSynchronizationContext(dispatcher);
            try { operation = workspace.ApplyAsync(edit, token: cancel.Token); }
            finally { SynchronizationContext.SetSynchronizationContext(previousDispatcher); }

            // Wait until rendering has finished but the UI has yet to commit the result.
            var complete = await dispatcher.Pending.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cancel.Cancel();
            complete();
            await ExpectCancelled(() => operation);
            Check(ReferenceEquals(unchanged, workspace.PreviewBytes) && workspace.CanRedo, "Cancelled result affected pixels or history");
            await workspace.ApplyAsync(edit);
            Check(ReferenceEquals(workspace.Edits[^1], edit), "A new background operation could not be started");
        }
        if (modelPath is not null)
        {
            using var background = new BackgroundRemovalService();
            using var image = new MagickImage(Path.Combine(root, "generated-subject.png"));
            _ = background.CreateMask(image, modelPath);
            using var cancel = new CancellationTokenSource();
            await ExpectCancelled(() => Task.Run(() =>
            {
                cancel.CancelAfter(100);
                return background.CreateMask(image, modelPath, cancel.Token);
            }));
            Check(background.CreateMask(image, modelPath).Length > 0, "Inference session could not be reused after cancellation");
        }
        Console.WriteLine("PASS: background cancellation, discarded result, and retry");

        using var large = new MagickImage(MagickColors.SkyBlue, 2200, 1600);
        large.AddNoise(NoiseType.Gaussian);
        var options = new ExportOptions("JPEG", 90);
        var targetBytes = (long)(0.125 * 1024 * 1024);
        var result = ImagePipeline.ResizeToTarget(large, options, targetBytes);
        var output = Path.Combine(root, "target-resize.jpg");
        await ImagePipeline.WriteNewAsync(output, result.Bytes, default);
        using var reopened = new MagickImage(output);
        Check(result.TargetReached && new FileInfo(output).Length <= targetBytes, "Saved JPEG exceeded target bytes");
        Check(reopened.Width == result.Width && reopened.Height == result.Height && reopened.Width < large.Width, "Target resize did not match measured dimensions");
        Check(Math.Abs((double)reopened.Height - (double)reopened.Width * large.Height / large.Width) <= 1, "Aspect ratio changed");
        using var tiny = new MagickImage(MagickColors.Black, 1, 1);
        var impossible = ImagePipeline.ResizeToTarget(tiny, new ExportOptions("BMP"), 1024);
        Check(impossible.Width == 1 && impossible.Height == 1, "Target resize changed a single pixel");
        tiny.SetProfile(new XmpProfile(System.Text.Encoding.UTF8.GetBytes(
            "<x:xmpmeta xmlns:x='adobe:ns:meta/'>" + new string('a', 4096) + "</x:xmpmeta>")));
        var oversized = ImagePipeline.ResizeToTarget(tiny, new ExportOptions("PNG", Metadata: MetadataPolicy.Keep), 1024);
        Check(oversized.TargetReached == (oversized.Bytes.LongLength <= 1024), "Target result does not match the measured bytes");
        Console.WriteLine("PASS: target MB resize, byte verification, and preserved aspect ratio");
    }

    private static void ExpectPreview(WorkspaceViewModel workspace, ImageEdit[] edits)
    {
        using var expected = RenderExpected(workspace, edits);
        using var actual = new MagickImage(workspace.PreviewBytes!);
        EqualPixels(expected, actual, "Unexpected working preview");
    }

    private static MagickImage RenderExpected(WorkspaceViewModel workspace, ImageEdit[] edits)
    {
        using var image = ImagePipeline.Render(workspace.Document!, edits);
        image.Strip();
        return new MagickImage(image.ToByteArray(MagickFormat.Png));
    }

    private static void EqualPixels(MagickImage expected, MagickImage actual, string message) =>
        Check(expected.Width == actual.Width && expected.Height == actual.Height && expected.Compare(actual, ErrorMetric.Absolute) == 0, message);

    private static async Task ExpectCancelled(Func<Task> work)
    {
        try { await work(); }
        catch (OperationCanceledException) { return; }
        throw new Exception("The cancelled operation completed");
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private sealed class PausedDispatcher : SynchronizationContext
    {
        public TaskCompletionSource<Action> Pending { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Post(SendOrPostCallback callback, object? state) =>
            Pending.SetResult(() => callback(state));
    }
}
