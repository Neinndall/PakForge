using Avalonia.Controls;
using Avalonia.Interactivity;
using PakForge.Views.Models;

namespace PakForge.Views;

public partial class ExportSettingsDialog : Window
{
    private readonly ExportSettings _workingCopy;

    public ExportSettingsDialog() : this(new ExportSettings())
    {
    }

    public ExportSettingsDialog(ExportSettings current)
    {
        InitializeComponent();
        _workingCopy = current.Clone();

        TextureFormatBox.ItemsSource = ExportSettings.TextureFormats;
        TextureFormatBox.SelectedItem = _workingCopy.TextureFormat;
        if (TextureFormatBox.SelectedIndex < 0) TextureFormatBox.SelectedIndex = 0;

        MeshFormatBox.ItemsSource = ExportSettings.MeshFormats;
        MeshFormatBox.SelectedItem = _workingCopy.MeshFormat;
        if (MeshFormatBox.SelectedIndex < 0) MeshFormatBox.SelectedIndex = 0;

        AnimationFormatBox.ItemsSource = ExportSettings.AnimationFormats;
        AnimationFormatBox.SelectedItem = _workingCopy.AnimationFormat;
        if (AnimationFormatBox.SelectedIndex < 0) AnimationFormatBox.SelectedIndex = 0;

        AudioFormatBox.ItemsSource = ExportSettings.AudioFormats;
        AudioFormatBox.SelectedItem = _workingCopy.AudioFormat;
        if (AudioFormatBox.SelectedIndex < 0) AudioFormatBox.SelectedIndex = 0;

        DirectoryLayoutBox.ItemsSource = ExportSettings.DirectoryLayouts;
        DirectoryLayoutBox.SelectedItem = _workingCopy.DirectoryLayoutLabel;
        if (DirectoryLayoutBox.SelectedIndex < 0) DirectoryLayoutBox.SelectedIndex = 0;

        OpenAfterExportCheck.IsChecked = _workingCopy.OpenFolderAfterExport;
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        _workingCopy.TextureFormat = TextureFormatBox.SelectedItem as string ?? "PNG";
        _workingCopy.MeshFormat = MeshFormatBox.SelectedItem as string ?? "glTF (.glb)";
        _workingCopy.AnimationFormat = AnimationFormatBox.SelectedItem as string ?? "ActorX (.psa)";
        _workingCopy.AudioFormat = AudioFormatBox.SelectedItem as string ?? "WAV";
        _workingCopy.DirectoryLayoutLabel = DirectoryLayoutBox.SelectedItem as string ?? "Preserve Folders";
        _workingCopy.OpenFolderAfterExport = OpenAfterExportCheck.IsChecked == true;
        Close(_workingCopy);
    }

    private void OnCancel(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }
}
