# 晾图 V2 架构建议

日期：2026-10-31

状态：第二阶段核心数据安全与生命周期、第三阶段透明视觉和图片篮子已实施；多主题、高级编辑器、安装更新仍待后续确认。

## 1. 不可改变的边界

V2 保留：

- 产品名“晾图”和现有图标方向。
- .NET 10、WPF、Win32、SQLite。
- `LiangTu.App` 与 `LiangTu.Core` 边界。
- 图片资源、晾衣绳条目和贴图实例分离。
- 统一导入、内容哈希去重和校验后落盘。
- 编辑临时文件、验证、原子替换和恢复日志。
- 透明内容窗口与独立顶部热区。
- Copy-only 外部拖拽。

不采用：

- 用 PicRope `state.json` 替换 SQLite。
- 整体复制 PicRope 代码和资源。
- 把贴图持久化降级为临时窗口。
- 未经确认全局替换现有编辑器。

## 2. 目标结构

继续使用两个生产项目，不新增形式化分层程序集。

```text
src/
  LiangTu.App/
    Windows/               WPF 窗口与透明层
    Controls/              图片裁切、绳子、木夹等绘制控件
    Motion/                弹簧和动画策略
    Services/
      ImageLibraryService  图片领域应用服务
      LibraryQueryService  待挂/全部、分页与预览查询
      TextClipService      文字收藏
      PinManager           贴图窗口生命周期
      ThemeService         主题切换
      DisplayService       显示器选择与避让
      UpdateService        发布检查、下载、校验
    Data/                  SQLite 仓库和迁移
    Infrastructure/        Win32、文件、剪贴板、设置
    Themes/                主题资源和令牌
  LiangTu.Core/
    Motion/                可测试的弹簧数学
    Gestures/              长按、双击和拖动决策
    Library/               批量操作规则和查询模型
    Recovery/              编辑与升级恢复协议
```

新增模块的前提是减少真实复杂度或显著提高可测试性。窗口不直接访问 SQLite。

## 3. 数据模型 v3 草案

保留现有三表，不重建历史表。

### 3.1 `image_assets`

新增：

- `managed_path` 或 `ownership`：区分程序管理文件与外部引用。
- `source_path`：可选，记录导入前来源，便于故障诊断。
- `deleted_at`：软删除时间，空值表示有效。
- `original_hash`：可选，便于追踪编辑历史，不作去重唯一键。

当前所有导入都会复制到晾图目录，因此 `ownership` 第一版可统一标记为 `ManagedCopy`，但保留字段为未来外部引用模式留空间。

### 3.2 `rope_items`

保留：

- `image_id` 唯一
- `sort_position`
- `added_at`

新增可选：

- `detached_at`：从绳子取下但仍在篮子时的时间。

当前删除 `rope_items` 记录即表示放进篮子，逻辑足够。是否增加历史字段取决于是否要做操作历史。

### 3.3 `pin_instances`

新增：

- `scale`：贴图缩放比例。
- `rotation`：可选，若未来支持旋转。

位置和尺寸仍持久化。透明度与置顶状态不变。

### 3.4 `text_clips`

新增：

- `id TEXT PRIMARY KEY`
- `content TEXT NOT NULL`
- `content_hash TEXT NOT NULL`
- `created_at INTEGER NOT NULL`
- `deleted_at INTEGER NULL`

哈希使用 UTF-8 原始文本，不先 Trim，以保留缩进和换行。展示时为全文安全显示。

### 3.5 `trash_items`

删除使用独立记录，而不是直接把 `deleted_at` 混入所有查询：

- `id`
- `asset_id` 或 `text_id`
- `trash_path`
- `original_path`
- `deleted_at`
- `expires_at`

文件移动到应用垃圾箱或 Windows 回收站。数据库记录保持可恢复关系。

### 3.6 `schema_migrations`

新增迁移审计表：

- `version`
- `applied_at`
- `backup_path`
- `source_user_version`
- `result`

`PRAGMA user_version` 继续作为快速版本号。

## 4. 升级和备份协议

V2 首次启动、且检测到旧 schema 时：

1. 检查磁盘空间。
2. 使用 SQLite 在线备份 API 生成 `liangtu.db.bak-v2-时间`。
3. 生成设置和恢复日志副本。
4. 读取 `PRAGMA integrity_check`。
5. 在事务中执行迁移。
6. 验证 schema、关键行数和外键。
7. 再执行一次完整性检查。
8. 成功后写入迁移审计记录。
9. 失败时关闭应用，不自动删除备份。

不得在用户真实数据目录直接跑 UI 验收。使用 `LIANGTU_DATA_DIR` 指向隔离目录。

## 5. 图片查询与图片篮子

新增查询模型：

```text
LibraryEntry
  Asset
  Thumbnail
  IsOnRope
  SortPosition
  PinCount
  CreatedAt
  ModifiedAt
```

支持：

- `GetLibraryPageAsync(offset, limit, filter, search)`
- `GetPendingCountAsync()`
- `MountManyAsync(IReadOnlyList<Guid>)`
- `UnmountManyAsync(IReadOnlyList<Guid>)`
- `MoveManyToTrashAsync(IReadOnlyList<Guid>)`
- `RestoreManyAsync(IReadOnlyList<Guid>)`

批量数据库操作必须在单一事务中执行。文件移动失败要回滚数据库或写入可恢复补偿记录。

UI 使用虚拟化布局：

- `VirtualizingStackPanel` 或自定义虚拟化面板。
- 只加载可视区附近缩略图。
- 预览图单独限流。
- 批量挂绳后一次性刷新晾衣绳。

## 6. 删除与可恢复性

推荐用户删除语义：

- 程序管理的图片副本：移动到应用垃圾箱，保留数据库记录和原路径映射。
- 外部引用文件：只移除晾图记录，不删除外部原文件。
- 文字：移动到文字垃圾箱或软删除。
- 永久删除：仅在垃圾箱中由用户明确触发。

若采用 Windows 回收站：

- 使用 `SHFileOperation` 或 `IFileOperation`。
- 记录回收站操作结果。
- 对批量操作提供逐项结果。

若采用应用垃圾箱：

- 文件移动到 `%LOCALAPPDATA%\LiangTu\trash`。
- 默认保留 30 天。
- 清理前验证路径和重解析点。

## 7. 运动系统

新增 `SpringMotion`：

- 参数：响应、阻尼、初始值。
- `Step(seconds)` 使用解析解。
- 目标变化不清空速度。
- 误差足够小时吸附。
- 单元测试覆盖 30 FPS、58 FPS、改向和长时间稳定性。

新增 `RopeMotionController`：

- 管理顶栏显示状态。
- 管理绳弧下垂量。
- 管理横向滚动目标与速度。
- 管理篮子/信封反馈。
- 统一订阅和释放 `CompositionTarget.Rendering`。

运动状态与业务状态分离：

- SQLite 不保存动画中间值。
- 动画不阻塞导入、编辑和排序。
- 关闭动画时业务行为完全一致。

## 8. 手势

推荐状态机输入：

- 鼠标按下位置。
- 移动距离。
- 按下持续时间。
- 释放位置。
- 是否在可点击子控件上。
- 修饰键。

输出：

- Click
- DoubleClick
- DragCopy
- DragSort
- DetachToPin
- OpenEditor
- Ignore

默认证候选定：

- 单击复制。
- 双击打开。
- 右键菜单。
- 长按后拖动取下贴图。
- 木夹点击直接取下。

这是保留晾图差异化的候选方案。若产品要求长按直接编辑，则需把取下收敛到木夹和右键菜单。

## 9. 设置扩展

新增字段：

- `ThemeId`
- `DisplayDevice`
- `HoverPreviewEnabled`
- `AutoCollapseMode`：`LongResident` 或 `QuickLeave`
- `QuickLeaveMilliseconds`
- `CollectTextClipboard`
- `AdvancedEditorEnabled`
- `TrashRetentionDays`
- `UpdateChannel`

设置加载：

- 备份损坏文件为 `settings.corrupt-时间.json`。
- 只回退新字段默认值，尽量保留可读取的旧字段。
- 使用临时文件和原子替换保存。

## 10. 主题系统

`ThemeService` 切换资源字典：

- `LiangTuTheme.Base.xaml`
- `LiangTuTheme.Glass.xaml`
- `LiangTuTheme.Linen.xaml`
- `LiangTuTheme.Porcelain.xaml`
- `LiangTuTheme.Pastel.xaml`
- `LiangTuTheme.Graphite.xaml`

窗口只绑定语义令牌，例如：

- `RopeBrush`
- `ClipBrush`
- `GlassFrameFillBrush`
- `CardShadow`
- `AttachmentMaterialBrush`

不得在主题切换时重建数据库、重新导入图片或改变图片 ID。

## 11. 显示器和避让

`DisplayService`：

- 枚举显示器。
- 保存 DeviceName。
- 原屏断开时回退主屏。
- 重连后恢复。
- 提供工作区和 DPI。

顶部检测：

- 平时低频轮询或事件驱动。
- 鼠标进入顶部区域后提高采样。
- 全屏窗口时隐藏。
- 鼠标靠近窗口右上角控制按钮时临时穿透或收起。

必须验证：

- 不抢占前台焦点。
- 透明区域仍可点击穿透。
- 按钮区域实际点击到目标窗口。

## 12. 高级编辑器

若确认采用 Filerobot：

- 固定版本 `4.9.1`。
- WebView2 固定 `1.0.4258.31`。
- 资源随安装包分发，不从网络加载。
- CSP 禁止外部连接。
- 自定义 WebView2 资源映射。
- 只接受 PNG Base64 结果并重新解码验证。
- 保存仍调用 `SaveEditedImageAsync`。
- 高级编辑器失败时回退轻量 WPF 标注器。
- 增加第三方通知和版本锁定测试。

不得让 Filerobot 直接写用户文件路径。文件写入只由应用服务执行。

## 13. 发布和更新

建议目标：

- 用户级安装，不要求管理员权限。
- 安装到 `%LOCALAPPDATA%\Programs\LiangTu`。
- 数据继续保存在 `%LOCALAPPDATA%\LiangTu`，卸载默认保留用户数据。
- 安装器和应用内更新共同验证包大小、SHA-256 和版本。
- 更新前备份旧程序。
- 替换失败恢复旧程序。
- 数据库迁移前单独备份。
- 退出程序前检查未保存编辑。

更新包安全要求：

- 只接受 HTTPS。
- 固定 GitHub 仓库和 release asset 命名。
- 拒绝草稿和预发布版，除非用户选择测试通道。
- ZIP 路径规范化，拒绝目录穿越。
- 拒绝覆盖 `data`、设置、数据库和图片目录。
- 程序版本必须与 release 标签一致。

## 14. 不建议的架构

- 不建议把 Core 继续扩展成依赖 WPF 的“大公共库”。
- 不建议把所有窗口都改成 WebView。
- 不建议引入完整 MVVM 框架，只为现有规模服务。
- 不建议为动画引入大型第三方 UI 框架。
- 不建议将 SQLite 换成 JSON 或云端数据库。
- 不建议在没有签名和回滚前自动更新。

## 15. 需要确认的架构决策

1. 是否引入 WebView2 + Filerobot 作为高级编辑器。
2. 删除统一走 Windows 回收站还是应用垃圾箱。
3. 长按继续取下，还是改为编辑。
4. 自动隐藏默认采用现有 120 秒还是快速离开收起。
5. 安装与更新采用自研 PowerShell 更新器、MSIX 还是成熟安装框架。

这些决策会影响依赖、许可证、用户数据路径和升级回滚，必须在实施前确认。
