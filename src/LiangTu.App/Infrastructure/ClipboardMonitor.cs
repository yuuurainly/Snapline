namespace LiangTu.App.Infrastructure;

public sealed class ClipboardMonitor : IDisposable
{
    private nint _window;

    public event EventHandler? ClipboardChanged;

    public void Attach(nint window)
    {
        Detach();
        _window = window;
        if (!NativeMethods.AddClipboardFormatListener(window))
        {
            _window = 0;
            throw new System.ComponentModel.Win32Exception(
                System.Runtime.InteropServices.Marshal.GetLastWin32Error(),
                "无法监听剪贴板变化。");
        }
    }

    public bool ProcessWindowMessage(int message)
    {
        if (message != NativeMethods.WmClipboardUpdate)
        {
            return false;
        }

        ClipboardChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Dispose()
    {
        Detach();
    }

    private void Detach()
    {
        if (_window != 0)
        {
            NativeMethods.RemoveClipboardFormatListener(_window);
            _window = 0;
        }
    }
}
