<p align="center">
  <img src="PakForge/Resources/Icon/PakForge.png" alt="PakForge Icon" width="112" />
</p>

<h1 align="center">PakForge</h1>

<p align="center">
  <strong>Modern Unreal Engine 4 &amp; 5 Asset Explorer, 3D World &amp; Animation Studio, and Patch Delta Workbench</strong><br/>
  Built with .NET 10, Avalonia UI 11, OpenGL PBR, CUE4Parse &amp; DiffPlex.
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

Designed for fast datamining and asset inspection workflows, PakForge combines a virtualized explorer, a **GPU-accelerated 3D World, Mesh & Animation Studio** (`.umap`, `StaticMesh`, `SkeletalMesh`, `AnimSequence` / `AnimMontage` / `AnimComposite`), multi-tab asset inspectors, and a native **Snapshot & Patch Delta** system with dual-view **OLD vs NEW** diffing for both structured text/JSON and decoded `Texture2D` images.

---

## Key Features

### GPU-Accelerated 3D World, Mesh & Animation Studio
- **3D World Viewer (`.umap`)**: Open Unreal levels directly inside the 3D viewport with full actor placement, attachment hierarchies (`AttachParent`), instanced foliage/props (`InstancedStaticMesh`), per-component `OverrideMaterials`, shared mesh/texture deduplication, and automatic camera framing on the main playable area.
- **Physically Based PBR Engine**: Cook-Torrance GGX shading with tangent-space Normal Maps (BC5/BGRA swizzle), ORM/Roughness/Metallic/AO maps, Emissive, ACES Filmic tone mapping, trilinear mipmaps, and specialized **Hair**, **Subsurface Skin**, **Foliage**, **ClearCoat/Eye**, and **Unlit** profiles with dedicated translucent and alpha-cutout passes.
- **Real-Time Soft Shadows & `.umap` Scene Lights**: 3072×3072 directional shadow maps with 5×5 PCF soft filtering across worlds, static meshes, and animated characters, plus real-time illumination from `.umap` **`PointLight`**, **`SpotLight`**, and **`DirectionalLight`** components with instant dock toggles.
- **3D Viewport Picking & Searchable Scene Hierarchy**: Click any actor or part directly in the 3D viewport to highlight it with a crisp orange Fresnel rim and auto-scroll to it in the virtualized **Hierarchy** panel (with live search, eye visibility toggles, per-part removal, and Exposure control).
- **3D Skeletal Animations & Docked Timeline**: Play `AnimSequence`, `AnimMontage`, and `AnimComposite` assets directly on loaded characters with real-time GPU skinning (up to 220 bones), synchronized multi-part character animation (Head, Body, Legs, Accessories), bundled native **ACL** decompression (`CUE4Parse-Natives.dll`), a full-width bottom **Animation Timeline** (transport controls, frame scrubber, timecode readout, `0.25×–2.0×` speed, Bind Pose reset), and an **Animations Queue**.
- **Multi-Part Character Composition & Centralized 3D Export**: Assemble modular characters via **Append Mode** or multi-select right-click (`Add to 3D Scene`), switch shading modes (`Textured`, `Unlit`, `Clay`, `Wireframe`, `Normals`), inspect individual **LODs**, and export directly as **glTF Binary (`.glb`)**, **ActorX Mesh (`.psk` / `.pskx`)**, or **ActorX Animation (`.psa`)**.
- **Smooth 60 FPS Navigation**: `WASD` + `Q/E` free-fly (`Shift` boost / `Ctrl` precision), natural free-look in `.umap` worlds, orbit/pan/zoom on models, click-to-pick, and double-click camera reset.

### Game Profiles & Archive Mounting
- **Persistent Game Profiles**: Save multiple UE4/UE5 game configurations (`%AppData%\PakForge\profiles.json`) with `Paks` directory, searchable `EGame` engine version, Main AES key, Dynamic GUID → AES keys, `.usmap` mappings, and default export directory.
- **Mount Modes**: Mount the full archive (`All`) or mount directly in **`New + Mod`**, **`New`**, **`Modified`**, or **`Removed`** mode by selecting a previous `.pfsnap` snapshot.

### Virtual Explorer, Instant Search & Workspace Layout
- **Semantic Virtual Directory Tree**: Multi-layer filled vector folder icons (Config, Audio, Blueprints, Localization, Materials, Movies, Textures, Meshes, Maps, Effects, Animations, Data, Characters, Plugins) and color-coded file badges with encrypted entry indicators.
- **Fast Global Search & Multi-Select**: Filter across hundreds of thousands of virtual files by path, archive container, extension, or **Regex**, with `Ctrl`/`Shift` multi-selection and context menu actions.
- **Flexible IDE Layout**: Toggle **Explorer Sidebar**, **Asset List Panel**, and **Focus Mode** from the `View` menu, or click the **Expand / Restore** button in the inspector header to maximize the 3D, Texture2D, or JSON viewer in one click.
- **Batch Export**: Export filtered assets in bulk as **`JSON`**, **`Raw`**, or **`PNG`**, preserving relative directory structure.

### Multi-Tab Smart Asset Inspector
1. **`{ } JSON`**: `AvaloniaEdit` viewer with custom dark JSON syntax highlighting, line numbers, `Ctrl+F` search panel, clipboard copy, and `.json` export. Supports `.uasset`, `.umap`, `.locres`, `.ini`, and `.json`.
2. **`Texture2D`**: Studio preview on a dark alpha checkerboard canvas with mouse-wheel zoom, **RGBA / RGB / R / G / B / A** channel isolation, floating metadata pills, and **PNG / DDS** export.
3. **`3D Mesh`**: Contextual GPU-accelerated 3D World, Mesh & Animation Studio with floating metrics, compact vector SVG studio dock, Scene Hierarchy, and docked Animation Timeline.
4. **`DataTable`**: Automatic structured table viewer for `UDataTable`, `UStringTable`, and **`.locres` localization files** (`Namespace`, `Key`, `LocalizedText`) with live row filtering and **CSV** export.
5. **`Hex / Raw`**: Formatted hexadecimal + ASCII byte viewer with raw binary export.
6. **`OLD vs NEW` (Dual-View Diff)**:
   - **Text / JSON Side-by-Side Diff** powered by **`DiffPlex`** (Myers algorithm) with synchronized line numbers and color-coded removals, modifications, and additions.
   - **Visual Texture2D Diff**: Side-by-side `OLD | NEW` image comparison plus a **Pixel Diff Heatmap** mode highlighting modified pixels and exact percentage of pixels changed.

### Snapshots & Patch Delta System (`.pfsnap`)
- **Quick Save Snapshot**: Compresses the entire virtual file index into a lightweight GZip `.pfsnap` file (`~1–4 MB`) in under a second.
- **Smart Snapshot**: Caches parsed JSONs of filtered assets (`.uasset`, `.umap`, `.locres`, `.ini`, `.json`) inside the `.pfsnap` so you can view **OLD vs NEW** text diffs after a patch without keeping full game backups.
- **Compare with Old Profile**: Mount a previous game version's profile alongside the current one for **full live OLD vs NEW diffing** across both text/JSON and `Texture2D` images.
- **Patch Delta Report**: Export a clean `.txt` summary listing all New, Modified (with size changes), and Removed files.

---

## Dependencies & Credits

Special thanks to the open-source libraries that power **PakForge**:

- **[CUE4Parse](https://github.com/FabianFG/CUE4Parse)** & **`CUE4Parse-Conversion`** — Core Unreal Engine 4 & 5 archive/IoStore/package parser, `.locres` localization reader, texture/mesh/animation decoder, and glTF/PSK/PSA exporter.
- **[Avalonia UI](https://avaloniaui.net/)** (`Avalonia`, `Avalonia.Controls.DataGrid`, `AvaloniaEdit`) — Cross-platform .NET UI framework, OpenGL viewport hosting, and syntax-highlighted JSON editor.
- **[DiffPlex](https://github.com/mmanela/diffplex)** — High-performance Myers diff engine powering the side-by-side `OLD vs NEW` text/JSON comparison.
- **[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)** — Lightweight MVVM source generators and commands.
- **[.NET 10](https://dotnet.microsoft.com/)** & **[xUnit](https://xunit.net/)** — Runtime and automated test suite.

---

## License

Distributed under the MIT License. See [LICENSE](LICENSE) for more information.
