using System.Diagnostics;
using System.IO;
using System.Windows;
using LiangTu.Core;

namespace LiangTu.App.Windows;

public partial class HelpWindow : Window
{
    public HelpWindow(string dataDirectory, string regionHotkey, string windowHotkey, string pinHotkey)
    {
        InitializeComponent();
        KeyDown += (_, args) =>
        {
            if (args.Key == System.Windows.Input.Key.Escape)
            {
                Close();
            }
        };

        DataDirectory = dataDirectory;
        DataContext = this;
        RegionHotkey = regionHotkey;
        WindowHotkey = windowHotkey;
        PinHotkey = pinHotkey;
        VersionText.Text = $"v{ProductInfo.Version}";
    }

    public string DataDirectory { get; }

    public string RegionHotkey { get; }

    public string WindowHotkey { get; }

    public string PinHotkey { get; }

    private void OpenDataDirectory_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = DataDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"无法打开数据目录：{ex.Message}", "晾图", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenErrorLog_Click(object sender, RoutedEventArgs e)
    {
        var logPath = Path.Combine(DataDirectory, "errors.log");
        if (!File.Exists(logPath))
        {
            System.Windows.MessageBox.Show(this, "还没有记录到错误。", "晾图", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "notepad.exe",
                Arguments = $"\"{logPath}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"无法打开错误日志：{ex.Message}", "晾图", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
