using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Search;
using PakForge.Views.Models;
using PakForge.Services;
using PakForge.Views.ViewModels;

namespace PakForge.Views;

public partial class MainWindow : Window
{
    private StructuredTableData? _activeTable;

    public MainWindow()
    {
        InitializeComponent();
        SetupJsonEditor();
        AssetDataGrid.AddHandler(InputElement.PointerPressedEvent, OnAssetGridPointerPressed, RoutingStrategies.Tunnel);
        MeshViewport.ActorPicked += entry =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (Vm == null) return;
                Vm.SelectSceneEntryCommand.Execute(entry);
                if (entry != null)
                    HierarchyListBox?.ScrollIntoView(entry);
            });
        };
        DataContextChanged += OnDataContextChanged;
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private void SetupJsonEditor()
    {
        JsonEditor.SyntaxHighlighting = JsonHighlightingHelper.GetJsonDarkHighlighting();
        JsonEditor.Options.EnableHyperlinks = false;
        JsonEditor.Options.EnableEmailHyperlinks = false;
        JsonEditor.Options.HighlightCurrentLine = true;
        SearchPanel.Install(JsonEditor);
        JsonEditor.Text = "// Select a .uasset, .umap, .ini, or .json file to inspect its contents.";
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (Vm == null) return;

        Vm.JsonDocumentUpdated += text =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                JsonEditor.Text = text;
                JsonEditor.ScrollToHome();
            });
        };

        Vm.TableDataUpdated += table =>
        {
            Dispatcher.UIThread.Post(() => BindStructuredTable(table));
        };

        Vm.FocusSceneEntryRequested += entry =>
        {
            Dispatcher.UIThread.Post(() => MeshViewport?.FocusOnEntry(entry));
        };

        Vm.ScrollDiffToIndexRequested += (index, isUnified) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                var listBox = isUnified ? UnifiedDiffListBox : SplitDiffListBox;
                if (listBox == null) return;
                if (index >= 0 && index < listBox.ItemCount)
                {
                    listBox.SelectedIndex = index;
                    listBox.ScrollIntoView(index);
                }
            });
        };

        Vm.RevealInExplorerRequested += (folder, file) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (file != null)
                    AssetDataGrid?.ScrollIntoView(file, null);

                // Wait one layout pass after expanding ancestor nodes so the TreeViewItem container exists
                Dispatcher.UIThread.Post(() =>
                {
                    var container = ExplorerTreeView?.TreeContainerFromItem(folder);
                    container?.BringIntoView();
                }, DispatcherPriority.Background);
            });
        };

        Vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(MainWindowViewModel.HasSelectedAsset)
                or nameof(MainWindowViewModel.ShowExplorerPanel)
                or nameof(MainWindowViewModel.ShowAssetListPanel)
                or nameof(MainWindowViewModel.IsInspectorExpanded))
            {
                Dispatcher.UIThread.Post(UpdateWorkbenchLayout);
            }
        };
        UpdateWorkbenchLayout();

        if (AudioWaveformView != null)
            AudioWaveformView.SeekRequested += ratio => Vm?.SeekAudio(ratio);
    }

    private void UpdateWorkbenchLayout()
    {
        if (WorkbenchGrid.ColumnDefinitions.Count < 6 || Vm == null) return;

        bool showInspector = Vm.HasSelectedAsset;
        bool showExplorer = Vm.ShowExplorerPanel;
        bool showAssetList = !showInspector || Vm.ShowAssetListPanel;
        bool showExplorerDivider = showExplorer && (showAssetList || showInspector);
        bool showAssetSplitter = showInspector && showAssetList;

        // Lock MaxWidth = 0 on hidden columns so GridSplitters can never drag a hidden pane open into a black gap
        WorkbenchGrid.ColumnDefinitions[1].MaxWidth = showExplorer ? double.PositiveInfinity : 0;
        WorkbenchGrid.ColumnDefinitions[1].Width = showExplorer
            ? new GridLength(245, GridUnitType.Pixel)
            : new GridLength(0, GridUnitType.Pixel);

        WorkbenchGrid.ColumnDefinitions[2].MaxWidth = showExplorerDivider ? 1 : 0;
        WorkbenchGrid.ColumnDefinitions[2].Width = showExplorerDivider
            ? new GridLength(1, GridUnitType.Pixel)
            : new GridLength(0, GridUnitType.Pixel);

        if (ExplorerSplitter != null)
        {
            ExplorerSplitter.IsVisible = showExplorerDivider;
            // Only allow dragging between Explorer (Col 1) and Asset List (Col 3) when Asset List is actually visible
            ExplorerSplitter.IsHitTestVisible = showExplorer && showAssetList;
        }

        if (showInspector)
        {
            WorkbenchGrid.ColumnDefinitions[3].MaxWidth = showAssetList ? double.PositiveInfinity : 0;
            WorkbenchGrid.ColumnDefinitions[3].Width = showAssetList
                ? new GridLength(390, GridUnitType.Pixel)
                : new GridLength(0, GridUnitType.Pixel);

            WorkbenchGrid.ColumnDefinitions[4].MaxWidth = showAssetSplitter ? 1 : 0;
            WorkbenchGrid.ColumnDefinitions[4].Width = showAssetSplitter
                ? new GridLength(1, GridUnitType.Pixel)
                : new GridLength(0, GridUnitType.Pixel);

            WorkbenchGrid.ColumnDefinitions[5].MaxWidth = double.PositiveInfinity;
            WorkbenchGrid.ColumnDefinitions[5].Width = new GridLength(1, GridUnitType.Star);
        }
        else
        {
            WorkbenchGrid.ColumnDefinitions[3].MaxWidth = double.PositiveInfinity;
            WorkbenchGrid.ColumnDefinitions[3].Width = new GridLength(1, GridUnitType.Star);

            WorkbenchGrid.ColumnDefinitions[4].MaxWidth = 0;
            WorkbenchGrid.ColumnDefinitions[4].Width = new GridLength(0, GridUnitType.Pixel);

            WorkbenchGrid.ColumnDefinitions[5].MaxWidth = 0;
            WorkbenchGrid.ColumnDefinitions[5].Width = new GridLength(0, GridUnitType.Pixel);
        }

        if (AssetListSplitter != null)
        {
            AssetListSplitter.IsVisible = showAssetSplitter;
            AssetListSplitter.IsHitTestVisible = showAssetSplitter;
        }
    }

    private void BindStructuredTable(StructuredTableData? table)
    {
        _activeTable = table;
        StructuredTableGrid.Columns.Clear();
        StructuredTableGrid.ItemsSource = null;

        if (table == null) return;

        foreach (var col in table.Columns)
        {
            StructuredTableGrid.Columns.Add(new DataGridTextColumn
            {
                Header = col,
                Binding = new Binding($"[{col}]"),
                Width = new DataGridLength(160)
            });
        }

        ApplyTableFilter(TableFilterBox.Text);
    }

    private void OnTableFilterChanged(object? sender, TextChangedEventArgs e)
    {
        ApplyTableFilter(TableFilterBox.Text);
    }

    private void ApplyTableFilter(string? query)
    {
        if (_activeTable == null) return;
        var q = query?.Trim();
        if (string.IsNullOrEmpty(q))
        {
            StructuredTableGrid.ItemsSource = _activeTable.Rows;
            return;
        }

        StructuredTableGrid.ItemsSource = _activeTable.Rows
            .Where(r => r.Key.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        r.Values.Values.Any(v => v.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private async void OnNewProfileClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var dlg = new ProfileDialog();
        var result = await dlg.ShowDialog<GameProfile?>(this);
        if (result != null)
            Vm.AddProfile(result);
    }

    private async void OnEditProfileClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.SelectedProfile == null) return;
        var dlg = new ProfileDialog(Vm.SelectedProfile.Clone());
        var result = await dlg.ShowDialog<GameProfile?>(this);
        if (result != null)
            Vm.UpdateProfile(result);
    }

    private void OnGoToFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var item = AssetDataGrid.SelectedItem as VirtualFileItem ?? Vm.SelectedFile;
        Vm.GoToFolderInExplorer(item);
    }

    private async void OnCopyPathClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.SelectedFile == null || Clipboard == null) return;
        await Clipboard.SetTextAsync(Vm.SelectedFile.Path);
        Vm.StatusText = $"Copied path: {Vm.SelectedFile.Path}";
    }

    private async void OnCopyJsonClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Clipboard == null) return;
        await Clipboard.SetTextAsync(Vm.JsonText);
        Vm.StatusText = "Copied JSON to clipboard.";
    }

    private async void OnCopyDiffPatchClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Clipboard == null) return;
        var patch = Vm.GetCurrentUnifiedPatchText();
        if (string.IsNullOrEmpty(patch)) return;
        await Clipboard.SetTextAsync(patch);
        Vm.StatusText = "Copied unified diff patch to clipboard.";
    }

    private async void OnCopyLogsClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Clipboard == null) return;
        var text = Vm.GetAllActivityLogsText();
        if (string.IsNullOrEmpty(text)) return;
        await Clipboard.SetTextAsync(text);
        Vm.StatusText = "Copied output log to clipboard.";
    }

    private async void OnExportJsonClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var suggested = System.IO.Path.ChangeExtension(Vm.SelectedFile?.Name ?? "asset", ".json");
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Asset JSON",
            SuggestedFileName = suggested,
            DefaultExtension = "json"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportCurrentJsonAsync(path);
    }

    private async void OnExportPngClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var suggested = System.IO.Path.ChangeExtension(Vm.SelectedFile?.Name ?? "texture", ".png");
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Texture as PNG",
            SuggestedFileName = suggested,
            DefaultExtension = "png"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportCurrentTextureAsync(path, asDds: false);
    }

    private async void OnExportDdsClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var suggested = System.IO.Path.ChangeExtension(Vm.SelectedFile?.Name ?? "texture", ".dds");
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Texture as DDS",
            SuggestedFileName = suggested,
            DefaultExtension = "dds"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportCurrentTextureAsync(path, asDds: true);
    }

    private void OnResetMeshCameraClick(object? sender, RoutedEventArgs e)
    {
        MeshViewport.ResetCamera();
    }

    private async void OnAddAssetTo3DSceneClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var selected = AssetDataGrid?.SelectedItems?.OfType<VirtualFileItem>().ToList();
        if (selected is { Count: > 0 })
        {
            await Vm.AppendAssetsToSceneAsync(selected);
        }
        else if (Vm.SelectedFile != null)
        {
            await Vm.AppendAssetsToSceneAsync([Vm.SelectedFile]);
        }
    }

    private async void OnExportPsaClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.ActiveAnimation == null) return;
        var suggested = System.IO.Path.ChangeExtension(Vm.ActiveAnimation.Name, ".psa");
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Animation as ActorX (.psa)",
            SuggestedFileName = suggested,
            DefaultExtension = "psa",
            FileTypeChoices =
            [
                new FilePickerFileType("ActorX Animation (.psa)") { Patterns = ["*.psa"] }
            ]
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportCurrentAnimationAsync(path);
    }

    private async void OnExportGltfClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.CurrentMeshData == null) return;
        var suggested = System.IO.Path.ChangeExtension(Vm.SelectedFile?.Name ?? Vm.CurrentMeshData.Name, ".glb");
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export 3D Mesh as glTF / GLB",
            SuggestedFileName = suggested,
            DefaultExtension = "glb",
            FileTypeChoices =
            [
                new FilePickerFileType("glTF Binary (.glb)") { Patterns = ["*.glb"] },
                new FilePickerFileType("glTF (.gltf)") { Patterns = ["*.gltf"] }
            ]
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportCurrentMeshAsync(path, asPsk: false);
    }

    private async void OnExportPskClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.CurrentMeshData == null) return;
        var defaultExt = Vm.CurrentMeshData.MeshKind == "SkeletalMesh" ? "psk" : "pskx";
        var suggested = System.IO.Path.ChangeExtension(Vm.SelectedFile?.Name ?? Vm.CurrentMeshData.Name, "." + defaultExt);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export 3D Mesh as ActorX (.psk / .pskx)",
            SuggestedFileName = suggested,
            DefaultExtension = defaultExt,
            FileTypeChoices =
            [
                new FilePickerFileType("ActorX Mesh (.psk, .pskx)") { Patterns = ["*.psk", "*.pskx"] }
            ]
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportCurrentMeshAsync(path, asPsk: true);
    }

    private async void OnExportCsvClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var suggested = System.IO.Path.ChangeExtension(Vm.SelectedFile?.Name ?? "table", ".csv");
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Table as CSV",
            SuggestedFileName = suggested,
            DefaultExtension = "csv"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportTableCsvAsync(path);
    }

    private async void OnExportRawClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.SelectedFile == null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Raw Asset Bytes",
            SuggestedFileName = Vm.SelectedFile.Name
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportCurrentRawAsync(path);
    }

    private async void OnLoadExternalDiffClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load External JSON Baseline for Diff",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("JSON / Text") { Patterns = ["*.json", "*.txt", "*.ini"] },
                FilePickerFileTypes.All
            ]
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            Vm.LoadExternalBaselineForDiff(path);
    }

    private async void OnCopyUePathClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Clipboard == null) return;
        var uePath = Vm.GetSelectedUeObjectPath();
        if (string.IsNullOrEmpty(uePath)) return;
        await Clipboard.SetTextAsync(uePath);
        Vm.StatusText = $"Copied Unreal path: {uePath}";
    }

    private async void OnSaveSnapshotAsClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var suggestedStart = await StorageProvider.TryGetFolderFromPathAsync(Vm.SnapshotsDirectory);
        var suggested = $"{Vm.SelectedProfile?.Name ?? "workspace"}_{DateTime.Now:yyyyMMdd_HHmm}.pfsnap";
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Workspace Snapshot",
            SuggestedStartLocation = suggestedStart,
            SuggestedFileName = suggested,
            DefaultExtension = "pfsnap",
            FileTypeChoices =
            [
                new FilePickerFileType("PakForge Snapshot (*.pfsnap)") { Patterns = ["*.pfsnap"] }
            ]
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.SaveSnapshotToPathAsync(path);
    }

    private async void OnLoadSnapshotClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var suggestedStart = await StorageProvider.TryGetFolderFromPathAsync(Vm.SnapshotsDirectory);
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Baseline Snapshot (.pfsnap) to Compare",
            AllowMultiple = false,
            SuggestedStartLocation = suggestedStart,
            FileTypeFilter =
            [
                new FilePickerFileType("PakForge Snapshot (*.pfsnap)") { Patterns = ["*.pfsnap"] },
                FilePickerFileTypes.All
            ]
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            Vm.LoadSnapshotAndCompare(path);
    }

    private async void OnExportDeltaReportClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Patch Delta Report",
            SuggestedFileName = $"PatchDelta_{DateTime.Now:yyyyMMdd_HHmm}.txt",
            DefaultExtension = "txt"
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            Vm.ExportDeltaReport(path);
    }

    private void OnOpenSnapshotsFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Vm.SnapshotsDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Vm.StatusText = $"Could not open folder: {ex.Message}";
        }
    }

    private void OnOpenExportFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Vm.GetExportDirectory(),
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Vm.StatusText = $"Could not open export folder: {ex.Message}";
        }
    }

    private async void OnExportSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var dlg = new ExportSettingsDialog(Vm.ExportSettings);
        var updated = await dlg.ShowDialog<ExportSettings?>(this);
        if (updated != null)
            Vm.SaveExportSettings(updated);
    }

    private async void OnGenerateStaticMappingsClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var profile = Vm.SelectedProfile;
        CUE4Parse.UE4.Versions.EGame eGame = CUE4Parse.UE4.Versions.EGame.GAME_UE5_4;
        if (profile != null && Enum.TryParse<CUE4Parse.UE4.Versions.EGame>(profile.EngineVersion, out var parsed))
            eGame = parsed;

        var dlg = new StaticMappingDialog(
            profile?.DirectoryPath,
            profile?.Name,
            eGame,
            showAssignOption: profile != null);

        var generated = await dlg.ShowDialog<string?>(this);
        if (!string.IsNullOrEmpty(generated) && dlg.ShouldAssignToProfile)
            Vm.AssignGeneratedUsmapToSelectedProfile(generated);
    }

    private void OnAssetGridPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Vm == null) return;
        var props = e.GetCurrentPoint(AssetDataGrid).Properties;
        var row = (e.Source as Visual)?.FindAncestorOfType<DataGridRow>();
        var rowItem = row?.DataContext as VirtualFileItem;

        if (props.IsRightButtonPressed)
        {
            Vm.SuppressNextInspect = true;
            Dispatcher.UIThread.Post(() =>
            {
                if (Vm != null) Vm.SuppressNextInspect = false;
            }, DispatcherPriority.Input);

            // Preserve multi-selection when right-clicking an already-selected row
            if (rowItem != null && AssetDataGrid.SelectedItems.Count > 1 && AssetDataGrid.SelectedItems.Contains(rowItem))
            {
                e.Handled = true;
            }
            return;
        }

        if (props.IsLeftButtonPressed && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
        {
            // Suppress automatic inspection during multi-selection (Ctrl+Click / Shift+Click)
            Vm.SuppressNextInspect = true;
            Dispatcher.UIThread.Post(() =>
            {
                if (Vm != null) Vm.SuppressNextInspect = false;
            }, DispatcherPriority.Input);
            return;
        }

        if (props.IsLeftButtonPressed && e.KeyModifiers == KeyModifiers.None && rowItem != null)
        {
            // If this row was previously selected via right-click without inspecting, left-click opens it
            if (ReferenceEquals(Vm.SelectedFile, rowItem) &&
                (!Vm.HasSelectedAsset || !string.Equals(Vm.InspectedFilePath, rowItem.Path, StringComparison.OrdinalIgnoreCase)))
            {
                Vm.InspectFile(rowItem);
            }
        }
    }

    private void OnAssetGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Vm == null) return;
        var row = (e.Source as Visual)?.FindAncestorOfType<DataGridRow>();
        if (row?.DataContext is VirtualFileItem item)
        {
            Vm.OpenFileInTab(item, asPreview: false);
        }
    }

    private void OnOpenInNewTabClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var items = GetSelectedAssetItems();
        foreach (var item in items.Take(8))
            Vm.OpenFileInTab(item, asPreview: false);
    }

    private void OnInspectorTabPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Vm == null || sender is not Control { DataContext: InspectorTabItem tab }) return;
        var props = e.GetCurrentPoint(sender as Visual).Properties;

        if (props.IsMiddleButtonPressed)
        {
            e.Handled = true;
            Vm.CloseInspectorTabCommand.Execute(tab);
            return;
        }

        if (props.IsLeftButtonPressed)
        {
            // Don't hijack clicks on the inline Pin or Close buttons
            if ((e.Source as Visual)?.FindAncestorOfType<Button>() != null)
                return;

            Vm.ActivateInspectorTabCommand.Execute(tab);
        }
    }

    private void OnInspectorTabDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Vm == null || sender is not Control { DataContext: InspectorTabItem tab }) return;
        if ((e.Source as Visual)?.FindAncestorOfType<Button>() != null)
            return;
        Vm.PromoteInspectorTab(tab);
    }

    private void OnInspectorTabGoToFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || (sender as Control)?.DataContext is not InspectorTabItem tab) return;
        Vm.GoToFolderInExplorer(tab.File);
    }

    private async void OnInspectorTabCopyPathClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Clipboard == null || (sender as Control)?.DataContext is not InspectorTabItem tab) return;
        await Clipboard.SetTextAsync(tab.FullPath);
        Vm.StatusText = $"Copied path: {tab.FullPath}";
    }

    private List<VirtualFileItem> GetSelectedAssetItems()
    {
        var items = AssetDataGrid?.SelectedItems?.OfType<VirtualFileItem>().ToList() ?? [];
        if (items.Count == 0 && Vm?.SelectedFile != null)
            items.Add(Vm.SelectedFile);
        return items;
    }

    private void OnAssetContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (Vm == null) return;
        var items = GetSelectedAssetItems();
        if (items.Count == 0)
        {
            e.Cancel = true;
            return;
        }

        var settings = Vm.ExportSettings;
        var texFmt = settings.TextureFormat;
        var meshFmt = settings.MeshFormat;
        bool isSingle = items.Count == 1;
        var single = isSingle ? items[0] : null;
        var singleExt = single?.Extension.ToLowerInvariant() ?? string.Empty;

        bool anyUasset = items.Any(f => f.Extension.Equals(".uasset", StringComparison.OrdinalIgnoreCase));
        bool anyUmap = items.Any(f => f.Extension.Equals(".umap", StringComparison.OrdinalIgnoreCase));
        bool anyLocres = items.Any(f => f.Extension.Equals(".locres", StringComparison.OrdinalIgnoreCase));
        bool anyStandaloneImg = items.Any(f => UnrealWorkspaceService.IsStandaloneImageExtension(f.Extension));
        bool anyAudioFile = items.Any(f =>
            UnrealWorkspaceService.IsStandaloneAudioExtension(f.Extension) ||
            UnrealWorkspaceService.IsAudioBankExtension(f.Extension));

        // If the single right-clicked .uasset is currently inspected, tailor actions to its exact export kind
        bool isInspectedSingle = isSingle && Vm.HasSelectedAsset &&
            string.Equals(Vm.InspectedFilePath, single!.Path, StringComparison.OrdinalIgnoreCase);

        bool showJson = anyUasset || anyUmap || anyLocres;
        bool showTexture = anyStandaloneImg || (anyUasset && (!isInspectedSingle || Vm.HasTexture));
        bool showMesh = anyUasset && (!isInspectedSingle || Vm.HasMesh);
        bool showAnim = anyUasset && (!isInspectedSingle || Vm.HasActiveAnimation);
        bool showAudio = anyAudioFile || (anyUasset && (!isInspectedSingle || Vm.HasAudio));
        bool showRaw = !isSingle || anyUasset || anyUmap || anyLocres || anyStandaloneImg || anyAudioFile;

        // Dynamic primary Export label
        if (!isSingle)
        {
            CtxExportSmart.Header = $"Export Selected ({items.Count:N0})";
        }
        else if (isInspectedSingle && singleExt == ".uasset")
        {
            CtxExportSmart.Header = Vm.HasTexture
                ? $"Export Texture ({settings.GetTextureExtension()})"
                : Vm.HasMesh
                    ? $"Export 3D Mesh ({settings.GetMeshExtension()})"
                    : Vm.HasActiveAnimation
                        ? "Export Animation (.psa)"
                        : Vm.HasAudio
                            ? $"Export Audio ({settings.AudioFormat})"
                            : "Export (.json)";
        }
        else if (UnrealWorkspaceService.IsAudioBankExtension(singleExt))
        {
            CtxExportSmart.Header = $"Export Bank Tracks ({settings.AudioFormat})";
        }
        else if (UnrealWorkspaceService.IsStandaloneAudioExtension(singleExt))
        {
            CtxExportSmart.Header = $"Export Audio ({settings.AudioFormat})";
        }
        else if (singleExt is ".locres" or ".umap")
        {
            CtxExportSmart.Header = "Export (.json)";
        }
        else if (singleExt == ".uasset")
        {
            CtxExportSmart.Header = "Export (Smart)";
        }
        else
        {
            CtxExportSmart.Header = string.IsNullOrEmpty(singleExt) ? "Export" : $"Export ({singleExt})";
        }

        CtxExportJson.IsVisible = showJson;
        CtxExportRaw.IsVisible = showRaw;
        CtxExportRaw.Header = isSingle && !string.IsNullOrEmpty(singleExt)
            ? $"Raw Data ({singleExt})"
            : "Raw Data (Original)";

        CtxExportTexture.IsVisible = showTexture;
        CtxExportTexture.Header = $"Texture ({texFmt})";

        CtxExportMesh.IsVisible = showMesh;
        CtxExportMesh.Header = $"3D Mesh ({meshFmt})";

        CtxExportAnimation.IsVisible = showAnim;

        CtxExportAudio.IsVisible = showAudio;
        CtxExportAudio.Header = $"Audio ({settings.AudioFormat})";

        bool anySubFormat = showJson || showRaw || showTexture || showMesh || showAnim || showAudio;
        if (!anySubFormat && isSingle)
        {
            // Simple loose file (e.g. .ini, .txt, .cfg): show Export (.ini) + Save As... cleanly without a submenu
            CtxExportAsMenu.IsVisible = false;
            CtxExportSaveAsDirect.IsVisible = true;
        }
        else
        {
            CtxExportSaveAsDirect.IsVisible = false;
            CtxExportAsMenu.IsVisible = anySubFormat || isSingle;
            CtxExportSaveAs.IsVisible = isSingle;
            CtxExportSaveAsSep.IsVisible = isSingle && anySubFormat;
        }

        CtxAddTo3DScene.IsVisible = anyUasset;

        bool allFavorited = items.All(Vm.IsFileFavorited);
        CtxAssetFavorite.Header = allFavorited
            ? (isSingle ? "Remove from Favorites" : $"Remove from Favorites ({items.Count:N0})")
            : (isSingle ? "Add to Favorites" : $"Add to Favorites ({items.Count:N0})");
    }

    private void OnToggleAssetFavoriteClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var items = GetSelectedAssetItems();
        if (items.Count > 0)
            Vm.ToggleFilesFavorite(items);
    }

    private async Task ExportSelectedWithModeAsync(string mode)
    {
        if (Vm == null) return;
        var items = GetSelectedAssetItems();
        if (items.Count == 0)
        {
            Vm.StatusText = "Select one or more files first.";
            return;
        }

        var label = items.Count == 1 ? items[0].Name : $"{items.Count} selected files";
        await Vm.ExportItemsAsync(items, mode, label);
    }

    private async void OnExportSelectedSmartClick(object? sender, RoutedEventArgs e) => await ExportSelectedWithModeAsync("Smart");
    private async void OnExportSelectedJsonClick(object? sender, RoutedEventArgs e) => await ExportSelectedWithModeAsync("JSON");
    private async void OnExportSelectedRawClick(object? sender, RoutedEventArgs e) => await ExportSelectedWithModeAsync("Raw");
    private async void OnExportSelectedTextureClick(object? sender, RoutedEventArgs e) => await ExportSelectedWithModeAsync("Texture");
    private async void OnExportSelectedMeshClick(object? sender, RoutedEventArgs e) => await ExportSelectedWithModeAsync("Mesh");
    private async void OnExportSelectedAnimationClick(object? sender, RoutedEventArgs e) => await ExportSelectedWithModeAsync("Animation");
    private async void OnExportSelectedAudioClick(object? sender, RoutedEventArgs e) => await ExportSelectedWithModeAsync("Audio");

    private async void OnAudioBankTrackSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (Vm == null) return;
        if (AudioBankTrackList?.SelectedItem is AudioTrackEntry track)
            await Vm.SelectAudioTrackAsync(track, autoPlay: true);
    }

    private async void OnExportAudioWavClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.SelectedAudioTrack == null) return;
        var suggested = System.IO.Path.ChangeExtension(Vm.SelectedAudioTrack.Name, ".wav");
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Audio as WAV",
            SuggestedFileName = suggested,
            DefaultExtension = "wav",
            FileTypeChoices = [new FilePickerFileType("WAV Audio (*.wav)") { Patterns = ["*.wav"] }]
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportCurrentAudioTrackAsync(path, asWav: true);
    }

    private async void OnExportAudioRawClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.SelectedAudioTrack == null) return;
        var rawExt = Vm.SelectedAudioTrack.SourceFormat.TrimStart('.').ToLowerInvariant();
        var suggested = System.IO.Path.ChangeExtension(Vm.SelectedAudioTrack.Name, "." + rawExt);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"Export Raw Audio (.{rawExt})",
            SuggestedFileName = suggested,
            DefaultExtension = rawExt
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportCurrentAudioTrackAsync(path, asWav: false);
    }

    private async void OnExportSelectedSaveAsClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var item = GetSelectedAssetItems().FirstOrDefault();
        if (item == null) return;

        var ext = item.Extension.TrimStart('.');
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"Save {item.Name} As",
            SuggestedFileName = item.Name,
            DefaultExtension = string.IsNullOrEmpty(ext) ? null : ext
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            await Vm.ExportSingleFileSaveAsAsync(item, path);
    }

    private async Task ExportSelectedFolderWithModeAsync(string mode)
    {
        if (Vm == null) return;
        var folder = ExplorerTreeView?.SelectedItem as FolderNode ?? Vm.SelectedFolder ?? Vm.RootFolders.FirstOrDefault();
        if (folder == null)
        {
            Vm.StatusText = "No folder selected in Explorer.";
            return;
        }

        await Vm.ExportFolderAsync(folder, mode);
    }

    private async void OnExportFolderSmartClick(object? sender, RoutedEventArgs e) => await ExportSelectedFolderWithModeAsync("Smart");
    private async void OnExportFolderJsonClick(object? sender, RoutedEventArgs e) => await ExportSelectedFolderWithModeAsync("JSON");
    private async void OnExportFolderRawClick(object? sender, RoutedEventArgs e) => await ExportSelectedFolderWithModeAsync("Raw");
    private async void OnExportFolderTextureClick(object? sender, RoutedEventArgs e) => await ExportSelectedFolderWithModeAsync("Texture");

    private async void OnCopyFolderPathClick(object? sender, RoutedEventArgs e)
    {
        var folder = ExplorerTreeView?.SelectedItem as FolderNode ?? Vm?.SelectedFolder;
        if (folder == null) return;
        var path = folder.IsRoot ? "/" : folder.FullPath;
        if (Clipboard != null)
            await Clipboard.SetTextAsync(path);
        if (Vm != null)
            Vm.StatusText = $"Copied folder path: {path}";
    }

    private void OnFolderContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (Vm == null) return;
        var folder = ExplorerTreeView?.SelectedItem as FolderNode ?? Vm.SelectedFolder;
        bool canFavorite = folder != null && !folder.IsRoot;
        CtxFolderFavorite.IsVisible = canFavorite;
        CtxFolderFavoriteSep.IsVisible = canFavorite;
        if (canFavorite)
            CtxFolderFavorite.Header = Vm.IsFolderFavorited(folder) ? "Remove from Favorites" : "Add to Favorites";
    }

    private void OnToggleFolderFavoriteClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var folder = ExplorerTreeView?.SelectedItem as FolderNode ?? Vm.SelectedFolder;
        if (folder != null && !folder.IsRoot)
            Vm.ToggleFolderFavorite(folder);
    }

    private static FavoriteDisplayItem? ExtractFavoriteItem(object? sender)
        => (sender as Control)?.DataContext as FavoriteDisplayItem;

    private void OnFavoriteRowPointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (Vm == null || sender is not Control control) return;
        if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed) return;

        // Ignore clicks on the inline remove button so it doesn't also trigger navigation
        var src = e.Source as Visual;
        while (src != null && !ReferenceEquals(src, control))
        {
            if (src is Button) return;
            src = src.GetVisualParent();
        }

        if (control.DataContext is FavoriteDisplayItem fav)
            Vm.NavigateToFavorite(fav);
    }

    private void OnFavoriteOpenClick(object? sender, RoutedEventArgs e)
    {
        var fav = ExtractFavoriteItem(sender);
        if (fav != null) Vm?.NavigateToFavorite(fav);
    }

    private void OnFavoriteRemoveClick(object? sender, RoutedEventArgs e)
    {
        var fav = ExtractFavoriteItem(sender);
        if (fav != null) Vm?.RemoveFavorite(fav);
    }

    private void OnFavoriteMoveUpClick(object? sender, RoutedEventArgs e)
    {
        var fav = ExtractFavoriteItem(sender);
        if (fav != null) Vm?.MoveFavorite(fav, -1);
    }

    private void OnFavoriteMoveDownClick(object? sender, RoutedEventArgs e)
    {
        var fav = ExtractFavoriteItem(sender);
        if (fav != null) Vm?.MoveFavorite(fav, 1);
    }

    private async void OnFavoriteCopyPathClick(object? sender, RoutedEventArgs e)
    {
        var fav = ExtractFavoriteItem(sender);
        if (fav == null || Clipboard == null) return;
        await Clipboard.SetTextAsync(fav.Path);
        if (Vm != null)
            Vm.StatusText = $"Copied favorite path: {fav.Path}";
    }

    private async void OnFavoriteRenameClick(object? sender, RoutedEventArgs e)
    {
        var fav = ExtractFavoriteItem(sender);
        if (fav == null || Vm == null) return;

        var result = await PromptFavoriteAliasAsync(fav);
        if (result != null)
            Vm.RenameFavorite(fav, result);
    }

    private async Task<string?> PromptFavoriteAliasAsync(FavoriteDisplayItem fav)
    {
        var input = new TextBox
        {
            Text = fav.Alias,
            Watermark = fav.BaseName,
            Margin = new Thickness(0, 6, 0, 12)
        };

        string? result = null;
        var dlg = new Window
        {
            Title = "Rename Favorite",
            Width = 380,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Avalonia.Media.Brush.Parse("#0E131B"),
            Foreground = Avalonia.Media.Brush.Parse("#E2E8F0")
        };

        var saveBtn = new Button { Content = "Save", Padding = new Thickness(14, 5) };
        saveBtn.Classes.Add("accent");
        saveBtn.Click += (_, _) => { result = input.Text ?? string.Empty; dlg.Close(); };

        var clearBtn = new Button { Content = "Reset Default", Padding = new Thickness(10, 5) };
        clearBtn.Classes.Add("subtle");
        clearBtn.Click += (_, _) => { result = string.Empty; dlg.Close(); };

        var cancelBtn = new Button { Content = "Cancel", Padding = new Thickness(12, 5) };
        cancelBtn.Classes.Add("subtle");
        cancelBtn.Click += (_, _) => { result = null; dlg.Close(); };

        input.KeyDown += (_, ke) =>
        {
            if (ke.Key == Avalonia.Input.Key.Enter) { result = input.Text ?? string.Empty; dlg.Close(); }
            else if (ke.Key == Avalonia.Input.Key.Escape) { result = null; dlg.Close(); }
        };

        var buttons = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8
        };
        buttons.Children.Add(clearBtn);
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(saveBtn);

        var body = new StackPanel { Margin = new Thickness(16) };
        body.Children.Add(new TextBlock
        {
            Text = "Custom alias (leave empty to use the original name):",
            FontSize = 12,
            Foreground = Avalonia.Media.Brush.Parse("#94A3B8")
        });
        body.Children.Add(new TextBlock
        {
            Text = fav.Path,
            FontSize = 11,
            Foreground = Avalonia.Media.Brush.Parse("#64748B"),
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 3, 0, 2)
        });
        body.Children.Add(input);
        body.Children.Add(buttons);

        dlg.Content = body;
        dlg.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        await dlg.ShowDialog(this);
        return result;
    }

    private async void OnSearchBoxKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (Vm == null) return;

        if (e.Key == Avalonia.Input.Key.Escape && Vm.HasSearchQuery)
        {
            e.Handled = true;
            Vm.SearchQuery = string.Empty;
            return;
        }

        if (e.Key == Avalonia.Input.Key.Enter)
        {
            e.Handled = true;
            if (Vm.SearchInContent)
                await Vm.ExecuteContentSearchAsync();
            else
                Vm.ApplySearchImmediately();
        }
    }

    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnMountWorkspaceClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var mode = Vm.SelectedMountMode;

        if (mode == "All")
        {
            await Vm.LoadSelectedProfileWithSnapshotAsync(null, "All");
            return;
        }

        // If this profile is already mounted and a comparison is active, switch the filter immediately
        if (Vm.IsSelectedProfileMounted && Vm.HasActiveComparison)
        {
            Vm.SelectedDeltaMode = mode;
            return;
        }

        // Prompt for an older .pfsnap snapshot (just like a patch-delta loader)
        var suggestedStart = await StorageProvider.TryGetFolderFromPathAsync(Vm.SnapshotsDirectory);
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Select an older Snapshot (.pfsnap) to mount in '{mode}' mode",
            AllowMultiple = false,
            SuggestedStartLocation = suggestedStart,
            FileTypeFilter =
            [
                new FilePickerFileType("PakForge Snapshot (*.pfsnap)") { Patterns = ["*.pfsnap"] },
                FilePickerFileTypes.All
            ]
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;

        // Reuse the already-mounted profile instead of remounting all archives from scratch
        if (Vm.IsSelectedProfileMounted)
        {
            Vm.LoadSnapshotAndCompare(path, mode);
            return;
        }

        await Vm.LoadSelectedProfileWithSnapshotAsync(path, mode);
    }

    private async void OnCompareOldProfileClick(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Vm.Profiles.Count == 0) return;
        var dlg = new SelectProfileDialog(Vm.Profiles);
        var oldProfile = await dlg.ShowDialog<GameProfile?>(this);
        if (oldProfile != null)
            await Vm.CompareWithProfileAsync(oldProfile);
    }

    private bool _isDraggingSplitDiffDivider;

    private void OnSplitDiffDividerPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Vm == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _isDraggingSplitDiffDivider = true;
        e.Pointer.Capture(sender as IInputElement);
        e.Handled = true;
    }

    private void OnSplitDiffDividerPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDraggingSplitDiffDivider || Vm == null || SplitDiffContainer == null) return;
        double totalWidth = SplitDiffContainer.Bounds.Width;
        if (totalWidth > 100)
        {
            double x = e.GetPosition(SplitDiffContainer).X;
            Vm.SetDiffSplitRatio(x / totalWidth);
        }
        e.Handled = true;
    }

    private void OnSplitDiffDividerPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDraggingSplitDiffDivider) return;
        _isDraggingSplitDiffDivider = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnSplitDiffDividerDoubleTapped(object? sender, TappedEventArgs e)
    {
        Vm?.ResetDiffSplitCommand.Execute(null);
        e.Handled = true;
    }

    private void OnTextureCanvasPointerWheelChanged(object? sender, Avalonia.Input.PointerWheelEventArgs e)
    {
        if (Vm == null || !Vm.HasTexture) return;
        if (e.Delta.Y > 0)
            Vm.ZoomInCommand.Execute(null);
        else if (e.Delta.Y < 0)
            Vm.ZoomOutCommand.Execute(null);
        e.Handled = true;
    }
}
