# ScopeForge

Generates Arsenal-format mods that replace the **reticle texture** of the
Helldivers 2 "Scopes"-style mods for every in-game scope, while reusing the
template's shader material, other textures and casing patches.

The template (default: `G:\Scopes.zip`) is read at export time. Only the reticle
entry's pixel blob is replaced; every patch file, entry row and the `.patch_N`
bytes stay identical to the template, so offsets/sizes remain valid.

## Build (single-file exe)

    dotnet publish -c Release -r win-x64 --self-contained `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true

Output: `bin\Release\net10.0-windows\win-x64\publish\ScopeForge.exe`

`tools\texconv.exe` is embedded and extracted on first use.

## GUI

    ScopeForge.exe

The GUI auto-detects `G:\Scopes.zip`. Set the template via File > Choose
template.

Per sight you can add several images (each becomes its own Arsenal sub-option,
plus an "Original"). Use Tools > *Add probe pattern to every sight* to insert a
calibration grid (concentric rings labelled by fraction, cross lines, corner
markers) into every sight.

The preview panel is interactive: drag the image with the mouse to move it.
The drag offset is stored per image and applied when exporting the texture
(scaled by the sight's visible fraction), so the reticle moves in game too;
the "Centre image" button resets it. The "Edit pixels..."
button opens a pixel editor for the selected image: pick a colour (Black,
White, Red, Green, Blue, Yellow, Magenta, Cyan), choose a brush radius, drag
over the image to paint, or press Clear to erase to black. OK saves the
edited image back to its source file (as PNG) and refreshes the preview.

Options:
- Natural brightness / opacity — what the "Natural" colour preset uses.
- "Colour-correct images (convert sRGB to linear)" — tick off if you want raw
  sRGB bytes stored instead of linear values.
- "Also write a .zip I can drop into Arsenal" (default on).
- Reticle size controls: "Fit the sight" (default), "Like the original" (uses the
  size the template's own artwork occupies), or any % from 5 to 200. Values above
  100% enlarge the image past the canvas, so the lens shows a zoomed-in centre.
  The image size box under the preview, mouse-wheel over the preview, and
  "Centre image" button control the same values.

### Export extras and Import mod folder

Each export also writes, next to the mod output folder:

- a `source` folder containing the original (uncompressed) image files,
  under `source\<scope>\<file>`;
- a `scopeforge` JSON file describing every image: scope, name, source path,
  offset (x/y), effective size, intensity and opacity.

Use **File > Import mod folder...** to load a previously exported mod folder:
the current template stays the template, and the images listed in the
`scopeforge` file are restored into the matching sights (the uncompressed
copies from `source` are used as the image sources, and each image's
recorded offset and size are restored).

**File > Create minimal template...** (or `--trim <dest> --template <src> [scope ...]`)
writes a trimmed copy of the current template, keeping only the folders each
scope needs (reticle, material, clear, no-casing and always-included folders),
so unused scope folders/files are dropped.

### Headless build

    ScopeForge.exe --build --template <Scopes.zip|folder> --out <dir>
      --image <scope>=<png> [--image ...] [--probe <scope>] [--probe-all]
      [--size <scope>=<pct>] [--raw] [--no-zip] [--name <text>]

Scopes: 10x, 4x, 2x, 1point5, mk2, reflex, holo, support, railgun, maxigun,
ironsight.

Trim a template (CLI, only the folders each scope needs are copied):

    ScopeForge.exe --trim <dest> --template <Scopes.zip|folder> [scope ...]

Scopes to keep can be given (default: all). The same is available in the GUI
via **File > Create minimal template...**.

## Tuning notes (measured)

The reticle texture maps 1:1 onto the sight's reticle plane. The plane does not
always fit the lens:

| scope | fraction of the canvas that is actually visible |
|---|---|
| 10x | ~0.54 (plane ~1.8x the lens) |
| reflex | ~0.88 (window is a tall rectangle) |
| support | ~0.99 |
| 4x | ~0.85 |
| 1.5x | ~0.65 |
| mk2 | ~0.70 |
| holo | ~0.90 |
| 2x | ~0.60 |
| railgun | ~0.50 |
| maxigun, ironsight | 1.0 (not measured) |

The default reticle size ("Fit the sight") therefore shrinks an image to that
fraction so nothing important gets cropped. "Like the original" restores the
stock artwork's footprint.

The calibration probe was generated with full-canvas images to measure the
above in game.
