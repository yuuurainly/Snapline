using LiangTu.App.Infrastructure;
using LiangTu.Core;

namespace LiangTu.App.Services;

public sealed class ClipboardCaptureCoordinator : IDisposable
{
    private readonly AppSettingsAccessor _settings;
    private readonly ClipboardService _clipboard;
    private readonly ImageLibraryService _library;
    private readonly SemaphoreSlim _captureGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private uint _lastHandledSequence;
    private bool _disposed;

    public ClipboardCaptureCoordinator(
        AppSettingsAccessor settings,
        ClipboardService clipboard,
        ImageLibraryService library)
    {
        _settings = settings;
        _clipboard = clipboard;
        _library = library;
        _lastHandledSequence = clipboard.CurrentSequence;
    }

    public async Task<bool> CaptureLatestAsync()
    {
        if (_disposed || !_settings.Current.AutoCollect)
        {
            return false;
        }

        await _captureGate.WaitAsync(_lifetime.Token);
        try
        {
            for (var attempt = 0; attempt < 5 && !_disposed; attempt++)
            {
                var sequence = _clipboard.CurrentSequence;
                if (sequence == 0 || sequence == _lastHandledSequence)
                {
                    return false;
                }

                if (_clipboard.IsSelfCopy())
                {
                    _lastHandledSequence = sequence;
                    return false;
                }

                await Task.Delay(60 + (attempt * 20), _lifetime.Token);
                sequence = _clipboard.CurrentSequence;
                if (sequence == _lastHandledSequence)
                {
                    return false;
                }

                if (_clipboard.IsSelfCopy())
                {
                    _lastHandledSequence = sequence;
                    return false;
                }

                if (!_clipboard.TryReadImage(sequence, out var image) || image is null)
                {
                    continue;
                }

                _lastHandledSequence = sequence;
                await _library.ImportBitmapAsync(image, ImageSourceType.Clipboard);
                return true;
            }

            return false;
        }
        finally
        {
            _captureGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
