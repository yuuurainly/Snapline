# 晾图 V2 双项目审计

审计日期：2026-10-31

阶段：第一阶段，只审计，不实施 V2 架构或 UI 大改。

## 1. 审计口径

状态标记：

- `稳定`：代码存在，调用链完整，本轮自动化或已有可复核的桌面验收证据。
- `需修复`：代码存在，但存在数据完整性、交互一致性或错误处理缺陷。
- `需增强`：现有能力可用，但明显落后于 PicRope 的成熟交互或产品完整度。
- `未实现`：当前代码没有对应能力。
- `待验证`：代码存在，但本环境无法完成可信的端到端验证。

本轮结论只以下列证据为准：

- 晾图本地仓库真实源码、Git 状态、Release 构建、13 个自动化测试。
- 晾图已有桌面验收截图，位于未跟踪的 `artifacts/`。
- PicRope 固定提交 `1d125754ff4aa0ece328b899dc426fe736c9d992` 的源码。
- PicRope 源码重新构建结果、40 个核心测试、66 次图片篮子布局检查。
- PicRope 本地发布包 `D:\codex\PicRope`，版本 `1.1.0`，仅用于产物对照。
- PicRope 仓库内真实界面截图。

本轮没有把 README 的功能声明直接当作实现证据。

## 2. 固定基线

### 2.1 晾图

| 项目 | 实测值 |
| --- | --- |
| 本地目录 | `D:\codex\晾图` |
| 分支 | `main` |
| 本地 HEAD | `20da8ab5142cd5f291221dc8794784eb9b4ecf1e` |
| 工作区 | 审计开始时干净 |
| GitHub 远程 | `https://github.com/yuuurainly/Air-dry-Screenshot.git` |
| GitHub 远程 main | `cc7978f92bdfe4e874159b9b5f5de2ef98968744` |
| 远程提交标题 | `feat: upload complete LiangTu project` |
| 本地和远程关系 | 历史不一致，本地没有远程跟踪引用 |
| 远程许可证 | MIT，Copyright (c) 2026 yuuurainly |
| 本地 SDK | `.NET SDK 10.0.402` |
| 目标框架 | WPF `net10.0-windows`，Core `net10.0` |
| 产品版本 | `1.0.0` |

本地工作树原本缺少远程已有的 `LICENSE`。本轮已从远程提交原样恢复该文件，避免后续发布或同步时误删许可证。本地和远程历史仍不一致，后续上传前必须继续做逐文件差异核对，不能直接假设本地 `main` 可以覆盖远程 `main`。

### 2.2 PicRope

| 项目 | 实测值 |
| --- | --- |
| 本地发布包 | `D:\codex\PicRope`，版本 `1.1.0` |
| 源码快照 | `D:\codex\PicRope-source-audit\PicRope-main` |
| 源码提交 | `1d125754ff4aa0ece328b899dc426fe736c9d992` |
| 源码版本 | `1.2.1` |
| 源码 ZIP SHA-256 | `E32F1BF45AF975C959FDE555B6B96EF9647BD19B1DD260D0BAA149854F2A1681` |
| 默认分支 | `main` |
| 技术栈 | C#、WPF、Win32、.NET Framework 4.8、WebView2、Filerobot Image Editor |
| 构建方式 | `build.ps1` 直接调用系统 `csc.exe` |
| 数据位置 | 程序目录旁 `data/state.json` 与 `data/Captures` |
| 许可 | MIT，但上游名称和图标有额外限制 |

PicRope 本地发布包是 `1.1.0`，源码是 `1.2.1`。后续比较功能时必须注明使用哪一个版本，不能混用。

## 3. 晾图技术审计

### 3.1 项目职责

| 模块 | 实际职责 |
| --- | --- |
| `LiangTu.App` | WPF 启动、窗口、托盘、Win32 适配、SQLite、文件、剪贴板、截图、发布 |
| `LiangTu.Core` | 图片实体、晾衣绳条目、贴图状态、自动隐藏状态机 |
| `LiangTu.App.Tests` | SQLite 迁移、导入、排序、删除、原位编辑、关联贴图 |
| `LiangTu.Core.Tests` | 自动隐藏状态机和产品身份 |

项目边界清楚，Core 没有引用 WPF 或 Win32。当前不需要为了“看起来分层”再拆多个程序集。

### 3.2 启动与组合根

真实启动顺序位于 `src/LiangTu.App/App.xaml.cs:31`：

1. 建立单实例事件 `Local\LiangTu.ShowRequested`。
2. 初始化 `AppPaths`、设置、SQLite 仓库、图片服务、缩略图缓存。
3. 执行数据库迁移和未完成编辑恢复。
4. 初始化剪贴板监听、全局快捷键、托盘和贴图管理。
5. 创建并显示 `RopeWindow`。
6. 恢复桌面贴图实例。

主要桌面动作在同一个组合根中接线：

- 截图：`App.xaml.cs:220`、`App.xaml.cs:254`
- 编辑：`App.xaml.cs:198`
- 贴图：`App.xaml.cs:306`
- 图片库：`App.xaml.cs:378`
- 错误日志与调度器异常：`App.xaml.cs:440`

优点是调用关系直观；缺点是组合根已经承载较多窗口与业务分支。V2 应抽出应用服务协调器，而不是继续向 `App.xaml.cs` 堆功能。

### 3.3 数据与文件

数据库 schema 当前为 `user_version = 2`：

- `image_assets`：图片 ID、文件路径、内容哈希、尺寸、来源、时间。
- `rope_items`：晾衣绳展示关系、排序、挂上时间。
- `pin_instances`：桌面贴图位置、尺寸、透明度、置顶状态。

迁移入口在 `src/LiangTu.App/Data/ImageRepository.cs:24`。当前自动化测试覆盖 `v1 -> v2` 且保留旧数据。

数据路径：

- 图片：默认 `%USERPROFILE%\Pictures\Screenshots`
- 数据库：`%LOCALAPPDATA%\LiangTu\liangtu.db`
- 缩略图：`%LOCALAPPDATA%\LiangTu\cache\thumbnails`
- 设置：`%LOCALAPPDATA%\LiangTu\settings.json`
- 编辑恢复：`%LOCALAPPDATA%\LiangTu\pending-edit.json`
- 隔离验收：支持 `LIANGTU_DATA_DIR`

图片显示、晾衣绳条目和贴图实例被拆成不同记录，这是必须保留的优势。关闭贴图或从绳子取下图片不会删除图片资源。

### 3.4 图片导入、去重与编辑

调用链：

- `ImportBitmapAsync`、手动导入和剪贴板导入统一进入 `ImageLibraryService`。
- 内容哈希由 `ImageCodec.ComputeContentHash` 计算。
- 内容相同的图片复用同一 `image_assets` 记录。
- 新图片先写临时文件，验证可解码后再移动到目标路径。
- 编辑保存先写临时文件、验证哈希、原子替换，再更新数据库。
- `pending-edit.json` 用于进程在文件替换与数据库更新之间中断后的恢复。

相关位置：

- `src/LiangTu.App/Services/ImageLibraryService.cs:79`
- `src/LiangTu.App/Services/ImageLibraryService.cs:192`
- `src/LiangTu.App/Services/ImageLibraryService.cs:250`
- `src/LiangTu.App/Services/ImageLibraryService.cs:312`
- `src/LiangTu.App/Infrastructure/ImageCodec.cs:75`

优点：

- 文件校验与原子替换方向正确。
- 编辑不会生成新的图片 ID 或重复晾衣绳记录。
- 贴图会在图片编辑后刷新。

风险：

- 内容哈希把整张 Bgra32 图片复制到一个大数组。最大允许 8000 万像素时，单次哈希可能分配约 320 MB，易造成瞬时内存峰值。
- 图片删除不在数据库事务内，也不是软删除。
- `DeleteAssetsAsync` 先删数据库记录，再尝试删文件；文件删除失败会被吞掉，界面仍报告成功。

### 3.5 截图与剪贴板

已存在：

- `Alt+S` 区域截图和 `F1` 窗口截图。
- 截图前隐藏晾衣绳。
- 当前鼠标所在显示器识别和 Per-Monitor DPI 缩放。
- `BitBlt` 桌面像素捕获。
- 窗口截图失败时回退到区域选择。
- 剪贴板图片监听、内容去重、应用自身复制循环抑制。

相关位置：

- `src/LiangTu.App/Infrastructure/ScreenCaptureService.cs:9`
- `src/LiangTu.App/Infrastructure/ScreenGeometry.cs:20`
- `src/LiangTu.App/Infrastructure/HotkeyService.cs:26`
- `src/LiangTu.App/Infrastructure/ClipboardMonitor.cs:9`
- `src/LiangTu.App/Infrastructure/ClipboardService.cs:10`

边界：

- 单次截图不跨多个显示器。
- 受保护窗口、硬件覆盖层、DRM 场景可能无法捕获。
- 窗口截图裁剪的是桌面像素区域，不是对遮挡窗口的独立离屏捕获。
- 没有监听 Windows 截图文件夹中新出现的图片。
- 没有剪贴板文字收藏。

### 3.6 晾衣绳、图片库和贴图

已存在的真实现调用链：

- `RopeWindow` 负责顶部透明层、热区唤出、自动隐藏、排序、复制、右键编辑、长按取下、删除和拖入图片。
- 单击复制、右键编辑、长按约 420 ms 后拖动取下、点击木夹取下。
- 图片库使用扩展多选，支持复制、预览、单张编辑、贴图、重新挂绳和批量删除。
- 贴图窗口支持移动、`Ctrl+滚轮` 调整透明度、右键透明度菜单、置顶切换和挂回晾衣绳。

相关位置：

- `src/LiangTu.App/Windows/RopeWindow.xaml.cs:117`
- `src/LiangTu.App/Windows/RopeWindow.xaml.cs:631`
- `src/LiangTu.App/Windows/RopeWindow.xaml.cs:837`
- `src/LiangTu.App/Windows/LibraryWindow.xaml.cs:35`
- `src/LiangTu.App/Windows/LibraryWindow.xaml.cs:90`
- `src/LiangTu.App/Services/PinManager.cs:27`
- `src/LiangTu.App/Windows/PinWindow.xaml.cs:17`

重要交互事实：

- 晾衣绳当前没有双击打开行为。双击会被识别并阻止复制，但没有后续动作。
- 图片库有双击预览。
- 长按当前表示“准备取下”，不是 PicRope 的“打开编辑器”。
- 没有悬停大图。
- 没有待挂/全部筛选，也没有批量挂绳。
- 图片库使用 `WrapPanel`，关闭了虚拟化，打开大图片库时会同时创建全部卡片。
- 晾衣绳没有鼠标滚轮水平浏览处理。
- 自动隐藏是默认 120 秒，而不是 PicRope 的鼠标离开约 1.2 秒收起。
- 没有对全屏应用、窗口右上角标题按钮进行避让。

### 3.7 编辑器

当前 WPF 编辑器真实支持：

- 画笔。
- 箭头。
- 矩形。
- 文字。
- 区域马赛克。
- 撤销和重做。
- 原位保存。

相关位置：`src/LiangTu.App/Windows/EditorWindow.xaml.cs:16`。

未实现：

- 裁剪。
- 旋转。
- 缩放尺寸。
- 亮度、对比度、色温等调色。
- 滤镜。
- 插入图片。
- 实时替换原图预览之外的丰富导出选项。

现有编辑器的优势是轻量、无 WebView2 运行时依赖，并且已经接入图片 ID、贴图刷新和恢复日志。不能为了获得成熟编辑能力而直接丢弃这套保存协议。

### 3.8 设置、托盘、主题和启动

已存在：

- 保存目录。
- 自动隐藏开关与秒数。
- 自动收集剪贴板图片。
- 晾衣绳动画开关。
- 三个可配置快捷键。
- 开机启动。
- 托盘菜单、导入、打开目录、图片库和退出。

相关位置：

- `src/LiangTu.App/Windows/SettingsWindow.xaml.cs:59`
- `src/LiangTu.App/Infrastructure/SettingsService.cs:34`
- `src/LiangTu.App/Services/TrayService.cs:14`
- `src/LiangTu.App/Infrastructure/StartupRegistration.cs:16`

未实现：

- 多主题切换。
- 多显示器固定选择。
- 悬停大图开关。
- 剪贴板文字开关。
- 快速离开收起/长时驻留的选择。

设置文件损坏时会静默回退默认设置，没有保留损坏文件的副本。它不会毁坏图片，但会丢失用户配置。

### 3.9 发布、安装和更新

已存在：

- win-x64 self-contained 单文件发布。
- ZIP 打包。
- SHA-256 清单。
- 单实例唤醒。

相关位置：

- `scripts/publish-win-x64.ps1`
- `src/LiangTu.App/Properties/PublishProfiles/win-x64.pubxml`

未实现：

- 安装器和卸载入口。
- 数字签名。
- 自动更新或应用内更新。
- 更新包完整性校验。
- 更新失败回滚。
- 版本升级前数据库备份。

### 3.10 本轮构建与测试

Release 构建：

- 命令：`dotnet build LiangTu.slnx -c Release --no-restore -p:NuGetAudit=false`
- 结果：成功，0 警告，0 错误。

自动化测试：

- `LiangTu.Core.Tests`：6/6 通过。
- `LiangTu.App.Tests`：7/7 通过。
- 总计：13/13 通过。

还原说明：

- 普通 `dotnet restore` 因 NuGet 漏洞数据源网络不可达而失败。
- 使用工作区缓存并关闭本轮 NuGet Audit 后还原成功。
- 这不代表依赖没有漏洞，只代表本轮无法联网刷新漏洞数据库。

### 3.11 已验证与待验证

已有可复核桌面证据：

- 晾衣绳显示、木夹、液体玻璃相框、篮子入口。
- 图片库多选。
- 编辑器和贴图窗口。
- 透明层热区与垂落/回弹动画。

本轮无法独立重做：

- 真实桌面鼠标拖拽、长按和外部应用拖放。
- 外部 Explorer 拖放复制。历史记录显示拖放已启动，但隔离完整性令牌导致 Explorer 返回 `None`。
- 键盘快捷键在目标前台应用中的最终行为。
- Windows 10 与 Windows 11 全版本组合。

这些必须继续标记为待验证，不能写成“已通过”。

## 4. PicRope 技术审计

### 4.1 项目结构与运行时

PicRope 不是现代 SDK 风格解决方案。它没有 `.csproj` 或 `.sln`，而是：

- `src/*.cs` 直接编译为 WPF EXE。
- 使用系统 `.NET Framework 4.8` 的 `csc.exe`。
- WebView2 DLL 与 Filerobot 前端资源随包分发。
- 本地状态以 JSON 文件持久化。
- 发布包使用 PowerShell 安装、更新和卸载。

这证明 PicRope 的视觉和交互实现成熟，但它的构建方式和数据架构不适合直接替换晾图。

### 4.2 PicRope 成熟能力

通过源码确认：

- 弹簧运动使用阻尼振子解析解，帧率变化时轨迹一致。`src/SpringMotion.cs`
- 晾衣绳显示、隐藏、拖动惯性、卡片摆动、随机微风都走连续帧渲染。`src/ShelfWindow.cs`
- 卡片有落绳、按压、悬停、拖动、复制反馈、夹子开合和晃动。`src/ShelfWindow.cs`
- 图片飞入和飞入篮子使用独立透明覆盖窗口与五次缓动。`src/ShotFlight.cs`
- 篮子有弹性转动、计数缩放、批量选择、待挂/全部、预览和挂绳。`src/BasketWindow.cs`
- 悬停延迟预览、边缘避让和焦点不抢占。`src/HoverPreview.cs`
- 剪贴板图片支持 PNG、JPEG、BMP、GIF、TIFF、DIB、微信截图特殊格式。`src/Core.cs`
- 剪贴板文字支持搜索、原文换行保留、批量删除和复制。`src/TextWindow.cs`
- 桌面贴图有图钉、落下、拖动、滚轮缩放和挂回动画。`src/PinnedImageWindow.cs`
- 本地编辑器基于 WebView2 和 Filerobot，支持标注、裁剪、旋转、尺寸、调色、滤镜、插入图片、复制和另存。`src/ImageEditorWindow.cs`
- 支持五套外观、显示器选择、全屏和标题按钮避让。`src/LineTheme.cs`、`src/ShelfWindow.cs`
- 支持应用内更新、包大小和 SHA-256 校验、目录穿越防护、备份恢复。`src/AppUpdates.cs`、`packaging/update.ps1`

### 4.3 PicRope 数据模型和风险

PicRope 的 `state.json` 主要保存图片路径列表、收集路径列表、文字列表、主题和开关。它没有晾图的关系型图片实体、内容哈希索引、贴图实例数据库和编辑恢复日志。

相对晾图，PicRope 数据层更轻，但：

- 文件路径是主关联键。
- 外部图片和程序副本需要靠目录判断所有权。
- 没有 SQLite 外键和事务迁移。
- 状态文件损坏时也可能丢失较完整的图片管理关系。

因此，V2 应借鉴 PicRope 的交互和表现，不应替换晾图的图片资源、晾衣绳和贴图数据模型。

### 4.4 PicRope 本轮构建测试

命令：`.\build.ps1`

结果：

- 使用系统 `csc.exe` 重新构建成功。
- 核心测试 40/40 通过。

命令：`.\build.ps1 -BasketLayoutTests`

结果：

- 核心测试 40/40 通过。
- 图片篮子布局检查 66 项通过。
- 覆盖默认尺寸、100%/125%/150%/200% 模拟布局、窄窗口、底部按钮、预览区、滚动到最后一项。

未在本轮重新运行：

- 全量桌面拖拽和窗口避让测试。
- 应用内更新真实下载。
- 外部 Explorer 拖放。
- 多显示器真实硬件组合。

### 4.5 许可证与品牌风险

PicRope 使用 MIT 代码许可，但 LICENSE 明确声明：

- 上游 Tendedero 名称和图标不包含在 MIT 授权内。
- 修改或再分发版本必须使用不同名称和图标。
- 不得暗示获得上游作者背书。

PicRope 自身声明使用独立名称和图标，但第三方 Filerobot 和 WebView2 还有各自许可与通知文件。

晾图的处理：

- 保留“晾图”名称、现有独立图标和产品身份。
- 不复制 PicRope 或 Tendedero 的图标、展示背景、品牌资源。
- 只借鉴可抽象为通用交互的布局、动画和操作模型。
- 若采用 Filerobot 或 WebView2，必须固定版本、保留许可证和第三方通知，并验证可分发性。

## 5. 风险清单

### P0 数据安全

1. 删除图片当前不可恢复，且数据库删除与文件删除不是一个原子操作。
2. 升级到新 schema 前没有数据库备份。
3. 大图哈希存在约 320 MB 的瞬时内存峰值风险。
4. 设置文件损坏时静默重置，原始配置未保留。

### P1 核心体验

1. 晾衣绳双击、长按和编辑的语义与 PicRope 参考不一致。
2. 图片库没有待挂/全部、批量挂绳和吸附预览。
3. 图片库关闭虚拟化，规模增长后会卡顿。
4. 晾衣绳没有滚轮水平浏览和悬停预览。
5. 自动隐藏过长，缺少快速离开收起模式。

### P2 产品完整度

1. 编辑器缺少裁剪、旋转、尺寸、调色、滤镜。
2. 没有剪贴板文字信封。
3. 只有一套主题。
4. 不能固定选择显示屏幕。
5. 没有全屏和标题按钮避让。
6. 没有安装、自动更新、签名和回滚。

## 6. 审计结论

晾图的基础比 PicRope 更适合作为长期产品：项目结构、SQLite 数据关系、图片哈希、编辑恢复和贴图关联都更可靠。PicRope 的优势集中在运动系统、篮子工作流、全屏/标题栏避让、文字收藏、成熟编辑器和发布更新。

V2 的正确方向是：

1. 先修数据安全和可回滚迁移。
2. 保持 SQLite 和现有图片资源关系。
3. 抽象弹簧运动、手势和附件布局，而不是复制 PicRope 的 JSON 数据模型。
4. 把图片库升级成可批量处理、可预览、可虚拟化的“图片篮子”。
5. 保留轻量 WPF 标注器，再评估高级编辑器作为明确的第二层能力。
6. 最后补安装、签名、更新、回滚和真实桌面验收。

在以下事项确认前，不应进行不可逆迁移或公开发布：

- 是否引入 WebView2 + Filerobot 高级编辑器。
- 长按手势是否从“取下”改为“编辑”。
- 自动隐藏是否改为快速离开收起，或保留双模式。
- 是否采用应用内更新和用户级安装器。
- V2 删除是否统一改为回收站或应用内可恢复垃圾箱。
