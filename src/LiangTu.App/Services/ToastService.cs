using System.Windows;
using LiangTu.App.Windows;

namespace LiangTu.App.Services;

public sealed class ToastService
{
    private ToastWindow? _current;

    public void Show(string message)
    {
        Show(message, null, null);
    }

    public void Show(string message, string? actionText, Action? action)
    {
        var dispatcher = Application.Current.Dispatcher;
        if (!dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => Show(message, actionText, action));
            return;
        }

        _current?.Close();
        _current = new ToastWindow(message, actionText, action);
        _current.Closed += (_, _) => _current = null;
        _current.Show();
    }
}
