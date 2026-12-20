using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiangTu.App.Data;
using LiangTu.App.Infrastructure;
using LiangTu.App.Services;
using LiangTu.App.Windows;
using LiangTu.Core;

namespace LiangTu.App;

public partial class App : Application
{
    private AppPaths _paths = null!;
    private SettingsService _settings = null!;
    private ImageRepository _repository = null!;
    private ImageLibraryService _library = null!;
    private ClipboardService _clipboard = null!;
    private ClipboardCaptureCoordinator _clipboardCapture = null!;
    private ClipboardMonitor _clipboardMonitor = null!;
    private HotkeyService _hotkeys = null!;
    private ToastService _toast = null!;
    private PinManager _pinManager = null!;
    private TrayService _tray = null!;
    private RopeWindow _rope = null!;
    private EventWaitHandle? _showRequestedEvent;
    private RegisteredWaitHandle? _activationRegistration;
    private bool _captureInProgress;
    private bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += App_DispatcherUnhandledException;
        _showRequestedEvent = new EventWaitHandle(
            false,
            EventResetMode.AutoReset,
            "Local\\LiangTu.ShowRequested",
            out var createdNew);
        if (!createdNew)
        {
            _showRequestedEvent.Set();
            _showRequestedEvent.Dispose();
            _showRequestedEvent = null;
            Shutdown();
            return;
        }

        _activationRegistration = ThreadPool.RegisterWaitForSingleObject(
            _showRequestedEvent,
            (_, _) => Dispatcher.BeginInvoke((Action)ActivateExistingInstance),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        try
        {
            _paths = new AppPaths();
            _paths.EnsureDirectories();
            var migrationBackup = new DatabaseMigrationBackupService(_paths)
                .EnsureBackup(ImageRepository.CurrentSchemaVersion);
            if (migrationBackup.BackupDirectory is not null)
            {
                Debug.WriteLine(
                    $"Database backup created before migration: {migrationBackup.BackupDirectory}");
            }

            _settings = new SettingsService(_paths);
            ThemeService.Apply(_settings.Current.Theme);
            _settings.Current.Normalize();

            _repository = new ImageRepository(_paths.DatabasePath);
            _library = new ImageLibraryService(
                _settings,
                _repository,
                new ThumbnailService(_paths.ThumbnailDirectory),
                _paths,
                migrationBackup.BackupDirectory);
            _library.Warning += (_, message) => _toast?.Show(message);
            await _library.InitializeAsync();
            await _library.RecoverPendingEditAsync();
            try
            {
                await _library.PurgeExpiredTrashAsync();
            }
            catch (Exception ex)
            {
                LogException(ex);
            }

            _clipboard = new ClipboardService();
            _clipboardCapture = new ClipboardCaptureCoordinator(_settings, _clipboard, _library);
            _clipboardMonitor = new ClipboardMonitor();
            _hotkeys = new HotkeyService();
            _toast = new ToastService();
            _pinManager = new PinManager(_repository, _library);
            _pinManager.NotificationRequested += (_, message) => _toast.Show(message);
            _pinManager.ReturnFlightRequested += PinManager_ReturnFlightRequested;

            _rope = new RopeWindow(
                _library,
                _settings,
                _clipboard,
                _clipboardCapture,
                _hotkeys,
                _clipboardMonitor);
            if (e.Args.Contains("--ui-test", StringComparer.OrdinalIgnoreCase))
            {
                _rope.WindowStyle = WindowStyle.SingleBorderWindow;
                _rope.AllowsTransparency = false;
                _rope.Background = System.Windows.Media.Brushes.White;
                _rope.ResizeMode = ResizeMode.CanResizeWithGrip;
                _rope.ShowInTaskbar = true;
                _rope.ShowActivated = true;
                _rope.Topmost = false;
            }
            MainWindow = _rope;
            WireRopeEvents();
            _rope.Show();
            _ = VerifyLibraryIntegrityAsync();

            await _pinManager.RestoreAsync();

            _tray = new TrayService(
                _rope.IsExpanded,
                _settings.Current.AutoCollect,
                StartupRegistration.IsEnabled(),
                _settings.Current.RegionHotkey,
                _settings.Current.WindowHotkey,
                _settings.Current.PinHotkey);
            WireTrayEvents();
            _settings.SettingsChanged += Settings_SettingsChanged;
            OpenRequestedStartupWindow(e.Args);
        }
        catch (Exception ex)
        {
            LogException(ex);
            System.Windows.MessageBox.Show(
                $"晾图启动失败：{ex.Message}",
                "晾图",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_settings is not null)
        {
            _settings.SettingsChanged -= Settings_SettingsChanged;
        }

        _pinManager?.Shutdown();
        _hotkeys?.Dispose();
        _clipboardMonitor?.Dispose();
        _clipboardCapture?.Dispose();
        _tray?.Dispose();
        _activationRegistration?.Unregister(null);
        _showRequestedEvent?.Dispose();

        base.OnExit(e);
    }

    private void ActivateExistingInstance()
    {
        if (_exiting)
        {
            return;
        }

        _rope?.ShowRope();
        _tray?.SetRopeState(true);
    }

    private void WireRopeEvents()
    {
        _rope.EditRequested += async (_, asset) => await OpenEditorAsync(asset);
        _rope.PreviewRequested += async (_, asset) => await OpenPreviewAsync(asset);
        _rope.DetachRequested += async (_, request) => await DetachImageAsync(request);
        _rope.ToastRequested += (_, message) => _toast.Show(message);
        _rope.UndoToastRequested += (message, undo) => _toast.Show(message, "撤销", undo);
        _rope.PinRequested += async (_, asset) => await _pinManager.PinAssetAsync(asset);
        _rope.RegionScreenshotRequested += async (_, _) => await CaptureRegionAsync();
        _rope.WindowScreenshotRequested += async (_, _) => await CaptureWindowAsync();
        _rope.PinClipboardRequested += async (_, _) => await PinClipboardAsync();
        _rope.LibraryRequested += (_, _) => OpenLibraryWindow();
    }

    private void WireTrayEvents()
    {
        _tray.ToggleRopeRequested += (_, _) =>
        {
            if (_rope.IsExpanded)
            {
                _rope.HideRopeAnimated();
            }
            else
            {
                _rope.ShowRope();
            }

            _tray.SetRopeState(_rope.IsExpanded);
        };
        _tray.SettingsRequested += (_, _) => OpenSettingsWindow();
        _tray.AutoCollectToggleRequested += (_, _) =>
        {
            var settings = _settings.Clone();
            settings.AutoCollect = !settings.AutoCollect;
            _settings.Save(settings);
        };
        _tray.StartupToggleRequested += (_, _) =>
        {
            var settings = _settings.Clone();
            settings.StartWithWindows = !settings.StartWithWindows;
            _settings.Save(settings);
        };
        _tray.ImportRequested += async (_, _) => await ImportFilesAsync();
        _tray.OpenFolderRequested += (_, _) => OpenScreenshotDirectory();
        _tray.LibraryRequested += (_, _) => OpenLibraryWindow();
        _tray.TrashRequested += (_, _) => OpenTrashWindow();
        _tray.RegionScreenshotRequested += async (_, _) => await CaptureRegionAsync();
        _tray.WindowScreenshotRequested += async (_, _) => await CaptureWindowAsync();
        _tray.PinClipboardRequested += async (_, _) => await PinClipboardAsync();
        _tray.HelpRequested += (_, _) => OpenHelpWindow();
        _tray.ExitRequested += (_, _) => ExitApplication();
    }

    private async Task OpenPreviewAsync(ImageAsset asset)
    {
        _rope.PauseAutoHide();
        try
        {
            var image = await _library.LoadFullImageAsync(asset);
            var preview = new PreviewWindow(asset, image) { Owner = _rope, Topmost = true };
            preview.ShowDialog();
        }
        catch (Exception ex)
        {
            _toast.Show($"无法预览：{ex.Message}");
        }
        finally
        {
            _rope.ResumeAutoHide();
        }
    }

    private async Task OpenEditorAsync(ImageAsset asset, Window? owner = null)
    {
        _rope.PauseAutoHide();
        try
        {
            var image = await _library.LoadFullImageAsync(asset);
            var editor = new EditorWindow(_library, asset, image)
            {
                Owner = owner ?? _rope,
                Topmost = true,
            };
            editor.ShowDialog();
        }
        catch (Exception ex)
        {
            _toast.Show($"无法打开标注：{ex.Message}");
        }
        finally
        {
            _rope.ResumeAutoHide();
        }
    }

    private async Task CaptureRegionAsync()
    {
        if (_captureInProgress)
        {
            return;
        }

        _captureInProgress = true;
        try
        {
            _rope.HideImmediately();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(100);
            var monitor = ScreenGeometry.GetMonitorFromCursor();
            _rope.MoveToMonitor(monitor);
            var background = ScreenCaptureService.Capture(monitor.Bounds);
            var (captured, boundsPixels) = await ShowRegionCaptureAsync(monitor, background);
            if (captured is not null)
            {
                if (boundsPixels is { Width: > 0, Height: > 0 })
                {
                    _rope.RevealImmediatelyForIncomingCapture();
                }

                var asset = await _library.ImportBitmapAsync(captured, ImageSourceType.Screenshot);
                if (boundsPixels is { Width: > 0, Height: > 0 } originRect)
                {
                    await _rope.PlayCaptureFlightImmediateAsync(asset.Id, captured, originRect, monitor);
                }

                _toast.Show("截图已保存");
            }
        }
        catch (Exception ex)
        {
            _toast.Show($"区域截图失败：{ex.Message}");
        }
        finally
        {
            _captureInProgress = false;
            _rope.ShowRope();
            _tray?.SetRopeState(true);
        }
    }

    private async Task CaptureWindowAsync()
    {
        if (_captureInProgress)
        {
            return;
        }

        _captureInProgress = true;
        try
        {
            _rope.HideImmediately();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(100);
            var monitor = ScreenGeometry.GetMonitorFromCursor();
            _rope.MoveToMonitor(monitor);
            var background = ScreenCaptureService.Capture(monitor.Bounds);
            var captureWindow = new WindowCaptureWindow(monitor, background);
            captureWindow.ShowDialog();
            var captured = captureWindow.CapturedImage;
            var boundsPixels = captureWindow.CapturedScreenBoundsPixels;
            if (captured is null)
            {
                _toast.Show("未识别到窗口，请拖动选择区域");
                (captured, boundsPixels) = await ShowRegionCaptureAsync(monitor, background);
            }

            if (captured is not null)
            {
                if (boundsPixels is { Width: > 0, Height: > 0 })
                {
                    _rope.RevealImmediatelyForIncomingCapture();
                }

                var asset = await _library.ImportBitmapAsync(captured, ImageSourceType.Screenshot);
                if (boundsPixels is { Width: > 0, Height: > 0 } originRect)
                {
                    await _rope.PlayCaptureFlightImmediateAsync(asset.Id, captured, originRect, monitor);
                }

                _toast.Show("截图已保存");
            }
        }
        catch (Exception ex)
        {
            _toast.Show($"窗口截图失败：{ex.Message}");
        }
        finally
        {
            _captureInProgress = false;
            _rope.ShowRope();
            _tray?.SetRopeState(true);
        }
    }

    private async Task<(BitmapSource? Image, Rect? ScreenBoundsPixels)> ShowRegionCaptureAsync(
        MonitorGeometry monitor,
        BitmapSource background)
    {
        var window = new RegionCaptureWindow(monitor, background);
        window.ShowDialog();
        await Task.CompletedTask;
        return (window.CapturedImage, window.CapturedScreenBoundsPixels);
    }

    private async Task PinClipboardAsync()
    {
        try
        {
            if (!_clipboard.TryReadImage(out var image) || image is null)
            {
                _toast.Show("剪贴板中没有图片");
                return;
            }

            await _pinManager.PinClipboardImageAsync(image);
        }
        catch (Exception ex)
        {
            _toast.Show($"贴图失败：{ex.Message}");
        }
    }

    private async Task DetachImageAsync(RopeDetachRequest request)
    {
        try
        {
            await _pinManager.DetachToPinAsync(
                request.Asset,
                request.ScreenX,
                request.ScreenY,
                request.SourceTiltDegrees,
                request.OriginScreenBoundsPixels);
        }
        catch (Exception ex)
        {
            _toast.Show($"无法取下图片：{ex.Message}");
        }
    }

    private async void PinManager_ReturnFlightRequested(object? sender, PinReturnFlightEventArgs e)
    {
        try
        {
            await _rope.ReturnDetachedCardAsync(
                e.Asset,
                e.Picture,
                e.ReturnBoundsPixels,
                e.InitialTiltDegrees,
                e.HasReservedRopeSlot);
        }
        catch (Exception ex)
        {
            _toast.Show($"无法返回晾衣绳：{ex.Message}");
        }
    }

    private async Task ImportFilesAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入图片",
            Multiselect = true,
            Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|所有文件|*.*",
        };
        if (dialog.ShowDialog(_rope) != true)
        {
            return;
        }

        foreach (var file in dialog.FileNames)
        {
            try
            {
                await _library.ImportFileAsync(file);
            }
            catch (Exception ex)
            {
                _toast.Show($"无法导入 {Path.GetFileName(file)}：{ex.Message}");
            }
        }

        _rope.ShowRope();
    }

    private void OpenSettingsWindow()
    {
        _rope.PauseAutoHide();
        try
        {
            var settingsWindow = new SettingsWindow(_settings) { Owner = _rope, Topmost = true };
            settingsWindow.ShowDialog();
        }
        finally
        {
            _rope.ResumeAutoHide();
        }
    }

    private void OpenLibraryWindow()
    {
        _rope.PauseAutoHide();
        try
        {
            var libraryWindow = new LibraryWindow(_library, _clipboard) { Owner = _rope, Topmost = true };
            libraryWindow.ToastRequested += (_, message) => _toast.Show(message);
            libraryWindow.PreviewRequested += async (_, asset) => await OpenPreviewAsync(asset);
            libraryWindow.EditRequested += async (_, asset) => await OpenEditorAsync(asset, libraryWindow);
            libraryWindow.PinRequested += async (_, asset) => await _pinManager.PinAssetAsync(asset);
            libraryWindow.TrashRequested += (_, _) => OpenTrashWindow(libraryWindow);
            libraryWindow.ShowDialog();
        }
        finally
        {
            _rope.ResumeAutoHide();
        }
    }

    private void OpenTrashWindow(Window? owner = null)
    {
        _rope.PauseAutoHide();
        try
        {
            var trashWindow = new TrashWindow(_library)
            {
                Owner = owner ?? _rope,
                Topmost = true,
            };
            trashWindow.ShowDialog();
        }
        finally
        {
            _rope.ResumeAutoHide();
        }
    }

    private void OpenRequestedStartupWindow(IReadOnlyList<string> arguments)
    {
        Action? open = arguments.FirstOrDefault()?.ToLowerInvariant() switch
        {
            "--ui-test" => () => _rope.ShowRope(),
            "--open-library" => OpenLibraryWindow,
            "--open-trash" => () => OpenTrashWindow(),
            "--open-settings" => OpenSettingsWindow,
            "--open-help" => () => OpenHelpWindow(),
            _ => null,
        };
        if (open is not null)
        {
            _rope.ShowRope();
            Dispatcher.BeginInvoke(open, DispatcherPriority.ApplicationIdle);
        }
    }

    private void OpenHelpWindow()
    {
        _rope.PauseAutoHide();
        try
        {
            var help = new HelpWindow(
                _paths.RootDirectory,
                _settings.Current.RegionHotkey,
                _settings.Current.WindowHotkey,
                _settings.Current.PinHotkey)
            {
                Owner = _rope,
                Topmost = true,
            };
            help.ShowDialog();
        }
        finally
        {
            _rope.ResumeAutoHide();
        }
    }

    private void OpenScreenshotDirectory()
    {
        try
        {
            Directory.CreateDirectory(_settings.Current.ScreenshotsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _settings.Current.ScreenshotsDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            _toast.Show($"无法打开图片目录：{ex.Message}");
        }
    }

    private void Settings_SettingsChanged(object? sender, EventArgs e)
    {
        try
        {
            StartupRegistration.SetEnabled(_settings.Current.StartWithWindows);
            _tray?.SetAutoCollect(_settings.Current.AutoCollect);
            _tray?.SetStartup(_settings.Current.StartWithWindows);
            _tray?.SetHotkeys(
                _settings.Current.RegionHotkey,
                _settings.Current.WindowHotkey,
                _settings.Current.PinHotkey);
            _rope.ApplySettings();
        }
        catch (Exception ex)
        {
            _toast.Show($"应用设置失败：{ex.Message}");
        }
    }

    private void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _rope.Close();
        Shutdown();
    }

    private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogException(e.Exception);
        _toast?.Show($"发生错误：{e.Exception.Message}");
        e.Handled = true;
    }

    private async Task VerifyLibraryIntegrityAsync()
    {
        try
        {
            var report = await _library.VerifyIntegrityAsync();
            if (!report.HasIssues)
            {
                return;
            }

            var parts = new List<string>();
            if (report.MissingFileCount > 0)
            {
                parts.Add($"{report.MissingFileCount} 张图片文件缺失，卡片将显示占位图");
            }

            if (report.OrphanedRopeItemsRemoved > 0)
            {
                parts.Add($"已清理 {report.OrphanedRopeItemsRemoved} 条无效挂载记录");
            }

            _toast.Show($"图片库检查：{string.Join("；", parts)}。");
        }
        catch (Exception ex)
        {
            LogException(ex);
        }
    }

    private const long MaxErrorLogBytes = 1024 * 1024;

    private void LogException(Exception exception)
    {
        try
        {
            if (_paths is null)
            {
                return;
            }

            var logPath = Path.Combine(_paths.RootDirectory, "errors.log");
            RotateErrorLog(logPath);
            File.AppendAllText(
                logPath,
                $"{DateTimeOffset.Now:O}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void RotateErrorLog(string logPath)
    {
        try
        {
            if (!File.Exists(logPath) || new FileInfo(logPath).Length < MaxErrorLogBytes)
            {
                return;
            }

            var previousPath = logPath + ".1";
            if (File.Exists(previousPath))
            {
                File.Delete(previousPath);
            }

            File.Move(logPath, previousPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

}
