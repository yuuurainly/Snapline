# 第六阶段：依赖、许可证与更新器审计

日期：2026-11-08
范围：`D:\codex\晾图` 的运行时依赖、P/Invoke 使用、第三方资源与更新器取舍。

## 1. 运行时依赖

| 依赖 | 版本 | 许可证 | 维护情况 | 引入方式 | 体积/平台 | 风险与备注 |
| --- | --- | --- | --- | --- | --- | --- |
| .NET 运行时 + WPF | 10.0（SDK 10.0.402） | MIT | Microsoft LTS | 自包含发布 | 随发布包，约 150 MB | 自包含发布免除用户安装运行时；`global.json` 固定 `latestFeature` |
| Windows API（user32/gdi32/shcore/dwmapi） | 系统 | 系统组件 | 随 Windows | P/Invoke | 无额外体积 | 见 §2 清单；均为窗口、DPI、截图所需 |
| Microsoft.Data.Sqlite | 10.0.13 | MIT | Microsoft 维护 | NuGet | 小 | 仅数据访问，无 ORM 开销 |
| SQLitePCLRaw.bundle_e_sqlite3 / core / lib.e_sqlite3 / provider | 2.1.13 | Apache-2.0（bundle/provider）；SQLite 本体为 Public Domain | 活跃 | 传递依赖 | 小 | e_sqlite3 原生库随包分发，需在 NOTICE 中保留 |
| MSTest（TestFramework/TestAdapter 等） | 4.0.2 | MIT | Microsoft 维护 | NuGet（仅测试项目） | 不进入发布包 | 仅测试 |
| Microsoft.NET.Test.Sdk | 随 MSTest 4.0.2 | MIT | Microsoft 维护 | NuGet（仅测试项目） | 不进入发布包 | 仅测试 |

结论：

- 运行时只有 `Microsoft.Data.Sqlite` 一个直接 NuGet 依赖（加 SQLite 原生库），没有 WebView2、没有 ORM、没有图片处理库。
- 发布包体积主要来自 .NET 自包含运行时，而不是第三方依赖。
- 没有发现与计划书「不为简单功能引入过重依赖」相冲突的项。

## 2. P/Invoke 清单

| 库 | 用途 |
| --- | --- |
| `user32.dll` | 窗口样式（`SetWindowLong`/`GetWindowLong`）、`GetAncestor`、`MonitorFromPoint`/`MonitorFromWindow`、`WindowFromPoint`、`GetWindowText*`、`GetWindowThreadProcessId`、`GetDC`/`ReleaseDC`、`GetClipboardSequenceNumber` |
| `gdi32.dll` | 截图位图（`CreateCompatibleDC`/`CreateCompatibleBitmap`/`SelectObject`） |
| `shcore.dll` | 每显示器 DPI（`GetDpiForMonitor`） |
| `dwmapi.dll` | 窗口边框/阴影（`DwmGetWindowAttribute`） |

均为只读或窗口能力调用，未使用未公开的内核接口。

## 3. PicRope / Tendedero 许可证与资源

- 上游：Tendedero（`https://github.com/alejandrobujan/tendedero`），MIT，Copyright 2026 Alejandro Buján；Windows 移植 PicRope（`https://github.com/Renly1994/PicRope`）。
- 本项目**没有**复制它们的图标、图片、品牌名、快捷方式、应用标识、更新地址或安装路径。
- 交互与布局参考（整排等距、最新在最右、横向滚动、悬停放大、长按编辑）为独立实现的思路复用；相关说明写在 `docs/upgrade/ui-animation-comparison.md` 与本文件。
- 产品图标由 `tools/Generate-AppIcon.ps1` 生成；主题画刷、木夹与绳子为自有资源。
- 发布包中不包含 PicRope/Tendedero 的任何文件。若后续引入其代码片段，必须在该文件与 `NOTICE` 中保留 MIT 版权声明。

## 4. 更新器决策

结论：**本版本不实现自动更新器**，沿用「自包含便携目录 + 手工替换」的发布方式。

| 计划书检查项 | 本轮处理 |
| --- | --- |
| 下载完整性与可信来源 | 不适用；发布脚本 `scripts/publish-win-x64.ps1` 生成 ZIP 与 SHA-256 清单，用户可手工校验 |
| 更新包校验 | 不适用；未引入更新包 |
| 网络中断、磁盘空间不足 | 无更新检查，启动和现有功能不依赖网络 |
| 更新失败恢复 | 手工替换目录；旧目录可保留回滚 |
| 运行中的文件占用 | 便携目录可整体替换；建议退出程序后替换 |
| 用户数据保留 | 数据位于 `%LOCALAPPDATA%\LiangTu`（或 `LIANGTU_DATA_DIR`），不在程序目录内 |
| 安装、卸载与版本回退 | 删除/替换程序目录即可；卸载说明见 `docs/release-notes.md` |
| 自身配置 | 无更新器，不存在沿用 PicRope 标识/地址的问题 |

进入条件见 `docs/upgrade/p2-productization.md` §4：具备签名证书与稳定更新源，并完成断网/截断/篡改/磁盘满/占用测试后，再实现「版本清单 → 下载校验 → 原子替换 → 回滚」。

## 5. 设置文件的兼容性修复

- `SettingsService.Load` 现在会剥离 UTF-8 BOM 与前后空白再反序列化，避免用户用记事本保存 `settings.json` 后所有设置被静默重置。
- 新增测试 `SettingsServiceTests.Utf8BomSettings_LoadSuccessfully`（带 BOM 的 JSON 能正确读出 `AutoCollect`、`AutoHideSeconds`、`Theme`，且不产生 `settings.corrupt-*` 备份）。
- 仍然保留原行为：无法解析的 JSON 会备份为 `settings.corrupt-<时间>.json` 并回退默认值。

## 6. 待办

- 更新器、安装包、文本剪贴板收藏按 P2 评估暂缓。
- 故障注入（磁盘满、文件占用、ZIP 截断）在引入更新器时补测；当前仅覆盖数据库迁移失败与设置损坏。
