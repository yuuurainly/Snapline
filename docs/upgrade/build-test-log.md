# 构建与测试记录（v1.0.0，2026-11-08）

环境：

- Windows 11，2560×1440 单显示器 @100%
- .NET SDK 10.0.402（`D:\codex\.dotnet`），工作负载：WPF
- 依赖：`Microsoft.Data.Sqlite` 10.0.13、`MSTest` 4.0.2（见 `dependency-license-audit.md`）

## 1. 构建

```
DOTNET_CLI_HOME=D:\codex\.dotnet-home
NUGET_PACKAGES=D:\codex\.nuget\packages
D:\codex\.dotnet\dotnet.exe build LiangTu.slnx -c Release --no-restore
```

结果：0 警告 0 错误（`TreatWarningsAsErrors=true`）。

## 2. 测试

```
D:\codex\.dotnet\dotnet.exe test -c Release --no-build --no-restore
```

| 测试项目 | 通过 | 失败 | 跳过 |
| --- | --- | --- | --- |
| LiangTu.Core.Tests | 13 | 0 | 0 |
| LiangTu.App.Tests | 27 | 0 | 0 |
| 合计 | 40 | 0 | 0 |

覆盖范围（摘要）：

- 核心：显隐状态机、整排布局度量（居中/滚动/空列表/默认间距）。
- 应用：数据库迁移与备份、图片导入去重、编辑保存与恢复、批量挂载/取下、回收站恢复与永久删除、过期清理、库一致性检查、贴图持久化、快捷键校验、设置归一化与 BOM 兼容、主题归一化。

## 3. 自包含发布

```
D:\codex\.dotnet\dotnet.exe publish src/LiangTu.App/LiangTu.App.csproj `
  -c Release -r win-x64 --self-contained true --no-restore `
  -p:NuGetAudit=false -o artifacts/publish/win-x64-next
```

- 产物：`artifacts/publish/win-x64-next/LiangTu.exe`（自包含，无需安装 .NET）
- 体积：约 175–180 MB（含 .NET 运行时）
- 交付包：`artifacts/publish/LiangTu-1.0.0-win-x64.zip` + `SHA256SUMS.txt`

## 4. 实机验证记录

| 日期 | 场景 | 结果 | 证据 |
| --- | --- | --- | --- |
| 11-08 | 透明窗口、8/14 张整排布局、横向滚动、最新在右 | 通过 | `artifacts/phase5-verify/14-newest-right.png`、`08-centered.png` |
| 11-08 | 显隐、反向、隐藏中唤出、滚动暂停隐藏 | 通过 | `artifacts/phase5-p0/A1-visible-after-scroll.png`、`A2-hidden-after-idle.png` |
| 11-08 | 一致性检查 toast（缺失文件） | 通过 | `artifacts/phase5-p0/B1-integrity-toast.png` |
| 11-08 | 三主题与即时预览、保存持久化 | 通过 | `artifacts/phase5-theme/theme-*-settings.png`、`live-1-dusk-selected.png` |
| 11-08 | 帮助窗口 | 通过 | `artifacts/phase5-p2/H1-help-window.png` |
| 11-08 | 120 张加载与缩略图生成 | 通过 | 工作集 180–191 MB，缩略图 120 |
| 11-08 | 10 分钟隐藏浸泡 | 部分通过（7 分钟平稳，第 8–9 分钟一次活动峰值） | `artifacts/phase7-soak/soak.csv` |
| 11-08 | 14 张滚动与边界 | 通过 | `artifacts/phase5-verify/01-cards-right.png` 等 |
| 11-08 | 120 张滚动 | 通过 | `phase7-scroll`：6 格后 IMG5–16（120 px/格），20 格后 IMG17–29；CPU 约 0.12 s/格 |
| 11-08 | 长按拖出贴图 | 通过 | `phase7-drag3`：rope_items 3→2、pin_instances +1，截图 E2 |

## 5. 待验证项

- 混合 DPI（150%/200%）与双屏断开回退。
- 锁屏、睡眠恢复与 8 小时浸泡。
- 贴图拖回绳子的完整真实鼠标手势（拖出已通过）。
- 磁盘满、文件占用等故障注入（当前仅自动化覆盖数据库/编辑恢复路径）。

## 6. 复现命令

```powershell
# 构建与测试
$env:DOTNET_CLI_HOME='D:\codex\.dotnet-home'
$env:NUGET_PACKAGES='D:\codex\.nuget\packages'
D:\codex\.dotnet\dotnet.exe build LiangTu.slnx -c Release --no-restore
D:\codex\.dotnet\dotnet.exe test -c Release --no-build --no-restore

# 真实桌面冒烟（隔离数据目录）
powershell -NoProfile -Sta -File artifacts/phase5-verify/verify-real.ps1
```

注意：真实模式窗口是工具窗口（`ShowActivated=false`、不进任务栏），`Process.MainWindowHandle` 可能为 0；脚本里的路径参数不要通过命令行传中文（会按 ANSI 解码而乱码），中文路径写在脚本默认值或使用 `-Encoding UTF8 -BOM` 保存脚本。
