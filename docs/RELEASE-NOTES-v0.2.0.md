# AxoVisuals v0.2.0

## Image editing

- Adjust brightness, contrast, saturation, exposure, temperature, tint, highlights, and shadows with a live preview. Apply saves the current values as one edit. Cancel returns to the last applied state.
- Choose Grayscale, Sepia, Black & White, Vintage, Warm, Cool, or Vivid. Choosing a different filter replaces the active one. None removes the filter and keeps the other edits.
- Undo and redo committed adjustments, filter changes, and other edits in order. Redo is available through Ctrl+Y or Ctrl+Shift+Z. Hold original compares the working image with the source.

## Resize and compression

- Resize can target a file size in KB or MB. It keeps the aspect ratio, calculates suitable dimensions and encoder settings, and shows the measured size before saving. The original file is preserved.
- Convert / Compress can optimize JPEG, WebP, and AVIF quality for a target size at the current resolution. The export preview shows the actual encoded size.

## Fixes

- Background Remover cancellation reaches local inference and discards cancelled results before they can enter edit history. Some native operations finish before the app returns to Ready.
- The colored window controls handle clicks in restored, maximized, and resized windows. The title bar retains its original appearance and a separate drag area.
- Unsupported edit types now produce an error instead of being skipped.

## Windows download

Extract `AxoVisuals-0.2.0-win-x64.zip` completely and run `AxoVisuals.exe`. The portable package includes the .NET and Windows App SDK runtimes, native codecs, the verified U²-Net model for offline background removal, and license notices. Use the accompanying `.sha256` file to verify the ZIP.

Copyright © 2026 Bedirhan Bayram. Designed & Developed by Axolotl Technology. Licensed under the MIT License.
