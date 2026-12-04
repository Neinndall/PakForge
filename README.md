<p align="center">
  <img src="PakForge/Resources/Icon/PakForge.png" alt="PakForge Icon" width="112" />
</p>

<h1 align="center">PakForge</h1>

<p align="center">
  <strong>Modern Unreal Engine 4 &amp; 5 Asset Explorer, 3D World &amp; Animation Studio, Audio Studio &amp; Patch Delta Workbench</strong><br/>
  Built with .NET 10, Avalonia UI 11, OpenGL PBR, CUE4Parse, NAudio, vgmstream &amp; DiffPlex.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet" alt=".NET 10" />
  <img src="https://img.shields.io/badge/Avalonia_UI-11.2-8B5CF6?style=flat-square&logo=avalonia" alt="Avalonia UI" />
  <img src="https://img.shields.io/badge/Unreal_Engine-UE4_%7C_UE5-0EA5E9?style=flat-square&logo=unrealengine" alt="UE4 / UE5" />
  <img src="https://img.shields.io/badge/3D_Engine-OpenGL_PBR-F59E0B?style=flat-square&logo=opengl" alt="OpenGL PBR" />
  <img src="https://img.shields.io/badge/License-MIT-10B981?style=flat-square" alt="MIT License" />
</p>

---

## Overview

**PakForge** is a sleek, IDE-inspired desktop application for exploring, previewing, extracting, and comparing game archives (`.pak`, `.utoc` / `.ucas` IoStore) from Unreal Engine 4 and Unreal Engine 5 titles.

Designed for fast datamining and asset inspection workflows, PakForge combines a virtualized explorer with **per-profile pinned Favorites** and **in-file Content Search**, a **GPU-accelerated 3D World, Mesh & Animation Studio** (`.umap`, `StaticMesh`, `SkeletalMesh`, `AnimSequence` / `AnimMontage` / `AnimComposite`), an integrated **Audio Studio** for UE4/UE5 and Wwise banks, multi-tab asset inspectors (including standalone image & `.svg` preview), configurable **Export Settings**, and a native **Snapshot & Patch Delta** system with IDE-grade **OLD vs NEW** diffing.

---

## Key Features

### GPU-Accelerated 3D World, Mesh & Animation Studio
- **3D World Viewer (`.umap`) & Procedural Maps (`UPaperTileMap`)**: Open Unreal levels directly inside the 3D viewport with full actor placement, attachment hierarchies (`AttachParent`), instanced foliage/props (`InstancedStaticMesh`), per-component `OverrideMaterials`, and shared mesh/texture deduplication — plus **Dead by Daylight Procedural Map Generation** across all realms with exact `Seed` layout parity, gameplay actors (generators, pallets, hooks, totems, chests, lockers, exit gates, hatch), authentic realm lighting, and an in-viewport **`Seed` / `Regenerate` / `Randomize`** panel.
- **High-FPS GPU Rendering**: Static 3072×3072 Shadow Map caching, 6-plane frustum culling, section-batched PBR material binding, and opaque/translucent pass skipping keep large worlds and procedural maps smooth while flying around.
- **Physically Based PBR Engine**: Cook-Torrance GGX shading with tangent-space Normal Maps (BC5/BGRA swizzle), ORM/Roughness/Metallic/AO maps, Emissive, ACES Filmic tone mapping, trilinear mipmaps, and specialized **Hair**, **Subsurface Skin**, **Foliage**, **ClearCoat/Eye**, and **Unlit** profiles with dedicated translucent and alpha-cutout passes.
- **Real-Time Soft Shadows & `.umap` Scene Lights**: 3072×3072 directional shadow maps with 5×5 PCF soft filtering across worlds, static meshes, and animated characters, plus real-time illumination from `.umap` **`PointLight`**, **`SpotLight`**, and **`DirectionalLight`** components with instant dock toggles.
- **3D Viewport Picking & Searchable Scene Hierarchy**: Click any actor or part directly in the 3D viewport to highlight it with a crisp orange Fresnel rim and auto-scroll to it in the virtualized **Hierarchy** panel (with live search, eye visibility toggles, per-part removal, and Exposure control).
- **3D Skeletal Animations & Docked Timeline**: Play `AnimSequence`, `AnimMontage`, and `AnimComposite` assets directly on loaded characters with real-time GPU skinning (up to 220 bones), synchronized multi-part character animation (Head, Body, Legs, Accessories), bundled native **ACL** decompression (`CUE4Parse-Natives.dll`), a full-width bottom **Animation Timeline** (transport controls, frame scrubber, timecode readout, `0.25×–2.0×` speed, Bind Pose reset), and an **Animations Queue**.
- **Multi-Part Character Composition & Centralized 3D Export**: Assemble modular characters via **Append Mode** or multi-select right-click (`Add to 3D Scene`), switch shading modes (`Textured`, `Unlit`, `Clay`, `Wireframe`, `Normals`), inspect individual **LODs**, and export directly as **glTF Binary (`.glb`)**, **ActorX Mesh (`.psk` / `.pskx`)**, or **ActorX Animation (`.psa`)**.
- **Smooth 60 FPS Navigation**: `WASD` + `Q/E` free-fly (`Shift` boost / `Ctrl` precision), natural free-look in `.umap` worlds, orbit/pan/zoom on models, click-to-pick, and double-click camera reset.

### Audio Studio (UE4/UE5 & Wwise)
- **Interactive Waveform Player**: Built-in contextual **Audio** tab featuring an interactive click/drag waveform scrubber (including direct PCM/Float `WAVE_FORMAT_EXTENSIBLE` peak rendering), Play/Pause, Stop, Loop, volume slider, and live timecode readout.
- **Native UE4/UE5 & Wwise Format Support**: Inspect and play `USoundWave` (`.ogg`, `.wav`, `.binka`, `.rada`), Wwise SoundBanks (`.bnk`, `.pck`), `UAkMediaAssetData`, `AkAudioBank`, direct `AkAudioEvent` (`.uasset`) stream playback, and loose audio files (`.wem`, `.wav`, `.ogg`, `.mp3`, `.binka`, `.rada`) powered by **NAudio**, **NVorbis**, and bundled **`vgmstream`**.
- **Wwise v154 HIRC & Event Name Resolution**: Automatically resolves Wwise event names via 32-bit FNV-1 hashing, `HIRC` graph traversal, and `AkAudioBank` `IncludedEventNames` correlation, tagging tracks with searchable **`VO`**, **`AMB`**, **`MUS`**, **`UI`**, and **`SFX`** category pills.
- **Audio Export**: Export single tracks or entire soundbanks directly to decoded **WAV** or original **Raw** streams.

### Game Profiles & Archive Mounting
- **Persistent Game Profiles**: Save multiple UE4/UE5 game configurations (`%AppData%\PakForge\profiles.json`) with `Paks` directory, searchable `EGame` engine version, Main AES key, Dynamic GUID → AES keys, `.usmap` mappings, default export directory, and per-profile **Pinned Favorites**.
- **Static Mapping Generation (`.usmap`)**: Generate Unreal Engine 4.18+ / UE5 `.usmap` reflection mappings offline directly from `*-Win64-Shipping.exe` via `Settings -> Generate Static Mappings (.usmap)...` or inside **Profile Settings** (auto-detecting the game executable, supporting `ZStandard`/`Brotli`/`Oodle`/`None` compression, and optionally assigning the generated `.usmap` straight to the active profile).
- **Mount Modes**: Mount the full archive (`All`) or mount directly in **`New + Mod`**, **`New`**, **`Modified`**, or **`Removed`** mode by selecting a previous `.pfsnap` snapshot.

### Virtual Explorer, Favorites, Content Search & Smart Export
- **Semantic Virtual Directory Tree**: Multi-layer filled vector folder icons (Config, Audio, Blueprints, Localization, Materials, Movies, Textures, Meshes, Maps, Effects, Animations, Data, Characters, Plugins) and color-coded file badges with encrypted entry and favorite indicators.
- **Pinned Favorites (Folders & Files)**: Collapsible per-profile **`FAVORITES`** section in the Explorer sidebar supporting both folders and individual files, with one-click jump/open navigation, custom aliases, up/down reordering, right-click Add/Remove menus, and automatic dimming for paths missing in newer mounts.
- **Instant Path, Multi-Term, Regex & In-File Content Search**: Filter across hundreds of thousands of virtual files by path, extension, archive container, multi-term `AND` / `-exclusion` / quoted queries, or **Regex**, with automatic **`Filter Tree`** Explorer pruning (`SEARCH TREE` / `CONTENT TREE`), inline relative paths, or toggle **`Content`** (with an optional **`+ .uasset`** toggle) to scan inside text, config, localization (`.ini`, `.json`, `.txt`, `.cfg`, `.xml`, `.csv`, `.locres`, `.svg`) and `.uasset`/`.umap`/`.uexp` packages in parallel with live **Cancel** support.
- **Flexible IDE Layout**: Toggle **Explorer Sidebar**, **Asset List Panel**, and **Focus Mode** from the `View` menu, or click **Expand / Restore** in the inspector header to maximize any viewer in one click.
- **Export Settings & Adaptive Smart Export**: Configure default output formats (`PNG`/`DDS`/`TGA`/`WebP`, `glTF`/`ActorX`, `PSA`, `WAV`/`Raw`), folder layout (*Preserve Folders* or *Flat*), and auto-open behavior in `Settings -> Export Settings...`, and export folders or single/multi-selected assets via adaptive right-click menus with status-bar **Cancel**.

### Multi-Tab Smart Asset Inspector
1. **`{ } JSON`**: `AvaloniaEdit` viewer with custom dark JSON syntax highlighting, line numbers, `Ctrl+F` search panel, clipboard copy, and `.json` export. Supports `.uasset`, `.umap`, `.locres`, `.ini`, `.json`, and `.svg` XML.
2. **`Texture2D`**: Studio preview for `UTexture2D` and standalone images (`.png`, `.jpg`, `.jpeg`, `.webp`, `.bmp`, `.gif`, `.tga`, `.tif`, `.tiff`, `.ico`, and high-DPI vector `.svg`) on a dark alpha checkerboard canvas with mouse-wheel zoom, **RGBA / RGB / R / G / B / A** channel isolation, floating metadata pills, and **PNG / DDS** export.
3. **`3D Mesh`**: Contextual GPU-accelerated 3D World, Mesh & Animation Studio with floating metrics, compact vector SVG studio dock, Scene Hierarchy, and docked Animation Timeline.
4. **`DataTable`**: Automatic structured table viewer for `UDataTable`, `UStringTable`, and **`.locres` localization files** (`Namespace`, `Key`, `LocalizedText`) with live row filtering and **CSV** export.
5. **`Hex / Raw`**: Formatted hexadecimal + ASCII byte viewer with raw binary export.
6. **`Audio`**: Contextual Audio Studio with interactive waveform scrubber, embedded Wwise bank tracklist, category filters, and WAV/Raw export.
7. **`OLD vs NEW` (IDE-Grade Diff)**:
   - **Text / JSON Split & Unified Diff** powered by **`DiffPlex`** (Myers algorithm) with automatic unchanged-line folding (`Changes Only`), colored diff gutters, hunk navigation, live search, and one-click **Copy Patch**.
   - **Visual Texture2D Diff**: Side-by-side `OLD | NEW` image comparison plus a **Pixel Diff Heatmap** mode highlighting modified pixels and exact percentage of pixels changed.

### Snapshots & Patch Delta System (`.pfsnap`)
- **Unified Streaming Snapshots (`.pfsnap`)**: Compresses the full virtual index alongside on-demand parsed JSONs of all readable assets in a single streaming ZIP snapshot (backward-compatible with earlier GZip snapshots) with real-time progress and **Cancel** support.
- **Filtered Explorer `DIFF TREE`**: Automatically prunes and recounts the Explorer tree when a Patch Delta or Archive filter is active (`New + Mod`, `New`, `Modified`, `Removed`).
- **Compare with Old Profile**: Mount a previous game version's profile alongside the current one for **full live OLD vs NEW diffing** across both text/JSON and `Texture2D` images.
- **Patch Delta Report**: Export a clean `.txt` summary listing all New, Modified (with size changes), and Removed files.

---

## Dependencies & Credits

Special thanks to the open-source libraries that power **PakForge**:

- **[CUE4Parse](https://github.com/FabianFG/CUE4Parse)** & **`CUE4Parse-Conversion`** — Core Unreal Engine 4 & 5 archive/IoStore/package parser, `.locres` localization reader, texture/mesh/animation decoder, and glTF/PSK/PSA exporter.
- **[Avalonia UI](https://avaloniaui.net/)** (`Avalonia`, `Avalonia.Controls.DataGrid`, `AvaloniaEdit`) — Cross-platform .NET UI framework, OpenGL viewport hosting, and syntax-highlighted JSON editor.
- **[DiffPlex](https://github.com/mmanela/diffplex)** — High-performance Myers diff engine powering the Split & Unified `OLD vs NEW` text/JSON comparison.
- **[NAudio](https://github.com/naudio/NAudio)**, **[NVorbis](https://github.com/NVorbis/NVorbis)** & **[vgmstream](https://github.com/vgmstream/vgmstream)** — Real-time audio playback and decoding for Wwise (`.wem`, `.bnk`, `.pck`) and UE5 (`BINKA`, `RADA`) audio streams.
- **[SixLabors.ImageSharp](https://github.com/SixLabors/ImageSharp)** & **[Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia)** — Standalone raster image and vector `.svg` decoding and multi-format export.
- **[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)** — Lightweight MVVM source generators and commands.
- **[.NET 10](https://dotnet.microsoft.com/)** & **[xUnit](https://xunit.net/)** — Runtime and automated test suite.

---

## License

Distributed under the MIT License. See [LICENSE](LICENSE) for more information.
