using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Notification.Wpf;
using Notification.Wpf.Classes;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media.Imaging;
using MessageBox = System.Windows.MessageBox;

namespace AutoTotal;

internal static class FolderSpy
{
    private static readonly Dictionary<string, FileSystemWatcher> watchers = new();
    private static readonly HashSet<string> extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".apk", ".app", ".exe", ".ee", ".bat", ".cmd", ".ps1", ".cpl", ".cab", ".com",
        ".gadget", ".scr", ".lnk", ".msi", ".mst", ".msp", ".pif", ".paf", ".reg", ".rgs",
        ".vb", ".vbe", ".vbs", ".vbscript", ".ws", ".wsf", ".wsh", ".ahk", ".pdf", ".chm",
        ".docm", ".dotm", ".jar", ".js", ".jse", ".sct", ".jsx", ".mam", ".otm", ".potm",
        ".ppam", ".ppsm", ".pptm", ".py", ".pyc", ".pyo", ".xlam", ".xlsm", ".xltm", ".hta",
        ".dll", ".sys", ".drv", ".zip", ".rar", ".7z", ".iso", ".img", ".tar", ".wim",
        ".xz"
    };

    private static readonly HashSet<string> confirmExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bat", ".cmd", ".js", ".pdf", ".ps1", ".py", ".pyc", ".pyo", ".vbs"
    };

    public static void Add(string? path)
    {
        if (path == null || watchers.ContainsKey(path))
        {
            return;
        }

        FileSystemWatcher watcher = new(path)
        {
            IncludeSubdirectories = true,
            EnableRaisingEvents = true
        };

        watcher.Created += (sender, e) => Task.Run(() => OnFileCreated(e));
        watcher.Renamed += (sender, e) => Task.Run(() => OnFileCreated(e));
        watchers[path] = watcher;
    }

    public static void Remove(string? path)
    {
        if (path == null)
        {
            return;
        }

        if (watchers.TryGetValue(path, out FileSystemWatcher? watcher))
        {
            watcher.Dispose();
            watchers.Remove(path);
        }
    }

    private static async Task OnFileCreated(FileSystemEventArgs e)
    {
        if (!extensions.Contains(Path.GetExtension(e.FullPath)))
        {
            return;
        }

        if (new FileInfo(e.FullPath).Length == 0)
        {
            return;
        }

        async Task ScanTask()
        {
            if (Properties.Settings.Default.BlockFiles)
            {
                Blocker.Block(e.FullPath);
            }

            await Utils.ScanFile(e.FullPath);

            if (Properties.Settings.Default.BlockFiles)
            {
                Blocker.Unblock(e.FullPath);
            }
        }

        if (e.Name!.Contains("AyuGram Desktop\\") || e.Name.Contains("Telegram Desktop\\"))
        {
            TaskCompletionSource<bool> notificationWaiter = new();
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                Data.notificationManager.Show(
                    new NotificationContent
                    {
                        Title = Properties.Resources.DidFileDownload.Replace("%name%", Path.GetFileName(e.Name)),
                        Message = Properties.Resources.CantTrackTelegram,
                        Type = NotificationType.Notification,
                        TrimType = NotificationTextTrimType.NoTrim,
                        Icon = Icon.ExtractAssociatedIcon(e.FullPath)?.ToBitmap().ToBitmapImage(),
                        LeftButtonContent = Properties.Resources.Downloaded,
                        LeftButtonAction = () => notificationWaiter.TrySetResult(true),
                        RightButtonContent = Properties.Resources.DontScan,
                        RightButtonAction = () => notificationWaiter.TrySetResult(false)
                    },
                    expirationTime: Timeout.InfiniteTimeSpan,
                    onClose: () => notificationWaiter.TrySetResult(true));
            });

            await notificationWaiter.Task;
            if (notificationWaiter.Task.Result)
            {
                await ScanTask();
            }

            return;
        }

        if (confirmExtensions.Contains(Path.GetExtension(e.FullPath)))
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                Data.notificationManager.Show(
                    new NotificationContent
                    {
                        Title = $"{Properties.Resources.Scan} {Path.GetFileName(e.Name)}?",
                        Message = Properties.Resources.UploadedOnlyUponConfirmation,
                        Type = NotificationType.None,
                        TrimType = NotificationTextTrimType.NoTrim,
                        Icon = Icon.ExtractAssociatedIcon(e.FullPath)?.ToBitmap().ToBitmapImage(),
                        LeftButtonAction = async () => await ScanTask(),
                        LeftButtonContent = Properties.Resources.Scan,
                        RightButtonContent = Properties.Resources.No,
                        RightButtonAction = () => { }
                    },
                    expirationTime: TimeSpan.FromSeconds(300));
            });

            return;
        }

        await ScanTask();
    }
}

internal static class Utils
{
    private const string VirusTotalFilesApiUrl = "https://www.virustotal.com/api/v3/files/";
    private const string VirusTotalUploadUrl = "https://www.virustotal.com/api/v3/files";
    private const string VirusTotalLargeFileUploadUrl = "https://www.virustotal.com/api/v3/files/upload_url";
    private const int MaxVirusTotalUploadMegabytes = 650;
    private const int SmallFileUploadMegabytes = 32;

    public static BitmapImage ToBitmapImage(this Bitmap bitmap)
    {
        using MemoryStream stream = new();
        bitmap.Save(stream, ImageFormat.Png);
        stream.Position = 0;

        BitmapImage bitmapImage = new();
        bitmapImage.BeginInit();
        bitmapImage.StreamSource = stream;
        bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
        bitmapImage.EndInit();
        return bitmapImage;
    }

    public static async Task ScanFile(string path, bool continueRun = true)
    {
        TaskCompletionSource<bool> notificationWaiter = new();

        if (!File.Exists(path))
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                Data.notificationManager.Show(
                    new NotificationContent
                    {
                        Title = "AutoTotal",
                        Message = Properties.Resources.FileDoesntExist,
                        Type = NotificationType.Error,
                        TrimType = NotificationTextTrimType.NoTrim,
                        Icon = new BitmapImage(new Uri("pack://application:,,,/res/error.png"))
                    },
                    expirationTime: TimeSpan.FromSeconds(5),
                    onClose: () => notificationWaiter.TrySetResult(true));
            });

            await notificationWaiter.Task;
            ExitIfNeeded(continueRun);
            return;
        }

        ShowScanStartedNotification(path);

        string md5;
        using (FileStream hashStream = File.OpenRead(path))
        {
            md5 = BitConverter.ToString(MD5.Create().ComputeHash(hashStream)).Replace("-", "").ToLower();
        }

        using HttpClient httpClient = new();
        httpClient.DefaultRequestHeaders.Add("x-apikey", Properties.Settings.Default.VTKey);

        HttpResponseMessage response;
        JObject result;
        try
        {
            response = await httpClient.GetAsync(VirusTotalFilesApiUrl + md5);
            result = await ReadJsonAsync(response);
        }
        catch (HttpRequestException)
        {
            ShowInternetConnectionError(path);
            ExitIfNeeded(continueRun);
            return;
        }

        int detects;
        if (result["error"]?["code"]?.ToString() == "NotFoundError")
        {
            int? uploadDetects = await UploadAndAnalyzeFile(httpClient, path, continueRun);
            if (!uploadDetects.HasValue)
            {
                return;
            }

            detects = uploadDetects.Value;
        }
        else if (result["error"]?["code"]?.ToString() == "QuotaExceededError")
        {
            ShowQuotaExceededError(path);
            ExitIfNeeded(continueRun);
            return;
        }
        else
        {
            int? existingDetects = await WaitForExistingAnalysis(httpClient, path, result, continueRun);
            if (!existingDetects.HasValue)
            {
                return;
            }

            detects = existingDetects.Value;
        }

        ShowScanResultNotification(path, md5, detects, notificationWaiter);
        await notificationWaiter.Task;
        ExitIfNeeded(continueRun);
    }

    private static void ShowScanStartedNotification(string path)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            Data.notificationManager.Show(
                new NotificationContent
                {
                    Title = "AutoTotal",
                    Message = Properties.Resources.Scanning + Path.GetFileName(path),
                    Type = NotificationType.Notification,
                    TrimType = NotificationTextTrimType.NoTrim,
                    Icon = Icon.ExtractAssociatedIcon(path)?.ToBitmap().ToBitmapImage()
                },
                expirationTime: TimeSpan.FromSeconds(5));
        });
    }

    private static async Task<int?> UploadAndAnalyzeFile(HttpClient httpClient, string path, bool continueRun)
    {
        long size = new FileInfo(path).Length;
        if (size / 1048576 >= MaxVirusTotalUploadMegabytes)
        {
            MessageBox.Show(
                Path.GetFileName(path) + Properties.Resources.FileTooBig,
                Properties.Resources.ScanError,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            ExitIfNeeded(continueRun);
            return null;
        }

        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            Data.progressbars.Add(
                path,
                Data.notificationManager.ShowProgressBar(
                    Properties.Resources.Uploading.Replace("%name%", Path.GetFileName(path)),
                    false,
                    false,
                    "",
                    true,
                    1U,
                    "...",
                    icon: Icon.ExtractAssociatedIcon(path)?.ToBitmap().ToBitmapImage()));
        });

        JObject result;
        try
        {
            string uploadUrl = size / 1048576 < SmallFileUploadMegabytes
                ? VirusTotalUploadUrl
                : (await ReadJsonAsync(await httpClient.GetAsync(VirusTotalLargeFileUploadUrl)))["data"]!.ToString();

            using MultipartFormDataContent multi = new();
            using FileStream fs = new(path, FileMode.Open, FileAccess.Read);
            using StreamContent fileContent = new(fs);

            fileContent.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
            {
                Name = "\"file\"",
                FileName = "\"" + Path.GetFileName(path) + "\""
            };
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            multi.Add(fileContent);

            _ = Task.Run(() => ProgressTracker(Path.GetFileName(path), fs, Data.progressbars[path]));

            HttpResponseMessage response;
            try
            {
                response = await httpClient.PostAsync(uploadUrl, multi, Data.progressbars[path].Cancel);
            }
            catch (HttpRequestException)
            {
                ShowInternetConnectionError(path);
                DisposeProgressBar(path);
                ExitIfNeeded(continueRun);
                return null;
            }
            catch (OperationCanceledException)
            {
                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                {
                    Data.progressbars[path].Dispose();
                });

                ExitIfNeeded(continueRun);
                return null;
            }

            JObject uploadResponse = await ReadJsonAsync(response);
            string url = uploadResponse["data"]!["links"]!["self"]!.ToString();

            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                Data.progressbars[path].Dispose();
                Data.progressbars[path] = Data.notificationManager.ShowProgressBar(
                    Properties.Resources.IsScanning + Path.GetFileName(path),
                    false,
                    false,
                    "",
                    true,
                    1U,
                    "",
                    icon: Icon.ExtractAssociatedIcon(path)?.ToBitmap().ToBitmapImage());
            });

            while (true)
            {
                response = await httpClient.GetAsync(url);
                result = await ReadJsonAsync(response);

                if (result["error"]?["code"]?.ToString() == "QuotaExceededError")
                {
                    ShowQuotaExceededError(path);
                    ExitIfNeeded(continueRun);
                    return null;
                }

                if (result["data"]!["attributes"]!["status"]!.ToString() == "completed")
                {
                    break;
                }

                await Task.Delay(3000);
            }
        }
        catch (HttpRequestException)
        {
            ShowInternetConnectionError(path);
            DisposeProgressBar(path);
            ExitIfNeeded(continueRun);
            return null;
        }

        int detects = Convert.ToInt32(result["data"]!["attributes"]!["stats"]!["malicious"]);
        DisposeProgressBar(path);
        return detects;
    }

    private static async Task<int?> WaitForExistingAnalysis(HttpClient httpClient, string path, JObject result, bool continueRun)
    {
        if (result["data"]!["attributes"]!["last_analysis_date"] == null)
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                Data.progressbars.Add(
                    path,
                    Data.notificationManager.ShowProgressBar(
                        Properties.Resources.IsScanning + Path.GetFileName(path),
                        false,
                        false,
                        "",
                        true,
                        1U,
                        "\u041E\u0442\u043F\u0440\u0430\u0432\u043A\u0430 \u0444\u0430\u0439\u043B\u0430",
                        icon: Icon.ExtractAssociatedIcon(path)?.ToBitmap().ToBitmapImage()));
            });

            try
            {
                while (true)
                {
                    HttpResponseMessage response = await httpClient.GetAsync(result["data"]!["links"]!["self"]!.ToString());
                    result = await ReadJsonAsync(response);

                    if (result["error"]?["code"]?.ToString() == "QuotaExceededError")
                    {
                        ShowQuotaExceededError(path);
                        ExitIfNeeded(continueRun);
                        return null;
                    }

                    if (result["data"]!["attributes"]!["last_analysis_date"] != null)
                    {
                        break;
                    }

                    await Task.Delay(3000);
                }
            }
            catch (HttpRequestException)
            {
                ShowInternetConnectionError(path);
                DisposeProgressBar(path);
                ExitIfNeeded(continueRun);
                return null;
            }

            DisposeProgressBar(path);
        }

        return Convert.ToInt32(result["data"]!["attributes"]!["last_analysis_stats"]!["malicious"]);
    }

    private static void ShowScanResultNotification(string path, string md5, int detects, TaskCompletionSource<bool> notificationWaiter)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            NotificationContent content = new()
            {
                TrimType = NotificationTextTrimType.NoTrim,
                LeftButtonAction = () => Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c start \"\" \"{path}\"",
                    UseShellExecute = true
                }),
                LeftButtonContent = Properties.Resources.Run,
                Message = detects + Properties.Resources.AVsDetected
            };

            if (detects == 0)
            {
                content.Type = NotificationType.Information;
                content.Title = Path.GetFileName(path) + Properties.Resources.Clean;
                content.Message = Properties.Resources._0detects;
                content.Icon = new BitmapImage(new Uri("pack://application:,,,/res/like.png"));
            }
            else if (detects < 5)
            {
                content.Type = NotificationType.Warning;
                content.Title = Path.GetFileName(path) + Properties.Resources.Suspicious;
                content.LeftButtonAction = () => Process.Start("explorer", "https://virustotal.com/gui/file/" + md5);
                content.LeftButtonContent = Properties.Resources.ShowReport;
                content.RightButtonAction = () => { File.Delete(path); };
                content.RightButtonContent = Properties.Resources.Delete;
            }
            else
            {
                content.Type = NotificationType.Error;
                content.Title = Path.GetFileName(path) + Properties.Resources.Dangerous;
                content.LeftButtonAction = () => Process.Start("explorer", "https://virustotal.com/gui/file/" + md5);
                content.LeftButtonContent = Properties.Resources.ShowReport;
                content.RightButtonAction = () => { File.Delete(path); };
                content.RightButtonContent = Properties.Resources.Delete;
            }

            Data.notificationManager.Show(
                content,
                expirationTime: TimeSpan.FromSeconds(10),
                onClose: () => notificationWaiter.TrySetResult(true));
        });
    }

    private static void ShowInternetConnectionError(string path)
    {
        MessageBox.Show(
            Properties.Resources.CheckInternetConnection.Replace("%name%", Path.GetFileName(path)),
            Properties.Resources.ScanError,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private static void ShowQuotaExceededError(string path)
    {
        MessageBox.Show(
            Properties.Resources.QuotaExceeded.Replace("%name%", Path.GetFileName(path)),
            Properties.Resources.TitleLimit,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private static async Task<JObject> ReadJsonAsync(HttpResponseMessage response)
    {
        return JsonConvert.DeserializeObject<JObject>(await response.Content.ReadAsStringAsync())!;
    }

    private static void DisposeProgressBar(string path)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            if (Data.progressbars.TryGetValue(path, out NotifierProgress<(double?, string, string, bool?)>? progressBar))
            {
                progressBar.Dispose();
                Data.progressbars.Remove(path);
            }
        });
    }

    private static void ExitIfNeeded(bool continueRun)
    {
        if (!continueRun)
        {
            Environment.Exit(1);
        }
    }

    private static void ProgressTracker(string name, FileStream fs, NotifierProgress<(double?, string, string, bool?)> progressbar)
    {
        int pos = 0;
        while (!fs.CanRead || pos != 100)
        {
            pos = (int)Math.Round(100 * (fs.Position / (double)fs.Length));
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
                progressbar.Report((pos, "", Properties.Resources.Uploading.Replace("%name%", name), true)));
            Thread.Sleep(100);
        }

        System.Windows.Application.Current.Dispatcher.Invoke(() =>
            progressbar.Report((0, "", Properties.Resources.Processing + name, false)));
    }
}
