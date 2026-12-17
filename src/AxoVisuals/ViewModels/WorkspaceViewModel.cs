using AxoVisuals.Core.Imaging;
using ImageMagick;
namespace AxoVisuals.ViewModels;

public sealed class WorkspaceViewModel : IDisposable
{
    private sealed record State(ImageEdit[] Edits, ExportOptions Export);
    private readonly List<State> undo = [];
    private readonly List<State> redo = [];
    private MagickImage? working;
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public ImageDocument? Document { get; private set; }
    public byte[]? PreviewBytes { get; private set; }
    public uint Width { get; private set; }
    public uint Height { get; private set; }
    public List<ImageEdit> Edits { get; } = [];
    public ExportOptions Export { get; set; } = new();
    public ColorAdjustEdit Adjustments => Edits.OfType<ColorAdjustEdit>().LastOrDefault() ?? new();
    public FilterPreset? ActiveFilter => Edits.OfType<FilterEdit>().LastOrDefault()?.Preset;
    private State Snapshot() => new(Edits.ToArray(), Export);
    private static byte[] Preview(MagickImage source)
    {
        using var preview = (MagickImage)source.Clone();
        preview.Resize(new MagickGeometry(1600,1200) { Greater = true });
        preview.Strip();
        preview.Settings.SetDefine(MagickFormat.Png,"compression-level","1");
        return preview.ToByteArray(MagickFormat.Png);
    }
    public async Task OpenAsync(string path)
    {
        var result = await Task.Run(() => { var document = ImageDocument.Open(path); try { using var image = document.CloneOriginal(); return (document, Preview(image)); } catch { document.Dispose(); throw; } });
        Dispose(); Document = result.document; PreviewBytes = result.Item2; Edits.Clear(); undo.Clear(); redo.Clear(); Export = new(); Width = Document.Info.Width; Height = Document.Info.Height;
    }
    private void Commit(MagickImage image, byte[] preview, State state)
    {
        working?.Dispose(); working = image;
        PreviewBytes = preview; Width = image.Width; Height = image.Height;
        Edits.Clear(); Edits.AddRange(state.Edits); Export = state.Export;
    }
    private void Remember()
    {
        undo.Add(Snapshot()); redo.Clear();
        // Store commands and shared masks, never a full raster for each history entry.
        if(undo.Count > 32) undo.RemoveAt(0);
    }
    public Task SetFilterAsync(FilterPreset? preset) =>
        ReplaceEffectAsync<FilterEdit>(preset is null ? null : new(preset.Value));

    public Task SetAdjustmentsAsync(ColorAdjustEdit value) =>
        ReplaceEffectAsync<ColorAdjustEdit>(value == new ColorAdjustEdit() ? null : value);

    private Task ReplaceEffectAsync<T>(T? effect) where T : ImageEdit
    {
        var next = Edits.ToList();
        var index = next.FindIndex(edit => edit is T);
        if (index < 0 && effect is not null)
            return ApplyStateAsync(new([..Edits, effect], Export), effect, true, default);
        if (index < 0 || Equals(next[index], effect)) return Task.CompletedTask;
        if (effect is null) next.RemoveAt(index);
        else next[index] = effect;
        return ApplyStateAsync(new(next.ToArray(), Export), null, false, default);
    }

    public Task ApplyAsync(ImageEdit? edit, bool reset = false, CancellationToken token = default)
    {
        if (Document is null) return Task.CompletedTask;
        if (!reset && edit is FilterEdit filter && ActiveFilter.HasValue) return SetFilterAsync(filter.Preset);
        if (!reset && edit is ColorAdjustEdit adjustments)
        {
            if (adjustments == new ColorAdjustEdit() || Edits.Any(item => item is ColorAdjustEdit))
                return SetAdjustmentsAsync(adjustments);
        }
        var next = new State(reset ? [] : edit is null ? Edits.ToArray() : [..Edits, edit], reset ? new() : Export);
        return ApplyStateAsync(next, edit, !reset && edit is not null, token);
    }

    private async Task ApplyStateAsync(State next, ImageEdit? appended, bool useWorking, CancellationToken token)
    {
        if (Document is not { } document) return;
        var result = await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            var appendToCache = useWorking && working is not null;
            var image = appendToCache ? (MagickImage)working!.Clone() : ImagePipeline.Render(document, next.Edits, token);
            try
            {
                if (appendToCache) ImagePipeline.Apply(image, appended!, token);
                token.ThrowIfCancellationRequested();
                return (image, Preview(image));
            }
            catch { image.Dispose(); throw; }
        }, token);
        if (token.IsCancellationRequested)
        {
            result.image.Dispose();
            token.ThrowIfCancellationRequested();
        }
        Remember(); Commit(result.image,result.Item2,next);
    }

    public Task<AdjustmentPreview> PrepareAdjustmentPreviewAsync(CancellationToken token = default)
    {
        var index = Edits.FindIndex(edit => edit is ColorAdjustEdit);
        if (index < 0)
            return Task.FromResult(new AdjustmentPreview(PreviewBytes!, Width, Height, []));

        // Give the worker its own original so closing or opening another file is safe.
        token.ThrowIfCancellationRequested();
        var image = Document!.CloneOriginal();
        var prefix = Edits.Take(index).ToArray();
        var suffix = Edits.Skip(index + 1).ToArray();
        return Task.Run(() =>
        {
            using (image)
            {
                foreach (var edit in prefix) ImagePipeline.Apply(image, edit, token);
                token.ThrowIfCancellationRequested();
                return new AdjustmentPreview(Preview(image), image.Width, image.Height, suffix);
            }
        });
    }

    public sealed record AdjustmentPreview(byte[] Baseline, uint Width, uint Height, ImageEdit[] LaterEdits)
    {
        public byte[] Render(ColorAdjustEdit value, CancellationToken token = default)
        {
            using var image = new MagickImage(Baseline);
            ImagePipeline.Apply(image, value, token);
            var width = Width;
            var height = Height;
            foreach (var edit in LaterEdits)
            {
                switch (edit)
                {
                    case CropEdit crop:
                        var x = (uint)((ulong)crop.X * image.Width / width);
                        var y = (uint)((ulong)crop.Y * image.Height / height);
                        var right = (uint)Math.Ceiling(((double)crop.X + crop.Width) * image.Width / width);
                        var bottom = (uint)Math.Ceiling(((double)crop.Y + crop.Height) * image.Height / height);
                        ImagePipeline.Apply(image, new CropEdit(x, y, Math.Min(right, image.Width) - x, Math.Min(bottom, image.Height) - y), token);
                        (width, height) = (crop.Width, crop.Height);
                        break;
                    case ResizeEdit resize:
                        var scale = Math.Min(1, Math.Min((double)image.Width / width, (double)image.Height / height));
                        scale = Math.Min(scale, Math.Min(1600d / resize.Width, 1200d / resize.Height));
                        ImagePipeline.Apply(image, new ResizeEdit((uint)Math.Max(1, Math.Round(resize.Width * scale)), (uint)Math.Max(1, Math.Round(resize.Height * scale))), token);
                        (width, height) = (resize.Width, resize.Height);
                        break;
                    case RotateEdit rotate when rotate.Degrees % 180 != 0:
                        ImagePipeline.Apply(image, edit, token);
                        (width, height) = (height, width);
                        break;
                    case AxoVisuals.Core.AI.BackgroundEdit background:
                        ImagePipeline.Apply(image, background with { Feather = background.Feather * image.Width / width }, token);
                        break;
                    default:
                        ImagePipeline.Apply(image, edit, token);
                        break;
                }
            }
            token.ThrowIfCancellationRequested();
            return Preview(image);
        }
    }
    public void SetMetadata(AxoVisuals.Core.Metadata.MetadataFields fields)
    {
        Remember(); Export = Export with { Fields = fields, Metadata = MetadataPolicy.Keep };
    }
    public async Task UndoAsync() => await RestoreAsync(undo,redo);
    public async Task RedoAsync() => await RestoreAsync(redo,undo);
    private async Task RestoreAsync(List<State> source, List<State> destination)
    {
        if(Document == null || source.Count == 0) return;
        var state = source[^1];
        var result = await Task.Run(() => { var image = ImagePipeline.Render(Document,state.Edits); try { return (image,Preview(image)); } catch { image.Dispose(); throw; } });
        destination.Add(Snapshot()); source.RemoveAt(source.Count-1); Commit(result.image,result.Item2,state);
    }
    public async Task<byte[]> EncodeAsync(CancellationToken token = default)
    {
        if(Document == null) throw new InvalidOperationException("Open an image first.");
        var options = Export;
        return await Task.Run(() => { token.ThrowIfCancellationRequested(); using var image = working != null ? (MagickImage)working.Clone() : ImagePipeline.Render(Document,Edits,token); return ImagePipeline.Encode(image,options); },token);
    }
    public async Task<(byte[] Bytes, uint Quality, bool TargetReached)> EncodeToTargetAsync(long targetBytes, CancellationToken token = default)
    {
        if(Document == null) throw new InvalidOperationException("Open an image first.");
        var options = Export;
        return await Task.Run(() => { token.ThrowIfCancellationRequested(); using var image = CloneWorking(token); return ImagePipeline.EncodeToTarget(image,options,targetBytes,token); },token);
    }
    public Task<TargetResizeResult> MeasureResizeAsync(ExportOptions options, long targetBytes, CancellationToken token = default)
    {
        return Task.Run(() =>
        {
            using var image = CloneWorking(token);
            return ImagePipeline.ResizeToTarget(image, options, targetBytes, token);
        }, token);
    }

    public MagickImage CloneWorking(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (Document is null) throw new InvalidOperationException("Open an image first.");
        return working is null ? Document.CloneOriginal() : (MagickImage)working.Clone();
    }
    public async Task<byte[]> FullPreviewAsync()
    {
        if(Document == null) throw new InvalidOperationException("Open an image first.");
        return await Task.Run(() => { using var image = working != null ? (MagickImage)working.Clone() : ImagePipeline.Render(Document,Edits); image.Settings.SetDefine(MagickFormat.Png,"compression-level","1"); return image.ToByteArray(MagickFormat.Png); });
    }
    public void Dispose() { working?.Dispose(); working = null; Document?.Dispose(); Document = null; }
}
