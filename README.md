# CubeGuide

A WPF desktop app (.NET 10) that aims to guide you step by step through solving your real 3×3 Rubik's cube. The user interface is in Turkish.

## Running

**Without a terminal:** double-click `publish\CubeGuide.Desktop.exe` (you can put a shortcut on the desktop). The `publish` folder is not part of the repository; create it with the command below. The .NET 10 Desktop Runtime must be installed.

To build the exe (again) after code changes:

```powershell
dotnet publish src/CubeGuide.Desktop -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish
```

During development:

```powershell
dotnet run --project src/CubeGuide.Desktop    # app
dotnet test                                   # tests
```

## Project layout

| Project | Content |
|---|---|
| `src/CubeGuide.Core` | Pure C# (no WPF dependency). Cube state, moves, validation, scrambling, Turkish instructions. |
| `src/CubeGuide.Desktop` | WPF interface, ViewModels (CommunityToolkit.Mvvm), 3D drawing (HelixToolkit.Wpf 3.1.2). |
| `src/CubeGuide.Solver` | Adapter for the Kociemba two-phase solver + MIT code copied unmodified (`ThirdParty/RubiksCube`, see `NOTICE.md`). |
| `src/CubeGuide.Vision` | OpenCvSharp4 (Apache-2.0): camera stream (`WebcamSource`), color sampling from a grid, blur/glare detection (`FaceSampler`), a synthetic camera for tests. |
| `tests/CubeGuide.Tests` | xUnit tests (Core, solver, step tracking, JSON, scanning, OpenCV, real cube photos). |

### Camera scanning (stage 3)

- `Core/Scanning/ScanSession.cs`: order and orientation of the 6 faces (which face toward the camera, which one up), 90° rotation.
- `Core/Scanning/ScanColorClassifier.cs`: center squares become the reference colors for the current lighting; the Hungarian algorithm finds the best assignment under the "exactly 9 of each color" constraint; close calls are marked "uncertain".
- `Core/Scanning/LabColor.cs`: brightness-independent color distance (a/(L+16), b/(L+16)).
- `Core/Scanning/StabilityTracker.cs`: reports "stable" when the colors do not change for a few frames.
- `Core/Scanning/ScanOrientationFixer.cs`: finds faces held sideways (tries all 4⁶ orientation combinations); if there is a single solution, it corrects them and adds a note.
- `Vision/StickerDetector.cs`: finds stickers automatically (edges + local threshold → square candidates → 3×3 lattice fit). The cube may be tilted, far, off-center or stickerless; if nothing is found, it falls back to a fixed grid.
- `Vision/GridFitDetector.cs`: second detector that slides a 3×3 grid template over the image, for stickerless (especially pastel) cubes where individual squares cannot be separated.
- `Vision/FaceSampler.cs`: cell reading (median Lab), glare vs. bright white distinction (border ring), contrast-normalized sharpness measure, 4-corner perspective correction for photos, image loading from paths with Turkish characters.
- `Vision/SyntheticCubeRenderer.cs`: realistic synthetic camera images for tests (tilt, perspective, uneven light, white balance, glare, noise, blur, cluttered background).
- `Desktop/ScanWindow.xaml`: live view (mirrored) + detected sticker marks + 3D orientation guide + photo fallback. Analysis runs in the background. Scanned colors are transferred to the main screen; no solution can be created until the user confirms they checked them.
- `Desktop/Diagnostics/ScanDiagnostics.cs`: test-period diagnostics. Captured camera frames, read colors and performance measurements are saved **locally only**, under `%LOCALAPPDATA%\CubeGuide`.

### Design

**Structure:** a three-stage flow: 1 · Enter the cube → 2 · Check → 3 · Solve. The 3D cube is always in the middle; the right panel shows only the tools of the current stage (`MainViewModel`: `IsInputStage`, `IsReviewStage`, `IsSolveStage`). While solving, only the large move card, the instruction and the buttons remain on screen.

**Visual language, "the cube itself":** `Desktop/Themes/Theme.xaml`

- Warm paper background (`Controls/PaperBackground.xaml`); the cube's black body and colors stand out.
- Colors come from the six colors of the cube, and each has one meaning: green = continue, blue = information, orange = undo, red = error, yellow = attention. Colors that are not on the cube (purple, cyan) are not used.
- The move badge and solution chips are black-bordered stickers in the center color of the face being turned.
- The app opens with an EMPTY cube (colorless, glass-like squares). While scanning with the camera, the 3D cube on the scan screen fills in live: the face toward the camera is previewed semi-transparently with the colors read, and they become permanent once the face is accepted. In mirrored view the 3D cube is mirrored too (drawing only; saved data is not affected).
- Buttons are tactile: their surfaces move down when pressed. No neon glow; soft shadows only.

### Stage 2 files

- `Core/Solving/ICubeSolver.cs`: solver interface (Core does not know which algorithm is used).
- `Core/Solving/KociembaFaceletConverter.cs`: explicit converter between our model and the Kociemba letter string.
- `Core/Solving/SolutionFinder.cs`: validates first, gives the solver a copy, checks the returned solution with our own engine.
- `Core/Solving/SolutionPlayer.cs`: logic for "show move / show again / I did the move / previous step / back to start". The confirmed step (`CurrentStep`) and the state shown on screen (`DisplayedState`) are kept separately.
- `Core/Persistence/SessionFile.cs`: JSON save and load; every field is validated on load.

## Where to start reading

1. **`Core/FaceletGeometry.cs`**: the 3D position of every square and how move permutations are *computed*. The most important file.
2. **`Core/CubeState.cs`**: the 54-square state and `ApplyMove`.
3. **`Core/CubeValidator.cs`**: checks whether a state is physically possible.
4. **`Desktop/ViewModels/MainViewModel.cs`**: move queue and 2D/3D synchronization.
5. **`Desktop/Rendering/CubeRenderer3D.cs`**: 3D model and animation.

## Key design decisions

- **Coordinates:** X to the right (R), Y up (U), Z to the front (F). Piece positions are integers (−1, 0, 1).
- **Clockwise:** as seen looking directly at the turned face from outside. Mathematically this is −90° around the face normal.
- **Square order:** Kociemba's `URFDLB` facelet layout, which keeps the conversion to the solver simple.
- **Permutations are not written by hand.** Each square's (position, normal) pair is rotated to find its new place. The only hand-written table (corner/edge squares, `CubieDefinitions`) is cross-checked against the geometry in tests.
- **Single source of truth:** `CubeState`. The 2D net and the 3D cube are repainted from it after every change.
- **No floating-point drift:** the 3D animation applies only a temporary rotation. When it ends, the logical state is updated, all transforms are reset and colors are repainted. Pieces return to their exact starting coordinates after every move.
- **Overlapping moves:** moves pressed during an animation are queued and played in order. Color editing is disabled meanwhile.
- **Independent camera:** the view camera (Helix "turntable" mode) only changes the viewpoint and never touches `CubeState`. Face labels (`F · Ön`, `U · Üst`) show which face is which from every angle.

## What validation checks

Empty squares → 9 squares per color → distinct centers (warning if not the standard scheme) → a piece that really exists at every corner/edge position, and duplicate pieces → corner twist (orientation sum mod 3) → edge flip (mod 2) → corner/edge permutation parity.

## Roadmap

- [x] **Stage 1:** cube engine, 3D view, manual color entry, validation.
- [x] **Stage 2:** Kociemba-based solver, step-by-step tracking, JSON save.
- [x] **Stage 3:** camera + photo fallback. Verified end to end with realistic synthetic images; detection was later tuned with real camera frames.
- [ ] **Stage 3 (original plan):** live color reading with the laptop camera inside the app (primary method). A 3×3 guide grid on screen, stability check, classification by center color, user confirmation to accept a face. Photo upload (corner selection + perspective correction) remains as the fallback.
- [ ] **Stage 4:** hardening camera scanning (reflection/blur detection, asking for a retake).

## Developer tool

```powershell
CubeGuide.Desktop.exe --snapshot out.png [--scramble] [--clear] [--moves "R U R'"]
                      [--solve] [--steps "solve,show,replay,confirm,back,restart,confirm-scan"] [--load file.json]
                      [--scan-demo [--scan-faces N]] [--photo-demo]
```

`--photo-demo` saves a blurry photo into a folder with Turkish characters, loads it and exercises corner selection (`out.png.photo.txt`).
`--scan-demo` drives the whole scan flow with the synthetic camera instead of a real one and writes the result to `out.png.scan.txt`.
Actions run through the normal commands (queue + animation); the window is then saved as a PNG and closed. If a disabled command is requested, it is written to `out.png.errors.txt`.
