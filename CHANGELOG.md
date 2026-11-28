# Changelog

All notable changes to **PakForge** will be documented in this file.

## [v1.0.0] - 2026-11-28

**PakForge** is a modern, fast, IDE-inspired desktop asset explorer, dataminer, and patch delta workbench for **Unreal Engine 4 & 5** games (built with .NET 10, Avalonia UI 11, CUE4Parse & DiffPlex).

### Added
- **Game Profiles & Mount Modes**
  - Persistent per-game profiles (`%AppData%\PakForge\profiles.json`) with `Paks` directory, searchable `EGame` UE4/UE5 engine version, Main AES key, Dynamic GUID → AES keys, `.usmap` mappings, and default export folder.
  - Direct Mount Modes (`All`, `New + Mod`, `New`, `Modified`, `Removed`) prompting for an older `.pfsnap` snapshot on mount.
- **Virtual Explorer & Instant Search**
  - Virtual directory tree and file list with color-coded vector icons (`.uasset`, `.umap`, `.uexp`/`.ubulk`, `.locres`, `.ini`/`.json`, images, audio, and encrypted entry badges).
  - Global search across hundreds of thousands of virtual files with archive filter, extension filter, **Regex**, and **Batch Export** (`JSON`, `Raw`, `PNG`).
- **Multi-Tab Asset Inspector**
  - **`{ } JSON`**: Dark syntax-highlighted editor (`AvaloniaEdit`) with line numbers, `Ctrl+F` search, clipboard copy, and `.json` export.
  - **`Texture2D`**: Hardware-accelerated preview on a dark alpha checkerboard canvas with zoom, **RGBA / RGB / R / G / B / A** channel isolation, and **PNG / DDS** export.
  - **`DataTable`**: Automatic table viewer for `UDataTable`, `UStringTable`, and **`.locres` localization files** (`Namespace`, `Key`, `LocalizedText`) with live filtering and **CSV** export.
  - **`Hex / Raw`**: Formatted hexadecimal + ASCII byte viewer with raw binary export.
  - **`OLD vs NEW` (Dual-View Diff)**: Side-by-side text/JSON diff powered by **DiffPlex** (Myers algorithm) plus **Visual Texture2D Diff** (side-by-side `OLD | NEW` & **Pixel Diff Heatmap** with exact `%` changed).
- **Snapshots & Patch Delta (`.pfsnap`)**
  - **Quick Save Snapshot**: Instant GZip-compressed index of all mounted virtual files.
  - **Smart Snapshot**: Caches parsed JSONs of filtered assets (including `.locres` & DataTables) for instant `OLD vs NEW` text diffing after a patch without keeping full game backups.
  - **Compare with Old Profile**: Mount a previous version's profile alongside the current one for full live `OLD vs NEW` diffing across both text and `Texture2D` images.
  - **Patch Delta Report**: Export `.txt` summary listing all New, Modified (with size delta), and Removed files.
- **Automated Tests (`PakForge.Tests`)**
  - xUnit unit test suite covering `SnapshotService`, `SimpleDiffService`, and core models.
