>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

PakForge | v1.1.0

MINOR UPDATE
This update introduces a native GPU-accelerated 3D Mesh Viewer for StaticMesh and SkeletalMesh assets with multi-part character scene composition, automatic Diffuse material texture resolution, alpha-cutout rendering, and direct glTF/GLB and ActorX PSK export.

New Features
  - 3D Mesh Viewer / Add a contextual GPU-accelerated 3D Mesh tab for StaticMesh and SkeletalMesh assets with orbit, pan, zoom, and double-click camera reset.
  - Multi-Part 3D Scene / Add '+ Append' mode, right-click 'Add to 3D Scene' in the asset list, and a docked right-side Scene Parts panel to assemble modular characters (Body, Head, Legs, Accessories) with per-part visibility toggles and removal.
  - Material & Texture Support / Automatically resolve material BaseColor/Diffuse textures across parent material layers with alpha-cutout support for hair, foliage, and masked materials.
  - Shading & LOD Controls / Switch between Textured, Clay, Wireframe, and Normals shading modes, toggle Wireframe overlay and ground grid, and inspect individual mesh LOD levels.
  - 3D Mesh Export / Export inspected StaticMesh and SkeletalMesh assets directly to .glb/.glTF and .psk/.pskx formats from the studio dock.

Improvements
  - Explorer Tree / Upgrade directory tree icons to multi-layer filled vector icons with semantic folder artwork (Config, Audio, Blueprints, Localization, Materials, Movies, Textures, Meshes, Maps, Effects, Animations, Data, Characters, and Plugins) and refine expand/collapse chevrons and row spacing for a tighter IDE layout.
  - Smart Inspector / Automatically open the 3D Mesh tab when clicking StaticMesh or SkeletalMesh assets and display live scene metrics (parts, vertices, triangles, materials/textures, and bone count).
  - Asset List / Add a right-click context menu with quick actions to append meshes to the 3D scene or copy full and /Game paths.
  - Automated Tests / Expand the unit test suite with coverage for 3D bounding box computation, coordinate conversion, wireframe edge generation, and multi-part scene bounds.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

PakForge | v1.0.0.1

HOTFIX UPDATE
This hotfix introduces a cleaner Smart Inspector with collapsible 3rd-panel workflow and Texture2D Studio controls, adds quick profile Edit/Delete management in a refined top bar, streamlines the sidebar, and separates Directory/Profile Diff cleanly from Snapshots.

New Features
  - Profiles / Add quick Edit and Delete profile actions directly in the top profile bar and File menu.
  - Smart Inspector / Auto-hide the 3rd inspector panel until an asset is clicked (with a quick close button), add automatic view detection (Texture2D, OLD vs NEW for modified diffs, JSON by default including DataTables), and contextual tabs that only appear when relevant.
  - Texture2D Studio / Add floating metadata pills, a translucent bottom control dock, and mouse-wheel zoom on the texture canvas.

Improvements
  - Top Bar / Group Profile management, Mount Mode, and Batch Export into cleaner visual capsules with wider dropdowns to prevent label clipping.
  - Asset Header / Upgrade the inspector header with a large color-coded asset icon tile, export class pills, breadcrumb path, size, and archive indicator.
  - Sidebar / Streamline the left activity rail to unique actions (Save Snapshot, Directory Diff, Reset Filters, Logs, Settings) without duplicate icons or divider clutter.
  - Comparison / Separate Directory/Profile comparison into its own Compare menu and show distinct SNAPSHOT DELTA (cyan) and DIRECTORY DIFF (purple) banners.
	
>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

PakForge | v1.0.0.0

INITIAL RELEASE
PakForge is a modern, fast, IDE-inspired desktop asset explorer, dataminer, and patch delta workbench for Unreal Engine 4 & 5 games, powered by .NET 10, Avalonia UI 11, CUE4Parse, and DiffPlex.

What´s new?

  - Game Profiles / Save persistent per-game configurations with Paks directory, searchable EGame UE4/UE5 engine version, Main AES key, Dynamic GUID -> AES keys, .usmap mappings, and default export directory.
  - Mount Modes / Mount full archives (All) or mount directly in New + Mod, New, Modified, or Removed mode by selecting a previous .pfsnap snapshot.
  - Virtual Explorer / Browse virtual directory trees and asset lists with color-coded vector icons (.uasset, .umap, .uexp/.ubulk, .locres, .ini/.json, images, audio, and encrypted entry indicators).
  - Global Search & Batch Export / Search across hundreds of thousands of virtual files by path, archive container, extension, or Regex, and batch export filtered entries as JSON, Raw, or PNG.
  - JSON Inspector / Inspect .uasset, .umap, .locres, .ini, and .json files in a dark syntax-highlighted AvaloniaEdit viewer with line numbers, Ctrl+F search, copy, and .json export.
  - Texture2D Viewer / Preview decoded Texture2D assets on a dark alpha checkerboard canvas with zoom controls, RGBA/RGB/R/G/B/A channel isolation, metadata readout, and PNG/DDS export.
  - DataTable & Localization Viewer / Explore UDataTable, UStringTable, and .locres localization files (Namespace, Key, LocalizedText) in a filterable table grid with CSV export.
  - Hex / Raw Viewer / Inspect formatted hexadecimal + ASCII bytes and export raw binary files.
  - Dual-View OLD vs NEW Diff / Compare text and JSON side-by-side with DiffPlex (Myers algorithm) and inspect Texture2D changes side-by-side or with a Pixel Diff Heatmap showing exact percentage of pixels changed.
  - Snapshots & Patch Delta / Save lightweight Quick Snapshots (.pfsnap), Smart Snapshots with cached JSONs for offline OLD vs NEW text diffing, or Compare with Old Profile for full live text + image diffing and delta report exports (.txt).
  - Automated Tests / Included PakForge.Tests xUnit suite covering SnapshotService, SimpleDiffService, and core models.
	