# UI 改版阶段 4：右键快捷面板与删除撤销

## 1. 目标

把卡片右键从「直接打开标注」改成快捷操作面板，并让「移入回收站」变成可撤销操作，
减少误删与误触成本。

## 2. 右键快捷面板

- 触发：卡片上 `MouseRightButtonUp`；面板是 `RopeWindow` 内的 `Popup`
  （`Placement="Relative"`，相对 `RopeContent` 定位到指针处，超出边界时向左/向上收）。
- 菜单项（自上而下）：
  | 项 | 行为 |
  | --- | --- |
  | 复制图片 | `CopyItem`：加载原图写入剪贴板 |
  | 打开文件 | 用系统默认程序打开 `FilePath` |
  | 标注 | 触发 `EditRequested`，打开编辑器 |
  | 贴到桌面 | 触发 `PinRequested`，由 `PinManager` 生成贴图窗口 |
  | 移入回收站 | 乐观移除 + 可撤销删除（见下） |
- 面板打开时 `PauseAutoHide()`，关闭后 `ResumeAutoHide()`；
  `StaysOpen="False"`，点击其他位置自动收起。

## 3. 可撤销删除

- 点击删除只做「乐观移除」：从 `_visibleRopeItems` / `_allRopeViewModels` 按图片 Id 移除，
  立即重排卡片，**不立刻写库**。
- 同时弹出带「撤销」按钮的 toast（5 s），并启动 4.6 s 提交定时器。
- 撤销：在窗口期内点击「撤销」→ 取消定时器 → `RefreshAsync()` 重新从库里取回卡片，
  toast 显示「已恢复」。
- 超时：定时器触发 `DeleteAssetsAsync`，真正移入回收站并提示「已移入回收站」。
- 状态由 `UndoDeleteService` 统一维护（`Begin` / `TryUndo` / `TakePending`），
  同一时间只允许一个待撤销项；新的删除会先提交上一个。
- toast 的「撤销」按钮通过 `ToastService.Show(message, actionText, action)` 传入，
  `ToastWindow` 在有动作时延长到 5 s 并显示按钮。

## 4. 实现位置

- `src/LiangTu.App/Windows/RopeWindow.xaml`：`CardActionButtonStyle`、`CardActionsPopup`、
  卡片 `MouseRightButtonUp`。
- `src/LiangTu.App/Windows/RopeWindow.xaml.cs`：`ShowCardActions`、`CardAction_Click`、
  `OpenOriginalFile`、`RequestDelete`、`UndoDelete`、`CommitPendingDeleteAsync`、
  `DeleteCommitTimer_Tick`；新增 `PinRequested` 与 `UndoToastRequested` 事件。
- `src/LiangTu.App/Services/UndoDeleteService.cs`（新增，含 4 个单元测试）。
- `src/LiangTu.App/Windows/ToastWindow.xaml(.cs)`、`Services/ToastService.cs`：动作按钮支持。
- `src/LiangTu.App/App.xaml.cs`：接线 `UndoToastRequested` → `ToastService.Show(..., "撤销", undo)`
  与 `PinRequested` → `PinManager.PinAssetAsync`。

## 5. 验证

- 单图/多图右键 → 面板出现在指针处，五个动作可用（截图 `artifacts/stage4/popup-zoom.png`）。
- 删除 → 卡片立即消失、右下角出现「已移入回收站 · 撤销」
  （`artifacts/stage4b/after-delete.png`）。
- 撤销 → 卡片恢复、toast 变「已恢复」（`artifacts/stage4d/undo.png`）。
- 超时 → 图片进入回收站，`trash_items` 增加、绳线不再显示。
- 单元测试：`UndoDeleteServiceTests` 4 项覆盖 begin/undo/不匹配/重复 begin。

## 6. 已知边界

- 同一时间只保留一个待撤销删除；连续删除第二张会先提交第一张。
- 撤销只恢复「尚未提交」的删除；已进入回收站的图片请在垃圾桶里恢复。
- 面板定位以 `--ui-test` 与 100% DPI 验证，混合 DPI 下仍以 DIP 计算，待后续验收补测。
