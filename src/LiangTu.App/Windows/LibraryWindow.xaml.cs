using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LiangTu.App.Infrastructure;
using LiangTu.App.Services;
using LiangTu.App.ViewModels;
using LiangTu.Core;

namespace LiangTu.App.Windows;

public partial class LibraryWindow : Window
{
    private readonly ImageLibraryService _library;
    private readonly ClipboardService _clipboard;
    private IReadOnlyList<LibraryImageViewModel> _allEntries = [];
    private bool _loading;
    private bool _refreshRequested;
    private bool _pendingOnly;
    private int _previewVersion;

    public LibraryWindow(ImageLibraryService library, ClipboardService clipboard)
    {
        _library = library;
        _clipboard = clipboard;
        InitializeComponent();
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                Close();
            }
        };

        Loaded += async (_, _) => await RefreshAsync();
        StateChanged += LibraryWindow_StateChanged;
        _library.AssetUpdated += Library_AssetUpdated;
        _library.RopeChanged += Library_RopeChanged;
        Closed += (_, _) =>
        {
            _library.AssetUpdated -= Library_AssetUpdated;
            _library.RopeChanged -= Library_RopeChanged;
        };
    }

    public event EventHandler<ImageAsset>? PreviewRequested;

    public event EventHandler<ImageAsset>? EditRequested;

    public event EventHandler<ImageAsset>? PinRequested;

    public event EventHandler? TrashRequested;

    public event EventHandler<string>? ToastRequested;

    private async Task RefreshAsync()
    {
        if (_loading)
        {
            _refreshRequested = true;
            return;
        }

        _loading = true;
        LoadingText.Visibility = Visibility.Visible;
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            var selectedIds = AssetList.SelectedItems
                .OfType<LibraryImageViewModel>()
                .Select(item => item.Asset.Id)
                .ToHashSet();
            var entries = await _library.GetLibraryEntriesAsync();
            var viewModels = new List<LibraryImageViewModel>(entries.Count);
            foreach (var entry in entries)
            {
                var thumbnail = await _library.GetThumbnailAsync(entry.Asset);
                viewModels.Add(new LibraryImageViewModel(entry, thumbnail));
            }

            _allEntries = viewModels;
            var filtered = ApplyFilter(viewModels);
            AssetList.ItemsSource = filtered;
            foreach (var item in filtered.Where(item => selectedIds.Contains(item.Asset.Id)))
            {
                AssetList.SelectedItems.Add(item);
            }
            if (AssetList.SelectedItems.Count == 0 && filtered.Count > 0)
            {
                AssetList.SelectedIndex = 0;
            }

            CountText.Text = viewModels.Count.ToString();
            PendingCountText.Text = $"待挂 {viewModels.Count(item => !item.IsOnRope)}";
            SummaryText.Text =
                $"已挂 {viewModels.Count(item => item.IsOnRope)} · 待挂 {viewModels.Count(item => !item.IsOnRope)}";
            UpdateEmptyState(filtered.Count);
            UpdateSelectionState();
            await UpdatePreviewAsync();
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"读取图片篮子失败：{ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            LoadingText.Visibility = Visibility.Collapsed;
            _loading = false;
            if (_refreshRequested)
            {
                _refreshRequested = false;
                await RefreshAsync();
            }
        }
    }

    private IReadOnlyList<LibraryImageViewModel> ApplyFilter(
        IReadOnlyList<LibraryImageViewModel> entries)
    {
        return entries
            .Where(item => !_pendingOnly || !item.IsOnRope)
            .OrderByDescending(item => item.Asset.ModifiedAt)
            .ToList();
    }

    private void UpdateEmptyState(int visibleCount)
    {
        EmptyState.Visibility = visibleCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = _pendingOnly ? "没有待挂图片" : "图片架子还是空的";
        EmptyDetail.Text = _pendingOnly
            ? "当前图片都已经挂到晾衣绳上。"
            : "截图、剪贴板图片和手动导入会出现在这里。";
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindAncestor<System.Windows.Controls.Primitives.ButtonBase>(source) is not null)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleMaximize();
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void LibraryWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            FloatingShell.Margin = new Thickness(6);
            FloatingShell.CornerRadius = new CornerRadius(0);
        }
        else
        {
            FloatingShell.Margin = new Thickness(14);
            FloatingShell.CornerRadius = new CornerRadius(16);
        }
    }

    private void CardCheck_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is DependencyObject source && FindAncestor<ListBoxItem>(source) is { } listBoxItem)
        {
            listBoxItem.IsSelected = !listBoxItem.IsSelected;
            AssetList.Focus();
            e.Handled = true;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current)
        where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private void AllFilter_Click(object sender, RoutedEventArgs e)
    {
        _pendingOnly = false;
        AllFilterButton.Tag = "active";
        PendingFilterButton.Tag = null;
        ApplyFilterSelection();
    }

    private void PendingFilter_Click(object sender, RoutedEventArgs e)
    {
        _pendingOnly = true;
        AllFilterButton.Tag = null;
        PendingFilterButton.Tag = "active";
        ApplyFilterSelection();
    }

    private void ApplyFilterSelection()
    {
        AssetList.SelectedItems.Clear();
        var filtered = ApplyFilter(_allEntries);
        AssetList.ItemsSource = filtered;
        if (filtered.Count > 0)
        {
            AssetList.SelectedIndex = 0;
        }

        UpdateEmptyState(filtered.Count);
        UpdateSelectionState();
        _ = UpdatePreviewAsync();
    }

    private void AssetList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AssetList.SelectedItem is LibraryImageViewModel item)
        {
            PreviewRequested?.Invoke(this, item.Asset);
        }
    }

    private void AssetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSelectionState();
        _ = UpdatePreviewAsync();
    }

    private void AssetList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            DeleteSelected_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private async void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAssets();
        if (selected.Count == 0)
        {
            return;
        }

        var confirmation = System.Windows.MessageBox.Show(
            this,
            $"将选中的 {selected.Count} 张图片移到晾图回收站？",
            "移到回收站",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var deletedCount = await _library.DeleteAssetsAsync(selected);
            ToastRequested?.Invoke(this, $"已移入回收站 {deletedCount} 张图片");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"移入回收站失败：{ex.Message}");
        }
    }

    private async void MountSelected_Click(object sender, RoutedEventArgs e)
    {
        var imageIds = AssetList.SelectedItems
            .OfType<LibraryImageViewModel>()
            .Where(item => !item.IsOnRope)
            .Select(item => item.Asset.Id)
            .ToList();
        if (imageIds.Count == 0)
        {
            return;
        }

        try
        {
            await _library.MountAssetsAsync(imageIds);
            ToastRequested?.Invoke(this, $"已挂上 {imageIds.Count} 张图片");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"挂上晾衣绳失败：{ex.Message}");
        }
    }

    private async void UnmountSelected_Click(object sender, RoutedEventArgs e)
    {
        var imageIds = AssetList.SelectedItems
            .OfType<LibraryImageViewModel>()
            .Where(item => item.IsOnRope)
            .Select(item => item.Asset.Id)
            .ToList();
        if (imageIds.Count == 0)
        {
            return;
        }

        try
        {
            await _library.UnmountAssetsAsync(imageIds);
            ToastRequested?.Invoke(this, $"已取下 {imageIds.Count} 张图片");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"取下失败：{ex.Message}");
        }
    }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LibraryImageViewModel item)
        {
            await CopyAssetAsync(item.Asset);
        }
    }

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LibraryImageViewModel item)
        {
            PreviewRequested?.Invoke(this, item.Asset);
        }
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LibraryImageViewModel item)
        {
            EditRequested?.Invoke(this, item.Asset);
        }
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LibraryImageViewModel item)
        {
            PinRequested?.Invoke(this, item.Asset);
        }
    }

    private void OpenTrash_Click(object sender, RoutedEventArgs e)
    {
        TrashRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void Promote_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LibraryImageViewModel item)
        {
            await _library.PromoteToRopeAsync(item.Asset);
            ToastRequested?.Invoke(this, "已挂到晾衣绳");
            await RefreshAsync();
        }
    }

    private async void PreviewCopy_Click(object sender, RoutedEventArgs e)
    {
        if (AssetList.SelectedItem is LibraryImageViewModel item)
        {
            await CopyAssetAsync(item.Asset);
        }
    }

    private void PreviewOpen_Click(object sender, RoutedEventArgs e)
    {
        if (AssetList.SelectedItem is LibraryImageViewModel item)
        {
            PreviewRequested?.Invoke(this, item.Asset);
        }
    }

    private void PreviewEdit_Click(object sender, RoutedEventArgs e)
    {
        if (AssetList.SelectedItem is LibraryImageViewModel item)
        {
            EditRequested?.Invoke(this, item.Asset);
        }
    }

    private void PreviewPin_Click(object sender, RoutedEventArgs e)
    {
        if (AssetList.SelectedItem is LibraryImageViewModel item)
        {
            PinRequested?.Invoke(this, item.Asset);
        }
    }

    private async Task CopyAssetAsync(ImageAsset asset)
    {
        try
        {
            var image = await _library.LoadFullImageAsync(asset);
            _clipboard.CopyImage(image);
            ToastRequested?.Invoke(this, "已复制原图");
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"复制失败：{ex.Message}");
        }
    }

    private async Task UpdatePreviewAsync()
    {
        var version = ++_previewVersion;
        if (AssetList.SelectedItem is not LibraryImageViewModel item)
        {
            PreviewImage.Source = null;
            PreviewImage.Visibility = Visibility.Collapsed;
            PreviewEmptyText.Visibility = Visibility.Visible;
            PreviewEmptyText.Text = "选择一张图片查看大图。";
            PreviewStatusText.Text = string.Empty;
            PreviewNameText.Text = string.Empty;
            PreviewMetaText.Text = string.Empty;
            SetPreviewActionsEnabled(false);
            return;
        }

        PreviewStatusText.Text = item.StatusText;
        PreviewNameText.Text = item.FileName;
        PreviewMetaText.Text =
            $"{item.Dimensions} · {item.SourceText} · {item.ModifiedText}";
        PreviewEmptyText.Text = "正在加载预览…";
        PreviewEmptyText.Visibility = Visibility.Visible;
        SetPreviewActionsEnabled(true);
        try
        {
            var image = await _library.LoadPreviewImageAsync(item.Asset);
            if (version != _previewVersion || !IsLoaded)
            {
                return;
            }

            PreviewImage.Source = image;
            PreviewImage.Visibility = Visibility.Visible;
            PreviewEmptyText.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            if (version == _previewVersion)
            {
                PreviewImage.Source = null;
                PreviewImage.Visibility = Visibility.Collapsed;
                PreviewEmptyText.Text = $"无法预览：{ex.Message}";
            }
        }
    }

    private void SetPreviewActionsEnabled(bool enabled)
    {
        PreviewCopyButton.IsEnabled = enabled;
        PreviewOpenButton.IsEnabled = enabled;
        PreviewEditButton.IsEnabled = enabled;
        PreviewPinButton.IsEnabled = enabled;
    }

    private List<ImageAsset> SelectedAssets()
    {
        return AssetList.SelectedItems
            .OfType<LibraryImageViewModel>()
            .Select(item => item.Asset)
            .ToList();
    }

    private void Library_AssetUpdated(object? sender, ImageAsset e)
    {
        Dispatcher.InvokeAsync(async () => await RefreshAsync());
    }

    private void Library_RopeChanged(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(async () => await RefreshAsync());
    }

    private void UpdateSelectionState()
    {
        var selected = AssetList.SelectedItems.OfType<LibraryImageViewModel>().ToList();
        AssetList.Tag = selected.Count > 1 ? "multi" : "single";
        var mountable = selected.Count(item => !item.IsOnRope);
        var unmountable = selected.Count(item => item.IsOnRope);
        SelectionText.Text = selected.Count == 0
            ? "悬停卡片左上角可勾选多张图片批量操作"
            : $"已选 {selected.Count} 张 · 可挂回 {mountable} · 可取下 {unmountable}";
        MountSelectedButton.IsEnabled = mountable > 0;
        UnmountSelectedButton.IsEnabled = unmountable > 0;
        DeleteSelectedButton.IsEnabled = selected.Count > 0;
        DeleteSelectedButton.Content = selected.Count > 1
            ? $"移入回收站 ({selected.Count})"
            : "移入回收站";
    }
}
