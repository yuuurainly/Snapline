using System.Windows;
using System.Windows.Media.Imaging;
using LiangTu.App.Data;
using LiangTu.App.Windows;
using LiangTu.Core;

namespace LiangTu.App.Services;

public sealed record PinReturnFlightEventArgs(
    ImageAsset Asset,
    BitmapSource Picture,
    Rect ReturnBoundsPixels,
    double InitialTiltDegrees,
    bool HasReservedRopeSlot);

public sealed class PinManager
{
    private readonly ImageRepository _repository;
    private readonly ImageLibraryService _library;
    private readonly Dictionary<Guid, PinWindow> _windows = [];
    private int _cascadeIndex;
    private bool _shuttingDown;

    public PinManager(ImageRepository repository, ImageLibraryService library)
    {
        _repository = repository;
        _library = library;
        _library.AssetUpdated += Library_AssetUpdated;
        _library.AssetTrashed += Library_AssetDeleted;
        _library.AssetDeleted += Library_AssetDeleted;
    }

    public event EventHandler<string>? NotificationRequested;

    public event EventHandler<PinReturnFlightEventArgs>? ReturnFlightRequested;

    public async Task RestoreAsync()
    {
        var states = await Task.Run(_repository.GetPinInstances);
        var ropeItems = await _library.GetRopeItemsAsync();
        var activeOnRopeIds = ropeItems
            .Where(item => !item.IsDetached)
            .Select(item => item.Image.Id)
            .ToHashSet();
        var detachedPinMap = ropeItems
            .Where(item => item.DetachedPinId.HasValue)
            .ToDictionary(item => item.DetachedPinId!.Value, item => item.Image.Id);

        foreach (var state in states)
        {
            if (state.ImageId is null)
            {
                continue;
            }

            var asset = await _library.GetAssetAsync(state.ImageId.Value);
            if (asset is null)
            {
                _repository.DeletePin(state.Id);
                continue;
            }

            if (!File.Exists(asset.FilePath))
            {
                continue;
            }

            try
            {
                var image = await _library.LoadFullImageAsync(asset);
                var isDetachedOwner = detachedPinMap.ContainsKey(state.Id);
                var showReturn = isDetachedOwner || !activeOnRopeIds.Contains(asset.Id);
                OpenWindow(
                    state.Id,
                    state.ImageId,
                    image,
                    state,
                    showReturnToRope: showReturn);
            }
            catch (IOException)
            {
            }
        }
    }

    public async Task PinClipboardImageAsync(BitmapSource image)
    {
        var matchingAsset = await _library.FindMatchingAssetAsync(image);
        var showReturnToRope = matchingAsset is not null
                               && !await IsAssetActivelyOnRopeAsync(matchingAsset.Id);
        OpenNew(matchingAsset?.Id, image, showReturnToRope);
    }

    public async Task PinAssetAsync(ImageAsset asset)
    {
        var image = await _library.LoadFullImageAsync(asset);
        OpenNew(asset.Id, image, !await IsAssetActivelyOnRopeAsync(asset.Id));
    }

    public async Task DetachToPinAsync(
        ImageAsset asset,
        int screenX,
        int screenY,
        double sourceTiltDegrees = 0,
        Rect? originScreenBoundsPixels = null)
    {
        var existingDetached = await FindExistingDetachedWindowAsync(asset.Id);
        if (existingDetached is not null)
        {
            existingDetached.Activate();
            return;
        }

        var image = await _library.LoadFullImageAsync(asset);
        var pinId = Guid.NewGuid();
        var monitor = Infrastructure.ScreenGeometry.GetMonitorFromPoint(screenX, screenY);
        var maxPhotoW = Math.Min(540, (monitor.WorkArea.Width / monitor.Scale) * 0.65);
        var maxPhotoH = Math.Min(420, (monitor.WorkArea.Height / monitor.Scale) * 0.65);
        var (width, height) = PinWindow.ComputeTightWindowSize(
            image.PixelWidth,
            image.PixelHeight,
            maxPhotoW,
            maxPhotoH);
        var left = Math.Clamp(
            (screenX / monitor.Scale) - (width / 2),
            monitor.WorkArea.Left / monitor.Scale,
            Math.Max(monitor.WorkArea.Left / monitor.Scale, (monitor.WorkArea.Right / monitor.Scale) - width));
        var top = Math.Clamp(
            (screenY / monitor.Scale) - (height * 0.36),
            monitor.WorkArea.Top / monitor.Scale,
            Math.Max(monitor.WorkArea.Top / monitor.Scale, (monitor.WorkArea.Bottom / monitor.Scale) - height));
        var state = new PinInstanceState(
            pinId,
            asset.Id,
            left,
            top,
            width,
            height,
            1,
            true,
            DateTimeOffset.UtcNow);

        _repository.UpsertPin(state);
        try
        {
            await _library.DetachFromRopeAsync(asset.Id, pinId);
            OpenWindow(
                pinId,
                asset.Id,
                image,
                state,
                persistImmediately: false,
                showReturnToRope: true,
                sourceTiltDegrees: sourceTiltDegrees,
                detachOriginScreenPixels: originScreenBoundsPixels);
        }
        catch
        {
            _repository.DeletePin(pinId);
            await _library.ReattachToRopeAsync(asset.Id);
            throw;
        }
    }

    public void Shutdown()
    {
        _shuttingDown = true;
        foreach (var window in _windows.Values.ToList())
        {
            _repository.UpsertPin(window.State);
            window.Close();
        }

        _library.AssetUpdated -= Library_AssetUpdated;
        _library.AssetTrashed -= Library_AssetDeleted;
        _library.AssetDeleted -= Library_AssetDeleted;
    }

    private void OpenNew(
        Guid? imageId,
        BitmapSource image,
        bool showReturnToRope = false)
    {
        var monitor = Infrastructure.ScreenGeometry.GetMonitorFromCursor();
        var maxPhotoW = Math.Min(520, (monitor.WorkArea.Width / monitor.Scale) * 0.65);
        var maxPhotoH = Math.Min(400, (monitor.WorkArea.Height / monitor.Scale) * 0.65);
        var (width, height) = PinWindow.ComputeTightWindowSize(
            image.PixelWidth,
            image.PixelHeight,
            maxPhotoW,
            maxPhotoH);
        var offset = (_cascadeIndex++ % 8) * 24;
        var x = (monitor.WorkArea.Left / monitor.Scale)
                + ((monitor.WorkArea.Width / monitor.Scale) - width - 32 - offset);
        var y = (monitor.WorkArea.Top / monitor.Scale)
                + ((monitor.WorkArea.Height / monitor.Scale) - height - 32 - offset);
        var state = new PinInstanceState(
            Guid.NewGuid(),
            imageId,
            Math.Max(0, x),
            Math.Max(0, y),
            width,
            height,
            1,
            true,
            DateTimeOffset.UtcNow);
        OpenWindow(
            state.Id,
            imageId,
            image,
            state,
            persistImmediately: true,
            showReturnToRope: showReturnToRope);
    }

    private void OpenWindow(
        Guid pinId,
        Guid? imageId,
        BitmapSource image,
        PinInstanceState state,
        bool persistImmediately = false,
        bool showReturnToRope = false,
        double sourceTiltDegrees = 0,
        Rect? detachOriginScreenPixels = null)
    {
        var window = new PinWindow(
            pinId,
            imageId,
            image,
            state,
            showReturnToRope,
            sourceTiltDegrees,
            detachOriginScreenPixels);
        _windows[pinId] = window;
        window.PinStateChanged += PinWindow_StateChanged;
        window.ReturnToRopeRequested += PinWindow_ReturnToRopeRequested;
        window.Closed += PinWindow_Closed;
        window.Show();
        if (persistImmediately)
        {
            _repository.UpsertPin(state);
        }
    }

    private async Task<PinWindow?> FindExistingDetachedWindowAsync(Guid imageId)
    {
        var ropeItem = (await _library.GetRopeItemsAsync())
            .FirstOrDefault(item => item.Image.Id == imageId && item.DetachedPinId.HasValue);
        if (ropeItem?.DetachedPinId is { } pinId && _windows.TryGetValue(pinId, out var window))
        {
            return window;
        }

        return null;
    }

    private async Task<bool> IsAssetActivelyOnRopeAsync(Guid imageId)
    {
        var ropeItems = await _library.GetRopeItemsAsync();
        return ropeItems.Any(item => item.Image.Id == imageId && !item.IsDetached);
    }

    private void PinWindow_StateChanged(object? sender, EventArgs e)
    {
        if (sender is PinWindow window)
        {
            _repository.UpsertPin(window.State);
        }
    }

    private async void PinWindow_Closed(object? sender, EventArgs e)
    {
        if (sender is not PinWindow window)
        {
            return;
        }

        window.PinStateChanged -= PinWindow_StateChanged;
        window.ReturnToRopeRequested -= PinWindow_ReturnToRopeRequested;
        window.Closed -= PinWindow_Closed;
        _windows.Remove(window.Id);

        if (_shuttingDown)
        {
            return;
        }

        if (window.ImageId is { } imageId)
        {
            _repository.DeletePin(window.Id);

            // 若该贴图是「从晾衣绳取下」状态且用户点击了关闭（而非返回晾衣绳），
            // 按确认的设计语义将其正式下绳进入图片篮子（待挂），释放绳上空夹占位。
            if (!window.IsReturningToRope)
            {
                var ropeItems = await _library.GetRopeItemsAsync();
                if (ropeItems.Any(item => item.Image.Id == imageId && item.DetachedPinId == window.Id))
                {
                    await _library.RemoveAssetFromRopeAsync(imageId);
                }
            }
        }
    }

    private async void PinWindow_ReturnToRopeRequested(object? sender, EventArgs e)
    {
        if (sender is not PinWindow { ImageId: Guid imageId } window)
        {
            return;
        }

        var asset = await _library.GetAssetAsync(imageId);
        if (asset is null)
        {
            window.Close();
            return;
        }

        try
        {
            var ropeItems = await _library.GetRopeItemsAsync();
            var reservedSlot = ropeItems.FirstOrDefault(item => item.Image.Id == imageId);
            var bounds = window.ReturnBounds;
            var picture = window.Picture;

            window.Close();

            if (ReturnFlightRequested is not null)
            {
                ReturnFlightRequested.Invoke(
                    this,
                    new PinReturnFlightEventArgs(
                        asset,
                        picture,
                        bounds,
                        InitialTiltDegrees: 0,
                        HasReservedRopeSlot: reservedSlot is not null));
                return;
            }

            if (reservedSlot is not null)
            {
                await _library.ReattachToRopeAsync(asset.Id);
            }
            else
            {
                await _library.PromoteToRopeAsync(asset);
            }
        }
        catch (Exception ex)
        {
            NotificationRequested?.Invoke(this, $"无法返回晾衣绳：{ex.Message}");
        }
    }

    private async void Library_AssetUpdated(object? sender, ImageAsset asset)
    {
        foreach (var window in _windows.Values.Where(window => window.ImageId == asset.Id))
        {
            try
            {
                var image = await _library.LoadFullImageAsync(asset);
                window.Dispatcher.Invoke(() => window.UpdateImage(image));
            }
            catch (IOException)
            {
            }
        }
    }

    private void Library_AssetDeleted(object? sender, ImageAsset asset)
    {
        foreach (var window in _windows.Values.Where(window => window.ImageId == asset.Id).ToList())
        {
            window.Dispatcher.Invoke(window.Close);
        }
    }
}
