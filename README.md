<p align="center">
  <img src="PakForge/Resources/Icon/PakForge.png" alt="PakForge Icon" width="112" />
</p>

<h1 align="center">PakForge</h1>

<p align="center">
  <strong>Modern Unreal Engine 4 &amp; 5 Asset Explorer, Dataminer &amp; Patch Delta Workbench</strong><br/>
  Built with .NET 10, Avalonia UI 11, CUE4Parse &amp; DiffPlex.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet" alt=".NET 10" />
  <img src="https://img.shields.io/badge/Avalonia_UI-11.2-8B5CF6?style=flat-square" alt="Avalonia UI" />
  <img src="https://img.shields.io/badge/Unreal_Engine-UE4_%7C_UE5-0EA5E9?style=flat-square&logo=unrealengine" alt="UE4 / UE5" />
  <img src="https://img.shields.io/badge/License-MIT-10B981?style=flat-square" alt="MIT License" />
</p>

---

## Overview

**PakForge** is a sleek, IDE-inspired desktop application for exploring, inspecting, extracting, and comparing game archives (`.pak`, `.utoc` / `.ucas` IoStore) from Unreal Engine 4 and Unreal Engine 5 titles.

Designed for fast datamining workflows, PakForge combines a virtualized explorer, multi-tab asset inspectors, and a native **Snapshot & Patch Delta** system with dual-view **OLD vs NEW** diffing for both structured text/JSON and decoded `Texture2D` images.

---

## Key Features

### Game Profiles & Archive Mounting
- **Persistent Game Profiles**: Save multiple UE4/UE5 game configurations (`%AppData%\PakForge\profiles.json`) with `Paks` directory, searchable `EGame` engine version, Main AES key, Dynamic GUID → AES keys, `.usmap` mappings, and default export directory.
- **Mount Modes**: Mount the full archive (`All`) or mount directly in **`New + Mod`**, **`New`**, **`Modified`**, or **`Removed`** mode by selecting a previous `.pfsnap` snapshot.

### Virtual Explorer & Instant Search
- **Virtual Directory Tree**: Clean color-coded vector icons for folders, containers, and file types (`.uasset`, `.umap`, `.uexp`/`.ubulk`, `.locres`, `.ini`/`.json`, images, audio, and encrypted entry indicators).
- **Fast Global Search**: Filter across hundreds of thousands of virtual files by path, archive container, file extension, or **Regex**.
- **Batch Export**: Export filtered assets in bulk as **`JSON`**, **`Raw`**, or **`PNG`**, preserving relative directory structure.

### Multi-Tab Asset Inspector
1. **`{ } JSON`**: `AvaloniaEdit` viewer with custom dark JSON syntax highlighting, line numbers, `Ctrl+F` search panel, clipboard copy, and `.json` export. Supports `.uasset`, `.umap`, `.locres`, `.ini`, and `.json`.
2. **`Texture2D`**: Hardware-accelerated preview on a dark alpha checkerboard canvas with zoom controls, **RGBA / RGB / R / G / B / A** channel isolation, metadata readout, and **PNG / DDS** export.
3. **`DataTable`**: Automatic structured table viewer for `UDataTable`, `UStringTable`, and **`.locres` localization files** (`Namespace`, `Key`, `LocalizedText`) with live row filtering and **CSV** export.
4. **`Hex / Raw`**: Formatted hexadecimal + ASCII byte viewer with raw binary export.
5. **`OLD vs NEW` (Dual-View Diff)**:
   - **Text / JSON Side-by-Side Diff** powered by **`DiffPlex`** (Myers algorithm) with synchronized line numbers and color-coded removals, modifications, and additions.
   - **Visual Texture2D Diff**: Side-by-side `OLD | NEW` image comparison plus a **Pixel Diff Heatmap** mode highlighting modified pixels and exact percentage of pixels changed.

### Snapshots & Patch Delta System (`.pfsnap`)
- **Quick Save Snapshot**: Compresses the entire virtual file index into a lightweight GZip `.pfsnap` file (`~1–4 MB`) in under a second.
- **Smart Snapshot**: Caches parsed JSONs of filtered assets (`.uasset`, `.umap`, `.locres`, `.ini`, `.json`) inside the `.pfsnap` so you can view **OLD vs NEW** text diffs after a patch without keeping full game backups.
- **Compare with Old Profile**: Mount a previous game version's profile alongside the current one for **full live OLD vs NEW diffing** across both text/JSON and `Texture2D` images.
- **Patch Delta Report**: Export a clean `.txt` summary listing all New, Modified (with size changes), and Removed files.

---

## Tech Stack

- **Runtime**: [.NET 10](https://dotnet.microsoft.com/)
- **UI Framework**: [Avalonia UI 11](https://avaloniaui.net/) + `Avalonia.Controls.DataGrid` + `AvaloniaEdit`
- **MVVM**: `CommunityToolkit.Mvvm`
- **Unreal Parsing**: [CUE4Parse](https://github.com/FabianFG/CUE4Parse) & `CUE4Parse-Conversion`
- **Diff Engine**: [DiffPlex](https://github.com/mmanela/diffplex)

---

## Getting Started

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Build, Test & Run
```bash
git clone https://github.com/Neinndall/PakForge.git
cd PakForge
dotnet build
dotnet test
dotnet run --project PakForge/PakForge.csproj
```

---

## Project Structure

```text
PakForge/
├── README.md
├── LICENSE
├── PakForge.slnx
├── PakForge/
│   ├── Models/           # Profiles, VirtualFileItem, Icons, Snapshots, Inspection models
│   ├── Resources/Icon/   # Application icon (.png & .ico)
│   ├── Services/         # CUE4Parse workspace loader, Snapshots, DiffPlex, Texture helpers
│   ├── Styles/           # Obsidian IDE DarkTheme.axaml
│   └── Views/            # MainWindow, ProfileDialog, SelectProfileDialog & ViewModels/
└── PakForge.Tests/       # xUnit unit tests (Snapshots, DiffPlex, Models)
```

---

## License

Distributed under the MIT License. See [LICENSE](LICENSE) for more information.
