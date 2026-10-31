using System.Windows;
using System.Windows.Input;
using LiangTu.App.Infrastructure;
using LiangTu.App.Services;
using LiangTu.App.ViewModels;

namespace LiangTu.App.Windows;

public partial class TrashWindow : Window
{
    private readonly ImageLibraryService _library;
    private bool _loading;

    public TrashWindow(ImageLibraryService library)
    {
        _library = library;
        InitializeComponent();
        Loaded += async (_, _) => await RefreshAsync();
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                Close();
            }
        };
    }

    private async Task RefreshAsync()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        StatusText.Text = "正在读取回收站…";
        try
        {
            var items = await _library.GetTrashItemsAsync();
            if (!IsLoaded)
            {
                return;
            }

            var viewModels = new List<TrashImageViewModel>(items.Count);
            string? warning = null;
            foreach (var item in items)
            {
                try
                {
                    var thumbnail = await Task.Run(() => ImageCodec.Load(item.TrashPath, 220));
                    viewModels.Add(new TrashImageViewModel(item, thumbnail));
                }
                catch (Exception ex) when (ex is IOException or NotSupportedException)
                {
                    warning = "部分回收站图片已不可读取。";
                }
            }

            TrashList.ItemsSource = viewModels;
            CountText.Text = viewModels.Count.ToString();
            EmptyState.Visibility = viewModels.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            StatusText.Text = warning ?? string.Empty;
            UpdateSelectionState();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"无法读取回收站：{ex.Message}";
        }
        finally
        {
            _loading = false;
        }
    }

    private void TrashList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        UpdateSelectionState();
    }

    private void UpdateSelectionState()
    {
        var selected = TrashList.SelectedItems.Count;
        RestoreButton.IsEnabled = selected > 0;
        DeletePermanentlyButton.IsEnabled = selected > 0;
        if (selected > 0)
        {
            StatusText.Text = $"已选 {selected} 张";
        }
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var ids = TrashList.SelectedItems
            .OfType<TrashImageViewModel>()
            .Select(item => item.Item.ImageId)
            .ToList();
        if (ids.Count == 0)
        {
            return;
        }

        try
        {
            var restored = await _library.RestoreAssetsAsync(ids);
            if (!IsLoaded)
            {
                return;
            }

            await RefreshAsync();
            StatusText.Text = $"已恢复 {restored} 张图片";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"恢复失败：{ex.Message}";
        }
    }

    private async void DeletePermanently_Click(object sender, RoutedEventArgs e)
    {
        var selected = TrashList.SelectedItems.OfType<TrashImageViewModel>().ToList();
        if (selected.Count == 0)
        {
            return;
        }

        var confirmation = System.Windows.MessageBox.Show(
            this,
            $"永久删除选中的 {selected.Count} 张图片？此操作不可恢复。",
            "永久删除",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var deleted = await _library.PermanentlyDeleteAssetsAsync(
                selected.Select(item => item.Item.ImageId).ToList());
            if (!IsLoaded)
            {
                return;
            }

            await RefreshAsync();
            StatusText.Text = $"已永久删除 {deleted} 张图片";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"永久删除失败：{ex.Message}";
        }
    }
}
