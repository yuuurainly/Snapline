# 晾图 V2 模块迁移矩阵

日期：2026-10-31

阶段：第二阶段，架构保留与技术融合。

策略：

- A：保留晾图实现。
- B：只借鉴 PicRope 的视觉或交互设计。
- C：适配后融合。
- D：证明现有实现有明显问题后重写。
- E：暂缓到后续版本。

## 1. 总表

| 模块 | 晾图位置 | PicRope 位置 | 策略 | 第二阶段结论 |
| --- | --- | --- | --- | --- |
| 启动与生命周期 | `App.xaml.cs` | `App.cs` | A | 保留组合根，补迁移备份和协调器 |
| 快捷键 | `HotkeyService.cs` | `WindowsEvents` | C | 抽出可测试手势值对象 |
| 截图捕获 | `ScreenCaptureService`、两个截图窗口 | `CaptureWindow.cs` | A | 保留现有截图链路 |
| 图片导入与元数据 | `ImageLibraryService`、`ImageRepository` | `Core.cs`、`CapturePipeline.cs` | A | 保留 SQLite 与哈希去重 |
| 剪贴板监听 | `ClipboardMonitor`、`ClipboardService` | `CapturePipeline.cs` | C | 融合序列号和串行采集 |
| 晾衣绳布局 | `RopeWindow.xaml`、`RopeRail` | `ShelfWindow.cs` | B | 保留透明窗口和玻璃相框 |
| 动画状态 | `RopeWindow.xaml.cs` 局部关键帧 | `SpringMotion`、`ShelfWindow` | C | 后续阶段引入共享弹簧 |
| 图片篮子 | `LibraryWindow` | `BasketWindow.cs` | C | 待挂/全部、预览和批处理已实施，虚拟化后续 |
| 图片编辑 | `EditorWindow` | `ImageEditorWindow` + Filerobot | A + E | 保留轻量编辑，高级编辑待确认 |
| 编辑同步 | `ImageLibraryService.SaveEditedImageAsync` | `RefreshEditedImage` | A | 保留原位保存和恢复日志 |
| 桌面贴图 | `PinManager`、`PinWindow` | `PinnedImageWindow` | A | 保留 SQLite 贴图实例 |
| 托盘与设置 | `TrayService`、`SettingsWindow` | `TrayPanel`、`AppearanceWindow` | A | 保留集中设置页 |
| 主题 | `LiangTuTheme.xaml` | `LineTheme` + 位图皮肤 | E | 后续主题阶段 |
| 更新和发布 | 发布脚本 | `AppUpdates.cs`、packaging | E | 后续发布阶段 |

## 2. 启动与生命周期

### 晾图实现

- 组合根：`src/LiangTu.App/App.xaml.cs`
- 启动：单实例事件、目录、设置、数据库、图片服务、剪贴板、快捷键、托盘、晾衣绳、贴图恢复。
- 退出：卸载快捷键、剪贴板监听、托盘、单实例事件。

### PicRope 对应

- `src/App.cs` 的 `DesktopController`。
- 创建托盘、采集、晾衣绳、编辑器和更新服务。
- `Dispose` 统一关闭窗口和事件。

### 依赖与调用关系

```text
App
  -> AppPaths
  -> DatabaseMigrationBackupService
  -> SettingsService
  -> ImageRepository
  -> ImageLibraryService
  -> ClipboardCaptureCoordinator
  -> ClipboardMonitor
  -> HotkeyService
  -> RopeWindow
  -> PinManager
  -> TrayService
```

### 输入、输出和副作用

- 输入：命令行启动、单实例信号、用户设置、数据库。
- 输出：窗口、托盘、持久化服务和日志。
- 副作用：创建目录、迁移数据库、注册系统资源。
- 生命周期：直到用户选择退出或初始化失败。

### 决策

策略 A。

本轮已修改：

- 数据库迁移前创建备份。
- 剪贴板采集协调器进入组合根。
- 退出时释放采集协调器。

风险：

- 组合根仍较长。
- 后续新增主题和更新服务时可能继续膨胀。

回滚：

- 删除新增协调器接线，恢复直接剪贴板事件。
- 数据库迁移保留独立备份，不依赖代码回滚。

验收：

- 首次启动创建 schema v3。
- 旧 schema 启动前生成备份。
- 正常退出不残留监听器和注册快捷键。
- 数据库版本高于应用时拒绝启动。

## 3. 快捷键

### 晾图实现

- `src/LiangTu.App/Infrastructure/HotkeyService.cs`
- `src/LiangTu.App/Infrastructure/HotkeyGesture.cs`
- 注册、注销、重复检查、冲突提示由 `RopeWindow` 和 `SettingsWindow` 调用。

### PicRope 对应

- `src/WindowsNative.cs` 的 `WindowsEvents`。
- 固定显示快捷键和可配置区域截图快捷键。

### 依赖与调用关系

```text
SettingsWindow
  -> HotkeyService.Validate
RopeWindow.SourceInitialized
  -> HotkeyService.Attach
  -> HotkeyService.Register
HwndSource
  -> HotkeyService.ProcessWindowMessage
```

### 输入、输出和副作用

- 输入：快捷键字符串和窗口句柄。
- 输出：注册失败列表、按键事件。
- 副作用：调用 `RegisterHotKey` / `UnregisterHotKey`。
- 生命周期：窗口句柄创建后注册，窗口关闭或应用退出时注销。

### 决策

策略 C。

本轮已修改：

- 新增 `HotkeyGesture` 值对象。
- 快捷键解析和规范化可单元测试。
- `HotkeyService` 继续负责系统注册和消息处理。

风险：

- 解析支持 WPF `Key` 名称，不支持所有等效物理键别名。
- 系统占用导致注册失败仍需用户处理。

回滚：

- 恢复 `HotkeyService` 内部私有解析。
- 不涉及持久数据变化。

验收：

- `Alt+S`、`F1`、`F3` 正常。
- 大小写和 `Ctrl`/`Control` 视为等价。
- 重复组合拒绝保存。
- 注册失败保留旧绑定并提示。

## 4. 截图捕获与图像导入

### 晾图实现

- 捕获：`ScreenCaptureService`、`ScreenGeometry`。
- 区域：`RegionCaptureWindow`。
- 窗口：`WindowCaptureWindow`。
- 导入：`ImageLibraryService.ImportBitmapAsync` / `ImportFileAsync`。

### PicRope 对应

- `src/CaptureWindow.cs` 区域框选与标注。
- `src/CapturePipeline.cs` 文件监听和导入。

### 依赖与调用关系

```text
HotkeyService
  -> App.CaptureRegionAsync / CaptureWindowAsync
  -> ScreenCaptureService
  -> RegionCaptureWindow / WindowCaptureWindow
  -> ImageLibraryService.ImportBitmapAsync
  -> ImageCodec
  -> ImageRepository
```

### 输入、输出和副作用

- 输入：屏幕像素、用户选区、窗口句柄。
- 输出：`BitmapSource`、PNG 文件、图片实体。
- 副作用：隐藏/恢复晾衣绳、写图片文件和数据库。
- 生命周期：截图覆盖窗口到 `ShowDialog` 完成。

### 决策

策略 A。

保留理由：

- Per-Monitor DPI、窗口边框和失败回退已有真实桌面证据。
- 导入统一经过图片服务，不能绕过哈希和校验。

风险：

- 单次截图只覆盖一个显示器。
- 受保护内容可能无法捕获。

回滚：

- 本阶段不修改截图链路。

验收：

- 区域和窗口截图仍能进入统一图片资源。
- 截图失败不写数据库。
- 取消不产生文件。

## 5. 图片资源与元数据

### 晾图实现

- `src/LiangTu.App/Data/ImageRepository.cs`
- `src/LiangTu.App/Services/ImageLibraryService.cs`
- `src/LiangTu.Core/ImageAsset.cs`
- `src/LiangTu.Core/TrashItem.cs`

### PicRope 对应

- `src/Core.cs` 的 `SavedState`、`Gallery`、`ImageContent`。
- JSON 路径列表、文件指纹、收集列表。

### 依赖与调用关系

```text
Windows / Editor / Library / Rope
  -> ImageLibraryService
  -> ImageRepository
  -> SQLite

ImageLibraryService
  -> ImageCodec
  -> file system
  -> ThumbnailService
```

### 输入、输出和副作用

- 输入：图片、文件路径、来源类型。
- 输出：`ImageAsset`、`RopeItem`、`TrashItem`。
- 副作用：写文件、写数据库、更新事件。
- 生命周期：图片记录长期存在；贴图和绳子关系独立变化。

### 决策

策略 A，结合 B 的数据安全思想。

本轮已修改：

- schema v3。
- `is_managed` 区分程序管理副本。
- `trash_items` 和 `schema_migrations`。
- 旧数据默认 `is_managed = 1`。
- 内容哈希改为分块处理。
- 删除先复制到回收站，验证哈希和数据库事务后再移除原位置文件。
- 回收站资源可恢复，同内容重新导入会恢复原图片 ID。

风险：

- 回收站窗口已接入托盘和图片库，但桌面交互仍需实机验收。
- 跨卷文件复制仍可能耗时。
- 启动时会清理超过 30 天的回收站记录。

回滚：

- 代码回滚到 schema v2 前，必须恢复升级前数据库备份。
- 图片文件未在迁移中重命名或移动，原始文件仍可读。

验收：

- v1 -> v3 保留资源、绳子和贴图。
- v2 -> v3 增加 `is_managed` 和回收站表。
- 删除后原路径不可见，但回收站副本可读。
- 恢复后同图片 ID 回到馆藏。
- 永久删除只对回收站资源执行。
- 写文件失败不更新数据库。

## 6. 剪贴板采集

### 晾图实现

- `ClipboardMonitor`：系统格式监听。
- `ClipboardService`：读取、自身复制标记、序列号。
- `ClipboardCaptureCoordinator`：延迟、串行化、去重、导入。

### PicRope 对应

- `CapturePipeline.ClipboardChanged`。
- 剪贴板序列号、延迟读取、`PicRope.OwnClipboard` 标记。

### 依赖与调用关系

```text
HwndSource WM_CLIPBOARDUPDATE
  -> ClipboardMonitor
  -> RopeWindow event
  -> ClipboardCaptureCoordinator
  -> ClipboardService
  -> ImageLibraryService
```

### 输入、输出和副作用

- 输入：剪贴板序列号、图片数据、自身复制格式。
- 输出：导入成功或忽略。
- 副作用：读取系统剪贴板、写图片文件、写数据库。
- 生命周期：窗口创建后监听，应用退出时解除。

### 决策

策略 C。

本轮已修改：

- 监听失败明确抛出 Win32 错误。
- 采集按序列号处理。
- 高频事件串行化。
- 自身复制使用持久格式标记，不依赖短暂时间窗口。
- 读取前后检查序列号，剪贴板变化时丢弃过期结果。

风险：

- 仅采集纯图片，文本采集尚未实现。
- 某些第三方自绘剪贴板格式可能仍无法读取。

回滚：

- 恢复 `RopeWindow` 直接读取剪贴板。
- 序列号监听不影响已有图片文件。

验收：

- 同一剪贴板内容只导入一次。
- 应用复制图片不触发回采。
- 连续切换剪贴板内容时只处理最终稳定内容。
- 剪贴板被占用时不崩溃。
- 退出后不再触发采集。

## 7. 透明窗口与坐标体系

### 晾图实现

- 内容层：`RopeWindow`，透明、`Topmost`、`ShowActivated=false`。
- 热区：`HotZoneWindow`，始终贴顶、`WS_EX_NOACTIVATE`。
- 物理像素：`PixelRect`、`MonitorGeometry`。
- 动画坐标：窗口 `Top` 与卡片 `RenderTransform`。

### PicRope 对应

- `ShelfWindow` 全屏透明覆盖。
- `WindowsNative.MonitorScale`。
- 动画层和内容层在同一窗口。

### 坐标空间

| 空间 | 单位 | 来源 | 用途 |
| --- | --- | --- | --- |
| 屏幕物理像素 | px | Win32 Monitor/Window Rect | 截图、窗口命中、DWM |
| WPF 设备无关单位 | DIP | WPF `Left`、`Top`、`ActualWidth` | 窗口布局和动画 |
| 窗口本地坐标 | DIP | `Mouse.GetPosition(RopeContent)` | 拖动和排序 |
| 卡片布局坐标 | DIP | `RopeImageViewModel.FrameWidth` | 卡片尺寸和夹子锚点 |
| 动画变换坐标 | DIP | `TranslateTransform` / 窗口 Top | 落绳、回弹 |

### 决策

策略 B，本阶段只固定边界，不重写窗口。

保留：

- 物理像素统一由 `ScreenGeometry` 和 `NativeMethods` 提供。
- WPF 布局统一使用 DIP。
- 夹子、卡片和命中区域必须使用同一 `FrameWidth` / `FrameHeight`。

待后续：

- 多显示器固定选择。
- 标题按钮避让。
- 全屏应用隐藏。

风险：

- 混合 DPI 下窗口 `Left/Top` 与物理矩形转换仍需实机确认。
- 当前主屏布局和副屏坐标为不同策略，不能直接复用。

回滚：

- 本阶段不改窗口几何算法。

验收：

- 100% 到 200% DPI 卡片不被裁切。
- 点击夹子、图片和删除按钮命中正确。
- 拖出窗口时屏幕坐标转换正确。
- 显示设置变化后窗口重新定位。

## 8. 晾衣绳、卡片与动画

### 晾图实现

- `RopeWindow`：窗口坐标关键帧、卡片落绳、悬停暂停、拖动排序。
- `RopeRail`：固定下垂绳弧。
- `RopeImageViewModel`：宽高比和相框尺寸。

### PicRope 对应

- `ShelfWindow`：弹簧展开、绳弧、卡片摆动、横向滚动。
- `SpringMotion`：帧率无关。
- `ShotFlight`：飞行窗口。

### 决策

策略 B、C。

第二阶段保留：

- 真实窗口坐标垂落。
- 减少动态效果。
- 现有手势和排序。

后续融合：

- 共享弹簧运动。
- 滚轮浏览。
- 悬停预览。
- 篮子反馈。

风险：

- 动画中间态与命中区域错位。
- 连续展开/收起导致版本竞争。
- 高频渲染回调增加 CPU。

回滚：

- 保留现有关键帧动画。
- 新运动模块可独立关闭。

验收：

- 快速连续操作不卡在中间位置。
- 卡片视觉位置与鼠标命中一致。
- 关闭动画后所有操作仍可用。

## 9. 图片篮子与批量管理

### 晾图实现

- `LibraryWindow`：全部图片、扩展多选、复制、预览、编辑、贴图、重挂、批量删除。
- `ImageRepository`：排序和关系。

### PicRope 对应

- `BasketWindow`：待挂/全部、缩略图、预览、批量挂绳、批量删除。

### 决策

策略 C，第三阶段已实施主要工作流。

本阶段建立：

- 可恢复删除后端。
- 批量数据库事务接口。
- 图片所有权。
- 回收站对象和恢复接口。

已实施：

- 待挂/全部。
- 右侧预览。
- 批量挂绳/取下。
- 回收站窗口。

后续：

- 虚拟化列表。

风险：

- 当前库仍使用 `WrapPanel`，大数据量会变慢。
- 回收站窗口、待挂/全部和批处理已接入；虚拟化仍属于后续性能阶段。

回滚：

- 保留现有图片库窗口。
- 恢复永久删除前必须确认没有回收站数据需要保留。

验收：

- 批量操作是单事务。
- 选择状态与筛选一致。
- 500 张图片滚动可用。
- 恢复和永久删除区分清楚。

## 10. 图片编辑器与结果同步

### 晾图实现

- `EditorWindow`：画笔、箭头、矩形、文字、马赛克、撤销/重做。
- `ImageLibraryService.SaveEditedImageAsync`：临时文件、验证、原子替换、恢复日志。
- `PinManager`：编辑后刷新贴图。

### PicRope 对应

- `ImageEditorWindow`：WebView2 + Filerobot。
- `ImageEditFiles.Save`：临时文件替换。

### 数据流

```text
ImageAsset
  -> LoadFullImageAsync
  -> EditorWindow
  -> PNG bytes
  -> SaveEditedImageAsync
  -> verify temp file
  -> File.Replace
  -> update SQLite
  -> AssetUpdated
  -> Library / Rope / Pin refresh
```

### 决策

- 轻量标注器：A。
- Filerobot：E，等待确认。

本轮修正：

- 文件替换成功后数据库失败时保留恢复日志。
- 文件替换失败时清理无效恢复日志。
- 无效编辑结果不改变原图和哈希。

风险：

- 编辑器缺少裁剪和调色。
- 磁盘满、杀毒扫描和网络盘替换仍需专项测试。

回滚：

- 保留原图与临时文件协议。
- 不修改编辑输出格式。

验收：

- 保存成功后同 ID 刷新所有视图。
- 保存失败原图字节不变。
- 编辑期间取消不写文件。
- 贴图在保存后刷新。

## 11. 置顶贴图

### 晾图实现

- `PinManager`：创建、恢复、持久化、删除、编辑同步。
- `PinWindow`：拖动、透明度、置顶、挂回。
- `PinInstanceState`：SQLite 贴图实例。

### PicRope 对应

- `PinnedImageWindow`：图钉、落下、缩放、挂回。

### 决策

策略 A。

保留：

- 同一图片可被绳子、图片库和贴图共同引用。
- 贴图关闭只删除实例，不删除图片。
- 图片移入回收站时关闭关联贴图。

后续：

- 独立缩放比例。
- 显示器断开后的工作区恢复。

风险：

- 当前尺寸已保存，但没有独立 `scale`。

回滚：

- 不修改贴图表。

验收：

- 删除图片时关联贴图关闭。
- 移回收站时贴图关闭。
- 恢复图片后不自动重开旧贴图，避免意外。

## 12. 托盘、设置和主题

### 晾图实现

- `TrayService`
- `SettingsWindow`
- `SettingsService`
- `LiangTuTheme.xaml`

### PicRope 对应

- `TrayPanel`
- `AppearanceWindow`
- `LineTheme`

### 决策

- 托盘和设置：A。
- 主题：E。

本轮修正：

- 损坏设置文件改名为 `settings.corrupt-时间.json` 后再回退默认设置。

风险：

- 主题仍是单套。
- 新增设置项需要迁移和 UI。

回滚：

- 保留旧 `settings.json` 可读格式。

验收：

- 损坏 JSON 不静默覆盖。
- 正常设置保持原子替换。
- 主题后续切换不重建图片资源。

## 13. 更新、安装和发布

### 晾图实现

- `scripts/publish-win-x64.ps1`
- 单文件 self-contained EXE
- ZIP 和 SHA-256

### PicRope 对应

- `AppUpdates.cs`
- `packaging/install.ps1`
- `packaging/update.ps1`
- `packaging/uninstall.ps1`

### 决策

策略 E，后续发布阶段。

必须满足：

- 程序包校验。
- 只读用户数据。
- 数据库备份。
- 安装失败回滚。
- 签名。

风险：

- 现在没有安装器和自动更新。
- 不能把 PicRope 的 PowerShell 安装器直接复用到晾图目录结构。

回滚：

- 继续使用 ZIP 手动交付。

验收：

- 干净机器安装。
- 升级保留数据。
- 失败恢复旧版程序和数据库。

## 14. 第二阶段代码落点

本轮新增或修改：

- `src/LiangTu.Core/ImageAsset.cs`
- `src/LiangTu.Core/TrashItem.cs`
- `src/LiangTu.App/Infrastructure/AppPaths.cs`
- `src/LiangTu.App/Infrastructure/DatabaseMigrationBackupService.cs`
- `src/LiangTu.App/Infrastructure/ImageCodec.cs`
- `src/LiangTu.App/Infrastructure/SettingsService.cs`
- `src/LiangTu.App/Infrastructure/ClipboardMonitor.cs`
- `src/LiangTu.App/Infrastructure/ClipboardService.cs`
- `src/LiangTu.App/Infrastructure/HotkeyGesture.cs`
- `src/LiangTu.App/Infrastructure/HotkeyService.cs`
- `src/LiangTu.App/Data/ImageRepository.cs`
- `src/LiangTu.App/Data/AssetRestore.cs`
- `src/LiangTu.App/Services/ImageLibraryService.cs`
- `src/LiangTu.App/Services/ClipboardCaptureCoordinator.cs`
- `src/LiangTu.App/Services/PinManager.cs`
- `src/LiangTu.App/Windows/RopeWindow.xaml.cs`
- `src/LiangTu.App/Windows/LibraryWindow.xaml.cs`
- `src/LiangTu.App/Windows/TrashWindow.xaml`
- `src/LiangTu.App/Windows/TrashWindow.xaml.cs`
- `tests/LiangTu.App.Tests`

## 15. 第二阶段退出条件

- Release 构建 0 警告、0 错误。
- v1 和 v2 数据库样本都能迁移到 v3。
- 迁移前备份可用。
- 删除、恢复、永久删除行为明确。
- 编辑失败不破坏原图。
- 剪贴板监听可释放，高频事件不重复导入。
- 快捷键解析和冲突检查有自动化测试。
- 未确认的高级编辑器、主题和发布方案仍保持暂缓。
