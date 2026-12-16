>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

PakForge | v1.1.1.2

HOTFIX UPDATE
This hotfix update adds native AssetRegistry.bin parsing and class indexing, clean category filter pills for the Asset List and Explorer tree, modern thin pill scrollbars, a wider Explorer sidebar, a cleaner status bar footer, and targeted layout and column clipping fixes.

New Features
  - AssetRegistry.bin Support / Automatically parses mounted AssetRegistry.bin files (base game, Engine, and plugins/GameFeatures) to classify .uasset/.umap files by their real Unreal Engine class (Texture2D, StaticMesh, SkeletalMesh, AnimSequence, SoundWave, AkAudioEvent, DataTable, Material, World, etc.), and enables direct inspection of AssetRegistry.bin files as a searchable DataTable and class-breakdown JSON summary.
  - Asset Category Filter Pills / Added a sleek category filter strip (All, Images, 3D, Audio, Data, Maps) with an active AssetRegistry indicator badge that filters both the Asset List and the Explorer folder tree using real UE classes plus loose file extensions.

Improvements
  - Modern Scrollbars & Explorer Tree Counts / Replaced classic square scrollbars across the application with thin, rounded pill scrollbars that reserve their own lane, and adjusted Explorer folder counts with cleaner spacing and contrast so numbers never overlap the scrollbar.
  - Asset List Class Badges & Sorting / Upgraded .uasset rows classified via AssetRegistry.bin with real category icons, color-coded type badges (TEX2D, MESH, SKELMESH, ANIM, AUDIO, MAT, TABLE, BP, MAP) with full class tooltips, and TYPE column sorting by visible badge.

Changes
  - Status Bar Version / Simplified the bottom-right status bar footer to display only the version number without repeating the application name.
  - Default Explorer Sidebar Width / Widened the default Explorer folder tree sidebar for better readability of nested paths and file counts.

Bug Fixes
  - Asset List TYPE & SIZE Column Clipping / Removed redundant DataGrid cell padding and switched TYPE and SIZE columns to clean fixed widths so badges (MAP, SKELMESH, REGISTRY, TEXCUBE) and file sizes never clip on recycled rows.
  - Maps Category Filter / Excluded LevelSequence (.uasset cinematic sequences) from the Maps filter so only real maps and levels (.umap, World, Level, PaperTileMap) are listed.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

PakForge | v1.1.1.1

HOTFIX UPDATE
This maintenance update polishes Asset List column sizing and sorting along with targeted UI and stability fixes.

Improvements
  - Asset List Columns / Switched TYPE and SIZE columns to auto-fit their content cleanly beneath their headers with true numeric byte sorting when clicking the SIZE header.
  - OLD vs NEW Diff Viewer / Streamlined the diff toolbar by removing redundant source/copy buttons, aligned Filter diff with a clear button, removed line ellipsis truncation in favor of Word Wrap and selectable text, and added a draggable OLD/NEW split divider (double-click or 50/50 reset), intra-line word-diff highlighting, configurable context folding (Changes Only, 3/5/10 lines, Full File), clickable Added/Removed/Modified filter pills, and text zoom (A-/A+).
  - Mount Mode & Snapshot Delta Sync / Reused the already-mounted profile when switching to a Snapshot Delta mode (New, Modified, New + Mod, Removed) instead of remounting all archives from scratch, and kept the top Mount Mode selector automatically synchronized with the active Snapshot Delta filter.
  - Snapshot Delta Summary Banner / Dynamically tailored the comparison summary counters (+New, ~Modified, -Removed) to reflect only the currently selected filter mode (New, Modified, Removed, New + Mod, or All) for clearer at-a-glance reading.

Bug Fixes
  - 3D Viewer & Inspector Close / Closing the Inspector panel or its last open tab now fully clears active multi-part 3D scenes, animations, scene lights, Append Mode, and media previews instead of keeping attached models alive when opening another asset.
  - Snapshot Delta Badges Cleanup / Fixed stale NEW, MOD, and DEL badges remaining visible in the Asset List after closing the Snapshot Delta banner.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

PakForge | v1.1.1.0

MAJOR UPDATE
This major update expands PakForge into an all-in-one Unreal Engine 4 & 5 datamining suite with a full Audio Studio and Wwise SoundBank player (with embedded vgmstream), offline Static Mapping Generation (.usmap) directly from Win64 Shipping executables, a Dead by Daylight Procedural Map Generator with Seed controls and authentic realm lighting, an IDE-style Multi-Tab Inspector with Preview and Pinned tabs, a dynamically filtered Search Tree with multi-term/exclusion and in-file Content Search, per-profile Pinned Favorites, standalone image & SVG preview, configurable Export Settings, adaptive Smart Export menus, and major 3D viewport GPU performance optimizations.

New Features
  - Multi-Tab Inspector with Pinned Tabs / Added an IDE-style tab bar at the top of the Inspector supporting transient preview tabs (italic, single-click reuse), kept tabs (double-click or right-click Open in New Tab), left-aligned Pinned tabs with gold accent and close protection, instant cached tab switching with per-tab sub-view memory, middle-click close, and a full tab context menu (Pin/Unpin, Close Others, Close Unpinned, Close All, Go to Folder, Copy Path).
  - Static Mapping Generation (.usmap) / Added offline .usmap generation directly from UE 4.18+ / UE5 Win64 Shipping executables without launching the game or injecting into processes, accessible from Settings -> Generate Static Mappings (.usmap)... and inside Profile Settings, with automatic *-Win64-Shipping.exe detection, ZStandard/Brotli/Oodle/None compression, automatic engine-version naming, and one-click profile assignment.
  - Audio Studio & Wwise Support / Added a contextual Audio tab with an interactive waveform player (Play/Pause, Stop, Loop, click/drag seek, volume), bundled vgmstream decoding, and embedded tracklists for UE4/UE5 USoundWave, Wwise SoundBanks (.bnk, .pck), Wwise Media (.wem, UAkMediaAssetData), direct AkAudioEvent (.uasset) stream resolution, automatic HIRC + FNV-1 Event name & VO/AMB/MUS/UI/SFX category tagging, and loose audio files (.wav, .ogg, .mp3, .binka, .rada), plus single-track and full-bank WAV/Raw export.
  - Procedural Map Generator (Dead by Daylight) / Added Dead by Daylight UPaperTileMap procedural map assembly across all realms (base, DLC, plugin realms including Hawkins Lab, and 2v8 Calamari maps) with exact Seed layout parity, full Blueprint inheritance, spawner/variation reconstruction, gameplay actors (generators, pallets, hooks, totems, chests, lockers, exit gates, hatch), authentic realm directional lighting, shared mesh/texture caching for fast regeneration, live loading progress with status-bar Cancel, and a collapsible in-viewport Seed panel (Seed, Regenerate, Randomize).
  - Pinned Favorites / Added a collapsible per-profile Favorites section in the Explorer sidebar supporting both folders and individual files, with one-click jump/open navigation, custom aliases, up/down reordering, right-click Add/Remove menus, star indicators in the tree and asset list, and graceful dimming for paths missing in newer mounts.
  - In-File Content Search / Added a Content toggle (with an optional + .uasset toggle) next to Global and Regex in the Asset List search bar to scan inside text, config, localization (.ini, .json, .txt, .cfg, .xml, .csv, .locres) and .uasset/.umap packages in parallel (supporting Regex, Enter/Search trigger, and live Cancel), listing every matching file directly in the Asset List.
  - Standalone Image Preview / Preview loose image files (.png, .jpg, .jpeg, .webp, .bmp, .gif, .tga, .tif, .tiff, .ico, .svg) directly inside the Texture2D viewer with high-DPI vector SVG rendering, alpha checkerboard, zoom, RGBA/R/G/B/A channel isolation, metadata/XML readout, PNG/DDS export, and OLD vs NEW visual diffing.
  - Export Settings / Added Settings -> Export Settings to configure default output formats for Textures (PNG, DDS, TGA, WebP), 3D Meshes (glTF .glb, ActorX .psk), Animations (.psa), Audio (WAV, Raw), directory layout (Preserve Folders or Flat), and auto-open export folder after completion.
  - Context-Menu Smart Export / Added right-click Export and Export As menus to Explorer folders (including All Files) and Asset List items (single or multi-select), automatically tailoring visible export formats to each file type (Smart, JSON, Raw, Texture, 3D Mesh, Animation, Save As) with live Cancel support in the status bar.

Improvements
  - 3D Viewport Performance & Controls / Added static Shadow Map caching, 6-plane frustum culling, section-batched PBR material binding, opaque/translucent pass skipping, and directional scene-light color/sky tinting (toggleable via the Scene Lights button) for smoother 3D FPS and authentic atmosphere across worlds and procedural maps; unified right-click (RMB) camera panning across models, .umap worlds, and procedural maps, and enabled the status-bar progress indicator and Cancel button during heavy asset inspection.
  - Engine & Format Support / Upgraded CUE4Parse and CUE4Parse-Conversion to 1.2.2.202612 for improved Unreal Engine 4/5 package parsing and native Dead by Daylight procedural level layout support.
  - Top Bar & Menus / Removed the redundant top-right Batch Export bar and streamlined File, View, and Settings menus to eliminate duplicate export, folder, and filter-mode entries.
  - Embedded vgmstream Runtime / Bundled vgmstream-cli and its codec DLLs inside the application as a compressed embedded resource with lazy one-time extraction to %AppData%\PakForge\Tools\vgmstream, keeping the executable directory clean with zero startup overhead.
  - Asset Search & Dynamic Search Tree / Added automatic Explorer folder-tree pruning (`Filter Tree`, enabled by default) with smart auto-expansion and `SEARCH TREE` / `CONTENT TREE` badges for both asset and in-file content searches, multi-term `AND` / `-exclusion` / quoted-phrase query syntax, background debounced filtering, inline relative folder paths in search results, `Esc` clear / `Enter` instant apply shortcuts, and removed the distracting white DataGrid cell focus outline.
  - Asset Search Bar / Removed the redundant file-extension dropdown so the search bar spans full width cleanly while keeping instant extension typing (.bnk, .wem, .uasset, .png) and Content search.
  - 3D Scene Panel Layout / Separated the Hierarchy and Materials header tabs from the Clear and All/None actions by placing contextual controls next to the filter box, preventing the panel close button from clipping.

Bug Fixes
  - Multi-Layer PBR Material Resolution / Fixed mismatched Diffuse, Normal, ORM, Opacity, and Emissive textures on multi-layer and inherited materials (preventing UV checkerboard grids, secondary vertex-blend normal/ORM layers, layer-blend opacity masks, and master-material FX glow masks from corrupting props, pallets, rocks, and buildings).
  - Asset List Context Menu & Multi-Select / Prevented right-click, Ctrl+Click, and Shift+Click in the Asset List from automatically opening or inspecting assets while preserving multi-selection on right-click and allowing normal left-click inspection afterward.
  - Procedural Map Cleanup & Status Bar / Filtered out invisible helper/shadowblocker debug meshes in procedural maps and fixed a status-bar progress race condition where intermediate loading text could remain visible after inspection completed.
  - Workbench Splitters & Hidden Panels / Hide and disable inactive GridSplitters and lock hidden column widths to zero when the Explorer Sidebar or Asset List panel is collapsed, preventing dragging the edge from opening an empty black gap on the left side.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

PakForge | v1.1.0.2

HOTFIX UPDATE
This update overhauls the Compare & Snapshot workbench with a dynamically filtered Explorer tree in Patch Delta mode, an IDE-grade OLD vs NEW Diff viewer with Split/Unified modes, context folding, colored diff gutters, and hunk navigation, plus a unified streaming Snapshot format that caches JSON diffs for all readable assets.

New Features
  - Filtered Explorer Diff Tree / Automatically prune and recount the Explorer folder tree when a Patch Delta or Archive filter is active (New + Mod, New, Modified, Removed), displaying only matching folders and exact counts with a DIFF TREE indicator.
  - IDE-Grade OLD vs NEW Diff Viewer / Upgraded the text and JSON comparison view with Split and Unified modes, automatic unchanged-line folding (Changes Only with 3 lines of context), colored accent bars and +/-/~ sign gutters, previous/next change hunk navigation, live diff search, colored stat pills, and one-click Copy Patch.
  - Unified Full Snapshots (.pfsnap) / Consolidated Quick and Smart snapshots into a single streaming compressed snapshot that caches JSON diffs for all readable assets (.uasset, .umap, .locres, .ini, .json, etc.) in parallel with real-time progress, Cancel support, instant manifest loading, and on-demand per-file diff lookup while remaining backward-compatible with older snapshots.

Improvements
  - Background Diff Computation / Moved diff calculation to a background thread so large localization (.locres) and configuration files compare smoothly without freezing the interface.
  - Activity Rail & Compare Menu / Removed the redundant Compare Old Profile shortcut from the left activity rail so all comparison modes stay cleanly centralized in the top Compare menu and Mount Mode selector.
  - Output Console / Redesigned the bottom Activity Log into a compact, non-selectable console with color-coded severity badges (INF, OK, WRN, ERR), discrete timestamps, line counter, and one-click Copy and Clear actions.

Bug Fixes
  - Diff Summary Bar Layout / Fixed text overlap in the OLD vs NEW summary strip when displaying long asset paths or status notices on assets without a cached baseline.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

PakForge | v1.1.0.1

HOTFIX UPDATE
This hotfix adds one-click 'Go to Folder in Explorer' navigation, per-material slot visibility toggles in the 3D viewport, refined Unreal/FModel-style 3D camera controls, smarter material & VFX opacity resolution for stylized UE5 games, and fixes a layout overflow artifact when hiding the Asset List panel in Focus Mode.

New Features
  - Go to Folder in Explorer / Right-click any asset in the Asset List (or click the Inspector folder breadcrumb) to automatically expand its full directory chain in the Explorer tree, scroll directly to the folder, and list all sibling files.
  - 3D Material Slot Visibility / Added a searchable Materials tab in the 3D right panel with per-slot eye toggles and All/None actions to hide or isolate stacked expressions, props, and VFX sections.

Improvements
  - 3D Camera Controls / Anchored LMB Orbit tightly to the model center with clean W/S and scroll-wheel zoom (preventing wide off-center crane swings), while preserving RMB Pan on models and Free-Look in .umap worlds.

Bug Fixes
  - 3D Material Resolution / Prioritize author-assigned diffuse overrides over heuristic mask matches, support layered diffuse parameters (_LayerTex01), ignore engine icon and solid placeholders (AICON-*, T_white, T_black), and automatically hide zero-opacity translucent/additive VFX slots by default.
  - Workspace Layout / Properly hide the Asset List panel when collapsed or in Focus Mode so the search box text no longer bleeds into the left activity rail.

>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>

PakForge | v1.1.0

MAJOR UPDATE
This major update transforms PakForge into a complete GPU-accelerated 3D World, Mesh & Animation Studio for Unreal Engine 4 & 5. Open full .umap levels, StaticMesh, SkeletalMesh, and Animation assets directly inside the IDE with physically based PBR rendering, 3072x3072 real-time soft shadows, live .umap Scene Lights, 3D click selection synced with a searchable Scene Hierarchy, GPU skeletal skinning with a docked Animation Timeline, Workspace Focus Mode, and centralized glTF/GLB, ActorX PSK, and PSA export.

New Features
  - 3D World Viewer (.umap) / Open Unreal .umap levels directly in the 3D viewport with full actor placement, attachment hierarchies, instanced foliage/props, per-component material overrides, shared mesh/texture deduplication, and automatic framing on the main playable area.
  - 3D Mesh Viewer / Add a contextual GPU-accelerated 3D Mesh tab for StaticMesh and SkeletalMesh assets with smooth 60 FPS WASD/QE free-fly navigation, free-look in worlds, orbit/pan/zoom on models, and double-click camera reset.
  - Real-Time Soft Shadows & Scene Lights / Render 3072x3072 directional shadow maps with 5x5 PCF soft filtering across worlds, static meshes, and animated characters, plus real .umap PointLight, SpotLight, and DirectionalLight illumination with dedicated Shadows and Scene Lights toggles in the studio dock.
  - 3D Viewport Picking & Selection Highlight / Click any actor or mesh directly in the 3D viewport to select it with a crisp orange Fresnel highlight and automatically scroll to it in the Scene Hierarchy.
  - Scene Hierarchy / Upgrade the right-side 3D panel into a full-height virtualized Hierarchy with an icon-badged live search filter, semantic mesh icons, eye visibility toggles, and per-part hover metrics.
  - 3D Skeletal Animations / Play AnimSequence, AnimMontage, and AnimComposite assets directly on loaded characters with real-time GPU skinning, synchronized multi-part bone animation (Head, Body, Legs, Accessories), and bundled native ACL decompression support.
  - Docked Animation Timeline / Add a full-width edge-to-edge bottom timeline bar with transport controls (first frame, step -1/+1 frame, Play/Pause, Loop), precision frame scrubber, monospace timecode readout, playback speed selector (0.25x-2.0x), and instant Bind Pose reset.
  - Animation Queue / Add a dedicated Animations list inside the right-side Scene Composer panel with active playback highlighting to queue and switch between multiple animations in one click.
  - PBR Rendering Engine / Render meshes with physically based lighting, tangent-space Normal Maps, ORM/Roughness/Metallic/AO maps, Emissive, ACES Filmic tone mapping, trilinear mipmaps, and specialized Hair, Subsurface Skin, Foliage, ClearCoat/Eye, and Unlit profiles.
  - Multi-Part 3D Scene / Add '+ Append' mode, multi-select right-click 'Add to 3D Scene (Meshes / Animations)' in the asset list, and a docked right-side Scene Parts panel to assemble modular characters with per-part visibility toggles, removal, and an Exposure slider.
  - Material & Texture Support / Automatically resolve BaseColor, Normal, ORM, Opacity, and Emissive textures across parent material layers with dedicated translucent and alpha-cutout passes for eye corneas, eyelashes, hair, and foliage.
  - Shading & LOD Controls / Switch between Textured, Unlit, Clay, Wireframe, and Normals shading modes, toggle Wireframe overlay and ground grid, and inspect individual mesh LOD levels.
  - Centralized 3D Export / Consolidate glTF Binary (.glb), ActorX Mesh (.psk / .pskx), and ActorX Animation (.psa) exports into a single 'Export' dropdown menu in the 3D studio dock.

Improvements
  - Explorer Tree / Upgrade directory tree icons to multi-layer filled vector icons with semantic folder artwork (Config, Audio, Blueprints, Localization, Materials, Movies, Textures, Meshes, Maps, Effects, Animations, Data, Characters, and Plugins) and refine expand/collapse chevrons and row spacing for a tighter IDE layout.
  - Smart Inspector / Keep the inspector panel hidden until the selected asset finishes loading (showing progress cleanly in the status bar), automatically open the 3D Mesh tab for .umap levels, StaticMesh, SkeletalMesh, and Animation assets, display live scene metrics, and separate the inspector header into a clean two-tier bar with segmented Path / /Game copy buttons, folder breadcrumbs, and right-aligned size and archive chips.
  - Studio Dock / Compact and auto-scale the bottom 3D control dock with crisp vector SVG icon toggles (Wireframe, Grid, Shadows, Scene Lights, Append Mode, Scene Panel, Reset Camera), wider LOD selector, and a centralized Export menu alongside vector SVG transport and Loop controls in the animation timeline.
  - Workspace Layout / Add checkable View menu toggles for Explorer Sidebar, Asset List Panel, and Focus Mode plus a one-click Expand/Restore button in the inspector header to maximize the 3D, Texture2D, or JSON viewer.
  - Asset List / Enable multi-selection (Ctrl/Shift) and a right-click context menu to batch-add meshes or animations to the 3D scene and copy full or /Game paths.
  - Automated Tests / Expand the unit test suite with coverage for 3D bounding box computation, coordinate conversion, wireframe edge generation, ORM channel layouts, skeletal keyframe interpolation, GPU skinning matrices, ray-AABB picking, and multi-part scene bounds.

Bug Fixes
  - 3D Texture Decoding / Fix BGRA-to-RGBA channel swizzling for BC5 normal maps and uncompressed textures so normals and tinted materials (such as eyelashes) render with accurate colors and surface detail.
  - Material Resolution / Prioritize primary canonical material slots and instance-level texture overrides while skipping dummy placeholder, utility/debug, and secondary blend-layer textures, preventing false emissives or opacity cutouts on opaque materials, and guarding against non-ORM packed textures producing false metallic reflections.
  - Hair & Eyelash Rendering / Apply roughness-attenuated Fresnel IBL and tuned alpha cutoffs for eyelashes and hair strands to eliminate paper-like edges, pixelated noise, and white specular blowout.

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
	