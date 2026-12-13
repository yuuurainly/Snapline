using System.Windows;
using System.Windows.Threading;
using LiangTu.App.Infrastructure;

namespace LiangTu.App.Windows;

public partial class ToastWindow : Window
{
    private readonly DispatcherTimer _timer;
    private readonly Action? _action;

    public ToastWindow(string message, string? actionText = null, Action? action = null)
    {
        InitializeComponent();
        MessageText.Text = message;
        _action = action;

        if (!string.IsNullOrWhiteSpace(actionText) && action is not null)
        {
            ActionButton.Content = actionText;
            ActionButton.Visibility = Visibility.Visible;
        }

        var lifetime = _action is null ? 2.2 : 5.0;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(lifetime) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Close();
        };
        Loaded += ToastWindow_Loaded;
        Closed += (_, _) => _timer.Stop();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExstyle);
        NativeMethods.SetWindowLong(
            handle,
            NativeMethods.GwlExstyle,
            style | NativeMethods.WsExToolwindow | NativeMethods.WsExNoactivate);
    }

    private void ToastWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var monitor = ScreenGeometry.GetMonitorFromCursor();
        Left = (monitor.WorkArea.Right / monitor.Scale) - Width - 8;
        Top = (monitor.WorkArea.Bottom / monitor.Scale) - ActualHeight - 8;
        _timer.Start();
    }

    private void ActionButton_Click(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        Close();
        _action?.Invoke();
    }
}
