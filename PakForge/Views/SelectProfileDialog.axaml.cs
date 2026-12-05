using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Interactivity;
using PakForge.Views.Models;

namespace PakForge.Views;

public partial class SelectProfileDialog : Window
{
    public SelectProfileDialog()
    {
        InitializeComponent();
    }

    public SelectProfileDialog(IEnumerable<GameProfile> profiles)
    {
        InitializeComponent();
        ProfileList.ItemsSource = profiles;
        if (ProfileList.ItemCount > 0)
            ProfileList.SelectedIndex = 0;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OnSelect(object? sender, RoutedEventArgs e)
    {
        Close(ProfileList.SelectedItem as GameProfile);
    }
}
