using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PakForge.Views.Models;
using PakForge.Views.ViewModels;

namespace PakForge.Views;

public partial class ProfileDialog : Window
{
    public GameProfile? ResultProfile { get; private set; }

    public ProfileDialog()
    {
        InitializeComponent();
        DataContext = new ProfileDialogViewModel();
    }

    public ProfileDialog(GameProfile? existing)
    {
        InitializeComponent();
        DataContext = new ProfileDialogViewModel(existing);
    }

    private ProfileDialogViewModel Vm => (ProfileDialogViewModel)DataContext!;

    private async void OnBrowseGameDir(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select UE4/UE5 Game or Paks Directory",
            AllowMultiple = false
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
        {
            Vm.DirectoryPath = path;
            if (Vm.Name == "New UE5 Game")
                Vm.Name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
        }
    }

    private async void OnGenerateUsmap(object? sender, RoutedEventArgs e)
    {
        if (!System.Enum.TryParse<CUE4Parse.UE4.Versions.EGame>(Vm.SelectedEngineVersion, out var eGame))
            eGame = CUE4Parse.UE4.Versions.EGame.GAME_UE5_4;

        var dlg = new StaticMappingDialog(Vm.DirectoryPath, Vm.Name, eGame, showAssignOption: false);
        var generated = await dlg.ShowDialog<string?>(this);
        if (!string.IsNullOrEmpty(generated))
            Vm.UsmapPath = generated;
    }

    private async void OnBrowseUsmap(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select .usmap Mappings File",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Unreal Mappings (*.usmap)") { Patterns = ["*.usmap"] },
                FilePickerFileTypes.All
            ]
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            Vm.UsmapPath = path;
    }

    private async void OnBrowseExportDir(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Export Directory",
            AllowMultiple = false
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            Vm.ExportDirectory = path;
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        ResultProfile = null;
        Close(null);
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        ResultProfile = Vm.BuildProfile();
        Close(ResultProfile);
    }
}
