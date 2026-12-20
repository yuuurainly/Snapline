using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LiangTu.App.Infrastructure;
using LiangTu.App.Services;
using LiangTu.App.ViewModels;
using LiangTu.Core;

namespace LiangTu.App.Windows;

public partial class LibraryWindow : Window
{
    private const int MaxBatchMountPerRound = 36;
    private const double FilterSegmentStepDip = 88.0;

    private readonly ImageLibraryService _library;
    private readonly ClipboardService _clipboard;
    private IReadOnlyList<LibraryImageViewModel> _allEntries = [];
    private IReadOnlyList<LibraryImageViewModel> _filteredEntries = [];
    private LibraryImageViewModel? _previewTarget;
    private LibraryImageViewModel? _hoveredItem;
    private Guid? _lastRenderedPreviewId;
    private int _shiftAnchorIndex = -1;
    private bool _loading;
    private bool _refreshRequested;
    private bool _pendingOnly;
    private bool _updatingSelectionControls;
    private bool _batchBarVisible;
    private int _previewVersion;

    public LibraryWindow(ImageLibraryService library, ClipboardService clipboard)
    {
        _library = library;
        _clipboard = clipboard;
        InitializeComponent();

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
            var previousPreviewId = _previewTarget?.Asset.Id;

            var entries = await _library.GetLibraryEntriesAsync();
            var viewModels = new List<LibraryImageViewModel>(entries.Count);
            foreach (var entry in entries)
            {
                var thumbnail = await _library.GetThumbnailAsync(entry.Asset);
                viewModels.Add(new LibraryImageViewModel(entry, thumbnail));
            }

            _allEntries = viewModels;
            _filteredEntries = ApplyFilter(viewModels);
            AssetList.ItemsSource = _filteredEntries;

            _updatingSelectionControls = true;
            try
            {
                AssetList.SelectedItems.Clear();
                foreach (var item in _filteredEntries.Where(item => selectedIds.Contains(item.Asset.Id)))
                {
                    AssetList.SelectedItems.Add(item);
                }
            }
            finally
            {
                _updatingSelectionControls = false;
            }

            _previewTarget = AssetList.SelectedItems.OfType<LibraryImageViewModel>().LastOrDefault()
                             ?? _filteredEntries.FirstOrDefault(item => item.Asset.Id == previousPreviewId)
                             ?? _filteredEntries.FirstOrDefault();

            CountText.Text = viewModels.Count.ToString();
            PendingCountText.Text = $"待挂 {viewModels.Count(item => !item.IsOnRope)}";
            SummaryText.Text =
                $"已挂 {viewModels.Count(item => item.IsOnRope)} · 待挂 {viewModels.Count(item => !item.IsOnRope)}";
            UpdateEmptyState(_filteredEntries.Count);
            UpdateSelectionState();
            await UpdatePreviewAsync();
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"读取图片架子失败：{ex.Message}";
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

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.A && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            SelectAllVisibleItems();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None)
        {
            var quickLookTarget = _hoveredItem ?? ActivePreviewItem();
            if (quickLookTarget is not null)
            {
                e.Handled = true;
                PreviewRequested?.Invoke(this, quickLookTarget.Asset);
                return;
            }
        }

        if (e.Key == Key.Escape)
        {
            if (AssetList.SelectedItems.Count > 0)
            {
                ClearMultiSelection();
                e.Handled = true;
                return;
            }

            Close();
            e.Handled = true;
        }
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
            FloatingShell.CornerRadius = new CornerRadius(14);
        }
    }

    private void AssetItem_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: LibraryImageViewModel vm })
        {
            _hoveredItem = vm;
        }
    }

    private void AssetItem_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: LibraryImageViewModel vm } && ReferenceEquals(_hoveredItem, vm))
        {
            _hoveredItem = null;
        }
    }

    private void SelectAllCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_filteredEntries.Count == 0)
        {
            SelectAllCheckBox.IsChecked = false;
            return;
        }

        if (AssetList.SelectedItems.Count == _filteredEntries.Count)
        {
            ClearMultiSelection();
        }
        else
        {
            SelectAllVisibleItems();
        }
    }

    private void ExitMultiSelect_Click(object sender, RoutedEventArgs e)
    {
        ClearMultiSelection();
    }

    private void SelectAllVisibleItems()
    {
        if (_filteredEntries.Count == 0)
        {
            return;
        }

        AssetList.SelectAll();
        AssetList.Focus();
        UpdateSelectionState();
        _ = UpdatePreviewAsync();
    }

    private void ClearMultiSelection()
    {
        AssetList.SelectedItems.Clear();
        _shiftAnchorIndex = -1;
        UpdateSelectionState();
        _ = UpdatePreviewAsync();
    }

    private void AssetList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source
            || FindAncestor<ListBoxItem>(source) is not { DataContext: LibraryImageViewModel clickedItem } container)
        {
            return;
        }

        // 复选框自身由 CardCheck_PreviewMouseLeftButtonDown 处理
        if (FindNamedAncestor(source, "SelectCheckPill") is not null)
        {
            return;
        }

        var clickedIndex = _filteredEntries.ToList().IndexOf(clickedItem);
        _previewTarget = clickedItem;

        // Shift 区间连选
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _shiftAnchorIndex >= 0 && clickedIndex >= 0)
        {
            SelectContinuousRange(_shiftAnchorIndex, clickedIndex);
            e.Handled = true;
            return;
        }

        // 已处于多选模式时，单击卡片任意位置直接切换勾选（双击仍可打开预览）
        if (AssetList.SelectedItems.Count > 0 && e.ClickCount == 1 && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            container.IsSelected = !container.IsSelected;
            if (container.IsSelected)
            {
                _shiftAnchorIndex = clickedIndex;
            }

            AssetList.Focus();
            e.Handled = true;
            return;
        }

        // 未进入多选模式且未按 Ctrl/Shift 时：单击仅切换右侧预览焦点，不强制钩入多选态
        if (AssetList.SelectedItems.Count == 0 && e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            _shiftAnchorIndex = clickedIndex;
            _ = UpdatePreviewAsync();
            AssetList.Focus();
            e.Handled = true;
        }
    }

    private void CardCheck_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DependencyObject source
            || FindAncestor<ListBoxItem>(source) is not { DataContext: LibraryImageViewModel clickedItem } listBoxItem)
        {
            return;
        }

        var clickedIndex = _filteredEntries.ToList().IndexOf(clickedItem);
        _previewTarget = clickedItem;

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _shiftAnchorIndex >= 0 && clickedIndex >= 0)
        {
            SelectContinuousRange(_shiftAnchorIndex, clickedIndex);
            e.Handled = true;
            return;
        }

        listBoxItem.IsSelected = !listBoxItem.IsSelected;
        if (listBoxItem.IsSelected || _shiftAnchorIndex < 0)
        {
            _shiftAnchorIndex = clickedIndex;
        }

        AssetList.Focus();
        e.Handled = true;
    }

    private void SelectContinuousRange(int fromIndex, int toIndex)
    {
        if (_filteredEntries.Count == 0)
        {
            return;
        }

        var start = Math.Clamp(Math.Min(fromIndex, toIndex), 0, _filteredEntries.Count - 1);
        var end = Math.Clamp(Math.Max(fromIndex, toIndex), 0, _filteredEntries.Count - 1);

        _updatingSelectionControls = true;
        try
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
            {
                AssetList.SelectedItems.Clear();
            }

            for (var i = start; i <= end; i++)
            {
                var entry = _filteredEntries[i];
                if (!AssetList.SelectedItems.Contains(entry))
                {
                    AssetList.SelectedItems.Add(entry);
                }
            }
        }
        finally
        {
            _updatingSelectionControls = false;
        }

        AssetList.Focus();
        UpdateSelectionState();
        _ = UpdatePreviewAsync();
    }

    private static DependencyObject? FindNamedAncestor(DependencyObject? current, string name)
    {
        while (current is not null)
        {
            if (current is FrameworkElement fe && fe.Name == name)
            {
                return fe;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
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
        if (!_pendingOnly)
        {
            return;
        }

        _pendingOnly = false;
        AllFilterButton.Tag = "active";
        PendingFilterButton.Tag = null;
        AnimateFilterSegment(0);
        ApplyFilterSelection();
    }

    private void PendingFilter_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingOnly)
        {
            return;
        }

        _pendingOnly = true;
        AllFilterButton.Tag = null;
        PendingFilterButton.Tag = "active";
        AnimateFilterSegment(FilterSegmentStepDip);
        ApplyFilterSelection();
    }

    private void AnimateFilterSegment(double targetX)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            FilterSegmentSlide.BeginAnimation(TranslateTransform.XProperty, null);
            FilterSegmentSlide.X = targetX;
            return;
        }

        var anim = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(185))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        FilterSegmentSlide.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void ApplyFilterSelection()
    {
        AssetList.SelectedItems.Clear();
        _shiftAnchorIndex = -1;
        _filteredEntries = ApplyFilter(_allEntries);
        AssetList.ItemsSource = _filteredEntries;
        _previewTarget = _filteredEntries.FirstOrDefault();

        UpdateEmptyState(_filteredEntries.Count);
        UpdateSelectionState();
        _ = UpdatePreviewAsync();
    }

    private void AssetList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && FindAncestor<ListBoxItem>(source) is { DataContext: LibraryImageViewModel clicked })
        {
            PreviewRequested?.Invoke(this, clicked.Asset);
            return;
        }

        if (_previewTarget is not null)
        {
            PreviewRequested?.Invoke(this, _previewTarget.Asset);
        }
    }

    private void AssetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingSelectionControls)
        {
            return;
        }

        if (e.AddedItems.OfType<LibraryImageViewModel>().LastOrDefault() is { } latestAdded)
        {
            _previewTarget = latestAdded;
            _shiftAnchorIndex = _filteredEntries.ToList().IndexOf(latestAdded);
        }

        UpdateSelectionState();
        _ = UpdatePreviewAsync();
    }

    private void AssetList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && AssetList.SelectedItems.Count > 0)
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
            $"将选中的 {selected.Count} 张图片移到晾图回收站？（30 天内可随时还原）",
            "批量移入回收站",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var deletedCount = await _library.DeleteAssetsAsync(selected);
            AssetList.SelectedItems.Clear();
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
        var allCandidates = AssetList.SelectedItems
            .OfType<LibraryImageViewModel>()
            .Where(item => !item.IsOnRope)
            .Select(item => item.Asset.Id)
            .ToList();
        if (allCandidates.Count == 0)
        {
            return;
        }

        var batchIds = allCandidates.Take(MaxBatchMountPerRound).ToList();
        var capped = allCandidates.Count > MaxBatchMountPerRound;
        try
        {
            await _library.MountAssetsAsync(batchIds);
            ToastRequested?.Invoke(
                this,
                capped
                    ? $"已挂回前 {batchIds.Count} 张图片（单次上限 {MaxBatchMountPerRound} 张，其余保留在待挂）"
                    : $"已批量挂回 {batchIds.Count} 张图片");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"挂回晾衣绳失败：{ex.Message}");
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
            ToastRequested?.Invoke(this, $"已将 {imageIds.Count} 张图片放入待挂架子");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"放入待挂失败：{ex.Message}");
        }
    }

    private void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedAssets();
        if (selected.Count == 0)
        {
            return;
        }

        if (selected.Count == 1)
        {
            var single = selected[0];
            if (!File.Exists(single.FilePath))
            {
                ToastRequested?.Invoke(this, "原图文件不存在，无法导出");
                return;
            }

            var ext = Path.GetExtension(single.FilePath);
            if (string.IsNullOrWhiteSpace(ext))
            {
                ext = ".png";
            }

            var saveDialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "另存图片为",
                FileName = Path.GetFileName(single.FilePath),
                DefaultExt = ext,
                Filter = "PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg;*.jpeg)|*.jpg;*.jpeg|所有文件 (*.*)|*.*",
            };
            if (saveDialog.ShowDialog(this) != true)
            {
                return;
            }

            try
            {
                File.Copy(single.FilePath, saveDialog.FileName, overwrite: true);
                ToastRequested?.Invoke(this, "已导出 1 张图片");
            }
            catch (Exception ex)
            {
                ToastRequested?.Invoke(this, $"导出失败：{ex.Message}");
            }

            return;
        }

        var folderDialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = $"选择导出目录（共 {selected.Count} 张图片）",
        };
        if (folderDialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(folderDialog.FolderName))
        {
            return;
        }

        var exported = 0;
        var skipped = 0;
        foreach (var asset in selected)
        {
            if (!File.Exists(asset.FilePath))
            {
                skipped++;
                continue;
            }

            try
            {
                var destPath = BuildUniqueExportPath(folderDialog.FolderName, Path.GetFileName(asset.FilePath));
                File.Copy(asset.FilePath, destPath, overwrite: false);
                exported++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++;
            }
        }

        ToastRequested?.Invoke(
            this,
            skipped > 0
                ? $"已批量导出 {exported} 张图片（跳过 {skipped} 张）"
                : $"已批量导出 {exported} 张图片");
    }

    private static string BuildUniqueExportPath(string directory, string fileName)
    {
        var candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var suffix = 1;
        while (true)
        {
            var next = Path.Combine(directory, $"{stem} ({suffix++}){ext}");
            if (!File.Exists(next))
            {
                return next;
            }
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
        if (ActivePreviewItem() is { } item)
        {
            await CopyAssetAsync(item.Asset);
        }
    }

    private void PreviewOpen_Click(object sender, RoutedEventArgs e)
    {
        if (ActivePreviewItem() is { } item)
        {
            PreviewRequested?.Invoke(this, item.Asset);
        }
    }

    private void PreviewEdit_Click(object sender, RoutedEventArgs e)
    {
        if (ActivePreviewItem() is { } item)
        {
            EditRequested?.Invoke(this, item.Asset);
        }
    }

    private void PreviewPin_Click(object sender, RoutedEventArgs e)
    {
        if (ActivePreviewItem() is { } item)
        {
            PinRequested?.Invoke(this, item.Asset);
        }
    }

    private LibraryImageViewModel? ActivePreviewItem()
    {
        return AssetList.SelectedItems.OfType<LibraryImageViewModel>().LastOrDefault() ?? _previewTarget;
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
        var item = ActivePreviewItem();
        if (item is null)
        {
            _lastRenderedPreviewId = null;
            PreviewImageBackdrop.BeginAnimation(OpacityProperty, null);
            PreviewImage.BeginAnimation(OpacityProperty, null);
            PreviewImageBackdrop.Source = null;
            PreviewImageBackdrop.Opacity = 0;
            PreviewImage.Source = null;
            PreviewImage.Visibility = Visibility.Collapsed;
            PreviewEmptyText.Visibility = Visibility.Visible;
            PreviewEmptyText.Text = "点击或勾选一张图片查看大图。";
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
        SetPreviewActionsEnabled(true);

        var hasPreviousImage = PreviewImage.Source is not null && PreviewImage.Visibility == Visibility.Visible;
        if (!hasPreviousImage)
        {
            PreviewEmptyText.Text = "正在加载预览…";
            PreviewEmptyText.Visibility = Visibility.Visible;
        }

        try
        {
            var image = await _library.LoadPreviewImageAsync(item.Asset);
            if (version != _previewVersion || !IsLoaded)
            {
                return;
            }

            var changedAsset = _lastRenderedPreviewId != item.Asset.Id;
            _lastRenderedPreviewId = item.Asset.Id;

            PreviewEmptyText.Visibility = Visibility.Collapsed;
            PreviewImage.Visibility = Visibility.Visible;

            if (changedAsset && SystemParameters.ClientAreaAnimation)
            {
                if (hasPreviousImage)
                {
                    PreviewImageBackdrop.Source = PreviewImage.Source;
                    PreviewImageBackdrop.BeginAnimation(OpacityProperty, null);
                    PreviewImageBackdrop.Opacity = 1;
                }

                PreviewImage.Source = image;
                PreviewImage.BeginAnimation(OpacityProperty, null);
                PreviewImage.Opacity = 0;
                PreviewImageScale.ScaleX = 0.985;
                PreviewImageScale.ScaleY = 0.985;

                var duration = TimeSpan.FromMilliseconds(160);
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                PreviewImage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
                PreviewImageScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.985, 1, duration) { EasingFunction = ease });
                PreviewImageScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.985, 1, duration) { EasingFunction = ease });
                if (hasPreviousImage)
                {
                    PreviewImageBackdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, duration) { EasingFunction = ease });
                }
            }
            else
            {
                PreviewImageBackdrop.BeginAnimation(OpacityProperty, null);
                PreviewImageBackdrop.Opacity = 0;
                PreviewImageBackdrop.Source = null;
                PreviewImage.BeginAnimation(OpacityProperty, null);
                PreviewImage.Opacity = 1;
                PreviewImageScale.ScaleX = 1;
                PreviewImageScale.ScaleY = 1;
                PreviewImage.Source = image;
            }
        }
        catch (Exception ex)
        {
            if (version == _previewVersion)
            {
                _lastRenderedPreviewId = null;
                PreviewImageBackdrop.Source = null;
                PreviewImageBackdrop.Opacity = 0;
                PreviewImage.Source = null;
                PreviewImage.Visibility = Visibility.Collapsed;
                PreviewEmptyText.Visibility = Visibility.Visible;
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
        var total = _filteredEntries.Count;
        var selected = AssetList.SelectedItems.OfType<LibraryImageViewModel>().ToList();
        var selectedCount = selected.Count;
        var inMultiMode = selectedCount >= 1;

        // 一旦选中 >= 1 张，立即进入多选状态，所有卡片常驻显示复选框
        AssetList.Tag = inMultiMode ? "multi" : "idle";
        ExitMultiSelectButton.Visibility = inMultiMode ? Visibility.Visible : Visibility.Collapsed;

        SelectAllCheckBox.IsEnabled = total > 0;
        if (selectedCount == 0)
        {
            SelectAllCheckBox.IsThreeState = false;
            SelectAllCheckBox.IsChecked = false;
            SelectionCounterText.Text = total == 0
                ? "当前列表为空"
                : $"共 {total} 项 · 悬停卡片勾选，支持 Shift 区间连选";
        }
        else if (selectedCount >= total && total > 0)
        {
            SelectAllCheckBox.IsThreeState = false;
            SelectAllCheckBox.IsChecked = true;
            SelectionCounterText.Text = $"已全选 {selectedCount} / {total} 项";
        }
        else
        {
            SelectAllCheckBox.IsThreeState = true;
            SelectAllCheckBox.IsChecked = null;
            SelectionCounterText.Text = $"已选 {selectedCount} / {total} 项";
        }

        var mountable = selected.Count(item => !item.IsOnRope);
        var unmountable = selected.Count(item => item.IsOnRope);
        BatchSummaryText.Text = $"已选 {selectedCount} 项";
        MountSelectedButton.IsEnabled = mountable > 0;
        MountSelectedButton.Content = mountable > 0 ? $"批量挂绳 ({mountable})" : "批量挂绳";
        UnmountSelectedButton.IsEnabled = unmountable > 0;
        UnmountSelectedButton.Visibility = unmountable > 0 ? Visibility.Visible : Visibility.Collapsed;
        ExportSelectedButton.IsEnabled = selectedCount > 0;
        DeleteSelectedButton.IsEnabled = selectedCount > 0;
        DeleteSelectedButton.Content = $"移入回收站 ({selectedCount})";

        SetFloatingBatchBarVisible(inMultiMode);
    }

    private void SetFloatingBatchBarVisible(bool visible)
    {
        if (_batchBarVisible == visible)
        {
            return;
        }

        _batchBarVisible = visible;
        FloatingBatchBar.IsHitTestVisible = visible;
        if (!SystemParameters.ClientAreaAnimation)
        {
            FloatingBatchBar.Opacity = visible ? 1 : 0;
            BatchBarSlide.Y = visible ? 0 : 18;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(visible ? 165 : 130);
        var ease = new CubicEase { EasingMode = visible ? EasingMode.EaseOut : EasingMode.EaseIn };
        FloatingBatchBar.BeginAnimation(OpacityProperty, new DoubleAnimation(visible ? 1 : 0, duration) { EasingFunction = ease });
        BatchBarSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(visible ? 0 : 18, duration) { EasingFunction = ease });
    }
}
