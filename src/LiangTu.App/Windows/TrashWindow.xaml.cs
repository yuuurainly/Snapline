using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LiangTu.App.Infrastructure;
using LiangTu.App.Services;
using LiangTu.App.ViewModels;

namespace LiangTu.App.Windows;

public partial class TrashWindow : Window
{
    private readonly ImageLibraryService _library;
    private IReadOnlyList<TrashImageViewModel> _entries = [];
    private TrashImageViewModel? _hoveredEntry;
    private int _shiftAnchorIndex = -1;
    private bool _loading;
    private bool _updatingSelectionControls;
    private bool _batchBarVisible;

    public TrashWindow(ImageLibraryService library)
    {
        _library = library;
        InitializeComponent();
        Loaded += async (_, _) => await RefreshAsync();
        StateChanged += TrashWindow_StateChanged;
    }

    private async Task RefreshAsync()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        StatusText.Text = "正在读取…";
        try
        {
            var selectedIds = TrashList.SelectedItems
                .OfType<TrashImageViewModel>()
                .Select(item => item.Item.ImageId)
                .ToHashSet();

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
                    var thumbnail = await Task.Run(() => ImageCodec.Load(item.TrashPath, 260));
                    viewModels.Add(new TrashImageViewModel(item, thumbnail));
                }
                catch (Exception ex) when (ex is IOException or NotSupportedException)
                {
                    warning = "部分回收站图片不可读取";
                }
            }

            _entries = viewModels;
            TrashList.ItemsSource = viewModels;

            _updatingSelectionControls = true;
            try
            {
                TrashList.SelectedItems.Clear();
                foreach (var vm in viewModels.Where(vm => selectedIds.Contains(vm.Item.ImageId)))
                {
                    TrashList.SelectedItems.Add(vm);
                }
            }
            finally
            {
                _updatingSelectionControls = false;
            }

            CountText.Text = viewModels.Count.ToString();
            EmptyState.Visibility = viewModels.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            StatusText.Text = warning ?? string.Empty;
            UpdateSelectionState();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"无法读取：{ex.Message}";
        }
        finally
        {
            _loading = false;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.A && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            SelectAllItems();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None)
        {
            var target = _hoveredEntry ?? TrashList.SelectedItems.OfType<TrashImageViewModel>().LastOrDefault();
            if (target is not null)
            {
                e.Handled = true;
                OpenTrashQuickLook(target);
                return;
            }
        }

        if (e.Key == Key.Delete && TrashList.SelectedItems.Count > 0)
        {
            DeletePermanently_Click(sender, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (TrashList.SelectedItems.Count > 0)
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
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            e.Handled = true;
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void TrashWindow_StateChanged(object? sender, EventArgs e)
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

    private void TrashItem_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: TrashImageViewModel vm })
        {
            _hoveredEntry = vm;
        }
    }

    private void TrashItem_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: TrashImageViewModel vm } && ReferenceEquals(_hoveredEntry, vm))
        {
            _hoveredEntry = null;
        }
    }

    private void OpenTrashQuickLook(TrashImageViewModel entry)
    {
        try
        {
            if (!File.Exists(entry.Item.TrashPath))
            {
                return;
            }

            var full = ImageCodec.Load(entry.Item.TrashPath);
            var preview = new PreviewWindow(
                entry.FileName,
                $"{full.PixelWidth} × {full.PixelHeight}",
                full)
            {
                Owner = this,
                Topmost = true,
            };
            preview.ShowDialog();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"无法预览：{ex.Message}";
        }
    }

    private void SelectAllCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_entries.Count == 0)
        {
            SelectAllCheckBox.IsChecked = false;
            return;
        }

        if (TrashList.SelectedItems.Count == _entries.Count)
        {
            ClearMultiSelection();
        }
        else
        {
            SelectAllItems();
        }
    }

    private void ExitMultiSelect_Click(object sender, RoutedEventArgs e)
    {
        ClearMultiSelection();
    }

    private void SelectAllItems()
    {
        if (_entries.Count == 0)
        {
            return;
        }

        TrashList.SelectAll();
        TrashList.Focus();
        UpdateSelectionState();
    }

    private void ClearMultiSelection()
    {
        TrashList.SelectedItems.Clear();
        _shiftAnchorIndex = -1;
        UpdateSelectionState();
    }

    private void TrashList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source
            || FindAncestor<ListBoxItem>(source) is not { DataContext: TrashImageViewModel clicked } container)
        {
            return;
        }

        if (FindNamedAncestor(source, "SelectCheckPill") is not null)
        {
            return;
        }

        var clickedIndex = _entries.ToList().IndexOf(clicked);
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _shiftAnchorIndex >= 0 && clickedIndex >= 0)
        {
            SelectContinuousRange(_shiftAnchorIndex, clickedIndex);
            e.Handled = true;
            return;
        }

        // 在回收站单击卡片即直接切换勾选状态，无需按住 Ctrl，操作最直观
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 && e.ClickCount == 1)
        {
            container.IsSelected = !container.IsSelected;
            if (container.IsSelected || _shiftAnchorIndex < 0)
            {
                _shiftAnchorIndex = clickedIndex;
            }

            TrashList.Focus();
            e.Handled = true;
        }
    }

    private void CardCheck_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DependencyObject source
            || FindAncestor<ListBoxItem>(source) is not { DataContext: TrashImageViewModel clicked } listBoxItem)
        {
            return;
        }

        var clickedIndex = _entries.ToList().IndexOf(clicked);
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

        TrashList.Focus();
        e.Handled = true;
    }

    private void SelectContinuousRange(int fromIndex, int toIndex)
    {
        if (_entries.Count == 0)
        {
            return;
        }

        var start = Math.Clamp(Math.Min(fromIndex, toIndex), 0, _entries.Count - 1);
        var end = Math.Clamp(Math.Max(fromIndex, toIndex), 0, _entries.Count - 1);

        _updatingSelectionControls = true;
        try
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
            {
                TrashList.SelectedItems.Clear();
            }

            for (var i = start; i <= end; i++)
            {
                var entry = _entries[i];
                if (!TrashList.SelectedItems.Contains(entry))
                {
                    TrashList.SelectedItems.Add(entry);
                }
            }
        }
        finally
        {
            _updatingSelectionControls = false;
        }

        TrashList.Focus();
        UpdateSelectionState();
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

    private void TrashList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingSelectionControls)
        {
            return;
        }

        if (e.AddedItems.OfType<TrashImageViewModel>().LastOrDefault() is { } latestAdded)
        {
            _shiftAnchorIndex = _entries.ToList().IndexOf(latestAdded);
        }

        UpdateSelectionState();
    }

    private void UpdateSelectionState()
    {
        var total = _entries.Count;
        var selectedCount = TrashList.SelectedItems.Count;
        var inMultiMode = selectedCount >= 1;

        TrashList.Tag = inMultiMode ? "multi" : "idle";
        ExitMultiSelectButton.Visibility = inMultiMode ? Visibility.Visible : Visibility.Collapsed;

        SelectAllCheckBox.IsEnabled = total > 0;
        if (selectedCount == 0)
        {
            SelectAllCheckBox.IsThreeState = false;
            SelectAllCheckBox.IsChecked = false;
            SelectionCounterText.Text = total == 0
                ? "回收站为空"
                : $"共 {total} 项 · 点击卡片勾选，支持 Shift 区间连选";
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

        BatchSummaryText.Text = $"已选 {selectedCount} 项";
        RestoreButton.IsEnabled = selectedCount > 0;
        RestoreButton.Content = $"批量还原 ({selectedCount})";
        DeletePermanentlyButton.IsEnabled = selectedCount > 0;
        DeletePermanentlyButton.Content = $"彻底删除 ({selectedCount})";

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
            // 严格还原至图片库（待挂状态），不自动挤占晾衣绳，确保图片库与回收站状态隔离清晰
            var restored = await _library.RestoreAssetsAsync(ids, unmountedToLibraryOnly: true);
            if (!IsLoaded)
            {
                return;
            }

            TrashList.SelectedItems.Clear();
            await RefreshAsync();
            StatusText.Text = $"已还原 {restored} 张图片至图片库";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"还原失败：{ex.Message}";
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
            $"彻底删除选中的 {selected.Count} 张图片？文件将被永久清除且不可恢复。",
            "确认彻底删除",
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

            TrashList.SelectedItems.Clear();
            await RefreshAsync();
            StatusText.Text = $"已彻底删除 {deleted} 张图片";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"彻底删除失败：{ex.Message}";
        }
    }
}
