using Microsoft.Win32;
using Notification.Wpf;
using Notification.Wpf.Classes;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Application = System.Windows.Application;
using FormsContextMenuStrip = System.Windows.Forms.ContextMenuStrip;
using FormsDialogResult = System.Windows.Forms.DialogResult;
using FormsFolderBrowserDialog = System.Windows.Forms.FolderBrowserDialog;
using FormsNotifyIcon = System.Windows.Forms.NotifyIcon;
using FormsOpenFileDialog = System.Windows.Forms.OpenFileDialog;
using FormsToolStripMenuItem = System.Windows.Forms.ToolStripMenuItem;

namespace AutoTotal;

public static class Data
{
    internal static readonly NotificationManager notificationManager = new();
    internal static readonly Dictionary<string, NotifierProgress<(double?, string, string, bool?)>> progressbars = new();
    internal static Mutex? mutex;
    internal static SettingsWindow? settings;
}

public partial class App : Application
{
    private const string ApplicationTitle = "AutoTotal";
    private const string DownloadsRegistryPath = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders";
    private const string DownloadsFolderKey = "{374DE290-123F-4565-9164-39C4925E467B}";
    private const string MutexName = "AutoTotalMutex";
    private const string ScanArgument = "/scan";
    private const string AutorunArgument = "/autorun";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Data.mutex = new Mutex(true, MutexName, out var isOnlyInstance);

        RunFirstTimeSetupIfNeeded(isOnlyInstance);
        CreateHiddenHostWindow();
        StartCommandLineScanIfNeeded(e.Args, isOnlyInstance);

        if (!isOnlyInstance)
        {
            return;
        }

        NotifyIcon notifyIcon = CreateTrayIcon();
        if (!e.Args.Contains(AutorunArgument))
        {
            ShowStartedNotification();
        }

        RestoreFolderWatchers();
    }

    private static void RunFirstTimeSetupIfNeeded(bool isOnlyInstance)
    {
        if (!string.IsNullOrEmpty(AutoTotal.Properties.Settings.Default.VTKey))
        {
            return;
        }

        if (!isOnlyInstance)
        {
            System.Windows.MessageBox.Show(
                AutoTotal.Properties.Resources.FinishFirstSetup,
                ApplicationTitle,
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Environment.Exit(0);
        }

        new SetKeyWindow().ShowDialog();
        AutoTotal.Properties.Settings.Default.Folders = new StringCollection
        {
            Registry.GetValue(DownloadsRegistryPath, DownloadsFolderKey, string.Empty)?.ToString()
        };
        AutoTotal.Properties.Settings.Default.Save();

        if (!Autorun.Exists())
        {
            Autorun.Add();
        }

        Data.notificationManager.Show(
            new NotificationContent
            {
                Title = ApplicationTitle,
                Message = AutoTotal.Properties.Resources.ProgramWillAutostart,
                Type = NotificationType.Information,
                TrimType = NotificationTextTrimType.NoTrim,
                LeftButtonAction = ShowSettings,
                LeftButtonContent = AutoTotal.Properties.Resources.Settings
            },
            expirationTime: TimeSpan.FromSeconds(10));
    }

    private static void CreateHiddenHostWindow()
    {
        new Window
        {
            Width = 1,
            Height = 1,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            Visibility = Visibility.Hidden
        }.Show();
    }

    private static void StartCommandLineScanIfNeeded(string[] args, bool isOnlyInstance)
    {
        if (args.Length == 2 && args[0] == ScanArgument)
        {
            Task.Run(async () => await Utils.ScanFile(args[1], isOnlyInstance));
        }
    }

    private static FormsNotifyIcon CreateTrayIcon()
    {
        return new FormsNotifyIcon
        {
            Visible = true,
            Icon = new Icon(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "at.ico")),
            Text = AutoTotal.Properties.Resources.WorkingInBackground,
            ContextMenuStrip = new FormsContextMenuStrip
            {
                Items =
                {
                    new FormsToolStripMenuItem(AutoTotal.Properties.Resources.Settings, null, (s, e) => ShowSettings()),
                    new FormsToolStripMenuItem(AutoTotal.Properties.Resources.AddFolder, null, (s, e) => AddFolderFromTray()),
                    new FormsToolStripMenuItem(AutoTotal.Properties.Resources.ScanFile, null, (s, e) => ScanFileFromTray()),
                    new FormsToolStripMenuItem(AutoTotal.Properties.Resources.ChangeVTKey, null, (s, e) => new SetKeyWindow().Show()),
                    new FormsToolStripMenuItem(AutoTotal.Properties.Resources.Exit, null, (s, e) => Environment.Exit(1))
                }
            }
        };
    }

    private static void AddFolderFromTray()
    {
        if (Data.settings?.IsVisible ?? false)
        {
            System.Windows.MessageBox.Show(
                AutoTotal.Properties.Resources.AddFolderForce,
                AutoTotal.Properties.Resources.AddingFolder,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            return;
        }

        using var folderBrowserDialog = new FormsFolderBrowserDialog
        {
            SelectedPath = Registry.GetValue(DownloadsRegistryPath, DownloadsFolderKey, string.Empty)!.ToString()!
        };

        FormsDialogResult result = folderBrowserDialog.ShowDialog();
        if (result == FormsDialogResult.OK && !string.IsNullOrWhiteSpace(folderBrowserDialog.SelectedPath))
        {
            if (!AutoTotal.Properties.Settings.Default.Folders.Contains(folderBrowserDialog.SelectedPath))
            {
                AutoTotal.Properties.Settings.Default.Folders.Add(folderBrowserDialog.SelectedPath);
                AutoTotal.Properties.Settings.Default.Save();
                FolderSpy.Add(folderBrowserDialog.SelectedPath);
            }
        }
    }

    private static void ScanFileFromTray()
    {
        using var openFileDialog = new FormsOpenFileDialog();
        FormsDialogResult result = openFileDialog.ShowDialog();

        if (result == FormsDialogResult.OK && !string.IsNullOrWhiteSpace(openFileDialog.FileName))
        {
            Task.Run(async () => await Utils.ScanFile(openFileDialog.FileName));
        }
    }

    private static void ShowStartedNotification()
    {
        Data.notificationManager.Show(
            new NotificationContent
            {
                Title = ApplicationTitle,
                Message = AutoTotal.Properties.Resources.Started,
                Type = NotificationType.Notification,
                TrimType = NotificationTextTrimType.NoTrim,
                LeftButtonAction = ShowSettings,
                LeftButtonContent = AutoTotal.Properties.Resources.Settings,
                Icon = new BitmapImage(new Uri("pack://application:,,,/res/virustotal.png"))
            },
            expirationTime: TimeSpan.FromSeconds(5));
    }

    private static void RestoreFolderWatchers()
    {
        StringCollection foldersToRemove = new();

        foreach (string? path in AutoTotal.Properties.Settings.Default.Folders?.OfType<string?>() ?? Enumerable.Empty<string?>())
        {
            if (!Directory.Exists(path))
            {
                foldersToRemove.Add(path);
                Data.notificationManager.Show(
                    new NotificationContent
                    {
                        Title = AutoTotal.Properties.Resources.DisappearedFolder,
                        Message = path,
                        Type = NotificationType.Information,
                        TrimType = NotificationTextTrimType.NoTrim,
                        LeftButtonAction = ShowSettings,
                        LeftButtonContent = AutoTotal.Properties.Resources.Settings
                    },
                    expirationTime: TimeSpan.FromSeconds(10));

                continue;
            }

            FolderSpy.Add(path);
        }

        if (foldersToRemove.Count == 0)
        {
            return;
        }

        StringCollection? folders = AutoTotal.Properties.Settings.Default.Folders;
        if (folders == null)
        {
            return;
        }

        foreach (string? path in foldersToRemove)
        {
            folders.Remove(path);
        }

        AutoTotal.Properties.Settings.Default.Save();
    }

    private static void ShowSettings()
    {
        if (Data.settings == null)
        {
            Data.settings = new SettingsWindow();
            Data.settings.Closed += (sender, e) => Data.settings = null;
            Data.settings.Show();
            return;
        }

        Data.settings.Focus();
    }
}
