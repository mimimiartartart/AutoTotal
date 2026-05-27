using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using FormsDialogResult = System.Windows.Forms.DialogResult;
using FormsFolderBrowserDialog = System.Windows.Forms.FolderBrowserDialog;

namespace AutoTotal;

public partial class SettingsWindow : Window
{
    private const string DownloadsRegistryPath = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders";
    private const string DownloadsFolderKey = "{374DE290-123F-4565-9164-39C4925E467B}";

    public SettingsWindow()
    {
        InitializeComponent();
        LoadFolders();
        BlockCheckbox.IsChecked = Properties.Settings.Default.BlockFiles;
        AutoRunCheckbox.IsChecked = Autorun.Exists();
    }

    private void AddFolder(object sender, RoutedEventArgs e)
    {
        using var folderBrowserDialog = new FormsFolderBrowserDialog
        {
            SelectedPath = Registry.GetValue(DownloadsRegistryPath, DownloadsFolderKey, string.Empty)!.ToString()!
        };

        FormsDialogResult result = folderBrowserDialog.ShowDialog();
        if (result == FormsDialogResult.OK && !string.IsNullOrWhiteSpace(folderBrowserDialog.SelectedPath))
        {
            if (!Properties.Settings.Default.Folders.Contains(folderBrowserDialog.SelectedPath))
            {
                Properties.Settings.Default.Folders.Add(folderBrowserDialog.SelectedPath);
                Properties.Settings.Default.Save();
                FolderSpy.Add(folderBrowserDialog.SelectedPath);
                Folders.Items.Add(CreateFolderItem(folderBrowserDialog.SelectedPath));
            }
        }
    }

    private void DelFolder(object sender, RoutedEventArgs e)
    {
        string? selectedPath = (Folders.SelectedItem as TextBlock)?.Text;
        FolderSpy.Remove(selectedPath);
        Properties.Settings.Default.Folders.Remove(selectedPath);
        Properties.Settings.Default.Save();
        Folders.Items.Remove(Folders.SelectedItem);
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        Properties.Settings.Default.BlockFiles = BlockCheckbox?.IsChecked ?? false;

        if (AutoRunCheckbox.IsChecked ?? false)
        {
            if (!Autorun.Exists())
            {
                Autorun.Add();
            }
        }
        else if (Autorun.Exists())
        {
            Autorun.Remove();
        }

        Properties.Settings.Default.Save();
        Close();
    }

    private void ChangeVTKey(object sender, RoutedEventArgs e)
    {
        new SetKeyWindow().Show();
    }

    private void LoadFolders()
    {
        foreach (string path in Properties.Settings.Default.Folders?.OfType<string>() ?? Enumerable.Empty<string>())
        {
            Folders.Items.Add(CreateFolderItem(path));
        }
    }

    private static TextBlock CreateFolderItem(string path)
    {
        return new TextBlock { Text = path };
    }
}
