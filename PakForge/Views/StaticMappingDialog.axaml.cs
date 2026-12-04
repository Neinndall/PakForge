using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Versions;
using PakForge.Services;

namespace PakForge.Views;

public partial class StaticMappingDialog : Window
{
    private static readonly EUsmapCompressionMethod[] CompressionOptions =
    [
        EUsmapCompressionMethod.ZStandard,
        EUsmapCompressionMethod.Brotli,
        EUsmapCompressionMethod.Oodle,
        EUsmapCompressionMethod.None
    ];

    private readonly string? _archiveDirectory;
    private readonly string? _gameDisplayName;
    private readonly EGame _engineVersion;
    private CancellationTokenSource? _cts;
    private bool _isGenerating;

    public string? GeneratedUsmapPath { get; private set; }
    public bool ShouldAssignToProfile => AssignToProfileCheck.IsVisible && AssignToProfileCheck.IsChecked == true && !string.IsNullOrEmpty(GeneratedUsmapPath);

    public StaticMappingDialog() : this(null, null, EGame.GAME_UE5_4, showAssignOption: false)
    {
    }

    public StaticMappingDialog(string? archiveDirectory, string? gameDisplayName, EGame engineVersion, bool showAssignOption)
    {
        InitializeComponent();

        _archiveDirectory = archiveDirectory;
        _gameDisplayName = gameDisplayName;
        _engineVersion = engineVersion;

        CompressionBox.ItemsSource = CompressionOptions.Select(c => c.ToString()).ToList();
        CompressionBox.SelectedIndex = 0; // ZStandard

        OutputDirBox.Text = StaticMappingService.GetDefaultMappingsDirectory();

        AssignToProfileCheck.IsVisible = showAssignOption;
        AssignToProfileCheck.IsChecked = showAssignOption;
        if (showAssignOption && !string.IsNullOrWhiteSpace(gameDisplayName))
            AssignToProfileCheck.Content = $"Assign generated .usmap to profile '{gameDisplayName}'";

        AutoDetectBtn.IsEnabled = !string.IsNullOrWhiteSpace(archiveDirectory);

        if (!string.IsNullOrWhiteSpace(archiveDirectory))
        {
            var detected = StaticMappingService.TryFindShippingExe(archiveDirectory);
            if (!string.IsNullOrEmpty(detected))
            {
                ExecutablePathBox.Text = detected;
                LogText.Text = $"Auto-detected shipping executable:\n{detected}";
            }
        }

        if (!StaticMappingService.IsAvailable())
        {
            StatusHeaderText.Text = "UsmapGen Unavailable";
            StatusHeaderText.Foreground = Brush.Parse("#F59E0B");
            LogText.Text = "CUE4Parse-Natives.dll with UsmapGen support was not detected on this platform.";
            GenerateBtn.IsEnabled = false;
        }
    }

    private void OnAutoDetectExe(object? sender, RoutedEventArgs e)
    {
        var detected = StaticMappingService.TryFindShippingExe(_archiveDirectory);
        if (!string.IsNullOrEmpty(detected))
        {
            ExecutablePathBox.Text = detected;
            StatusHeaderText.Text = "Executable Detected";
            StatusHeaderText.Foreground = Brush.Parse("#38BDF8");
            LogText.Text = $"Found: {detected}";
        }
        else
        {
            StatusHeaderText.Text = "Not Found";
            StatusHeaderText.Foreground = Brush.Parse("#F59E0B");
            LogText.Text = $"Could not auto-detect a *-Win64-Shipping.exe near '{_archiveDirectory}'. Please select it manually with Browse...";
        }
    }

    private async void OnBrowseExecutable(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Game Win64 Shipping Executable",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Windows Executables (*.exe)") { Patterns = ["*.exe"] },
                FilePickerFileTypes.All
            ]
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            ExecutablePathBox.Text = path;
    }

    private async void OnBrowseOutputDir(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Mappings Output Directory",
            AllowMultiple = false
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            OutputDirBox.Text = path;
    }

    private async void OnGenerate(object? sender, RoutedEventArgs e)
    {
        if (_isGenerating) return;

        string exePath = (ExecutablePathBox.Text ?? string.Empty).Trim();
        string outDir = (OutputDirBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            StatusHeaderText.Text = "Missing Executable";
            StatusHeaderText.Foreground = Brush.Parse("#F87171");
            LogText.Text = "Please select a valid *-Win64-Shipping.exe file first.";
            return;
        }

        int compIdx = Math.Clamp(CompressionBox.SelectedIndex, 0, CompressionOptions.Length - 1);
        var compression = CompressionOptions[compIdx];

        _isGenerating = true;
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        GenerateBtn.IsEnabled = false;
        GenerateBtn.Content = "Generating...";
        CloseBtn.Content = "Cancel";
        OpenFolderBtn.IsVisible = false;
        StatusHeaderText.Text = "Scanning executable...";
        StatusHeaderText.Foreground = Brush.Parse("#38BDF8");

        var logBuilder = new StringBuilder();
        LogText.Text = $"Analyzing {Path.GetFileName(exePath)} ({compression})...";

        try
        {
            var result = await StaticMappingService.GenerateAsync(
                exePath,
                outDir,
                _engineVersion,
                compression,
                _gameDisplayName,
                msg => Dispatcher.UIThread.Post(() =>
                {
                    logBuilder.AppendLine(msg);
                    LogText.Text = logBuilder.ToString().TrimEnd();
                }),
                ct);

            GeneratedUsmapPath = result.OutputPath;
            StatusHeaderText.Text = $"Generated ({result.EngineVersionLabel})";
            StatusHeaderText.Foreground = Brush.Parse("#34D399");
            OpenFolderBtn.IsVisible = true;
            CloseBtn.Content = ShouldAssignToProfile ? "Apply & Close" : "Done";

            if (logBuilder.Length == 0)
                LogText.Text = $"Saved: {result.OutputPath}\nSize: {result.FileSizeBytes:N0} bytes";
        }
        catch (OperationCanceledException)
        {
            StatusHeaderText.Text = "Cancelled";
            StatusHeaderText.Foreground = Brush.Parse("#F59E0B");
        }
        catch (Exception ex)
        {
            StatusHeaderText.Text = "Generation Failed";
            StatusHeaderText.Foreground = Brush.Parse("#F87171");
            if (logBuilder.Length > 0)
                logBuilder.AppendLine();
            logBuilder.Append(ex.Message);
            LogText.Text = logBuilder.ToString();
        }
        finally
        {
            _isGenerating = false;
            GenerateBtn.IsEnabled = true;
            GenerateBtn.Content = "Generate .usmap";
            if (string.IsNullOrEmpty(GeneratedUsmapPath))
                CloseBtn.Content = "Close";
        }
    }

    private void OnOpenFolder(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(GeneratedUsmapPath)) return;
        string? dir = Path.GetDirectoryName(GeneratedUsmapPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{GeneratedUsmapPath}\"") { UseShellExecute = true });
        }
        catch
        {
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e)
    {
        if (_isGenerating)
        {
            _cts?.Cancel();
            return;
        }
        Close(GeneratedUsmapPath);
    }

    protected override void OnClosed(EventArgs e)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        base.OnClosed(e);
    }
}
