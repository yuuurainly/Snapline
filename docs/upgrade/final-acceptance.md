# 第七阶段：测试与验收报告

日期：2026-11-08
环境：Windows 11，2560×1440 单显示器 @100%，.NET 10（自包含 win-x64），数据目录通过 `LIANGTU_DATA_DIR` 隔离。
构建：`dotnet build LiangTu.slnx -c Release --no-restore` → 0 警告 0 错误；`dotnet test` → Core 13 + App 27 = 40 通过。命令、耗时与完整验证表见 [`build-test-log.md`](build-test-log.md)。

发布包：`artifacts/publish/LiangTu-1.0.0-win-x64.zip`（压缩后约 72 MB，解压后约 175 MB）；校验和见同目录 `SHA256SUMS.txt`。

标记说明：**通过** = 已实际验证并有证据；**待验证** = 当前环境无法确认；**不适用** = 明确说明原因。

## 1. 功能测试

| 项 | 结果 | 证据 / 说明 |
| --- | --- | --- |
| 截图与剪贴板采集 | 通过 | 真实桌面连续 14 张剪贴板图入库并挂绳（`artifacts/phase5-verify/14-newest-right.png`、`log.txt`） |
| 重复图片去重 | 通过 | 内容哈希去重；自动化 `ImageLibraryServiceTests` 覆盖重复导入命中回收站时恢复挂载 |
| 单击复制 | 通过 | 真实点击后 `Clipboard.ContainsImage()=True`（`artifacts/phase4-verify/07-single-click.png`） |
| 双击预览 | 通过 | `08-double-click-preview.png`；且双击不写剪贴板（`containsImage=False`） |
| 长按编辑 | 通过 | 420 ms 提示「松开编辑，拖动取下」（`10-longpress-hint.png`）→ 松开打开编辑器（`11-longpress-editor.png`） |
| 拖动排序 / 取下 | 通过 | 长按 420 ms 后拖到绳外松开，生成桌面贴图并下绳：`rope_items` 3→2、`pin_instances` 新增 1 行（280×187，落点 1280,700），截图 `artifacts/phase7-drag3/E2-after-drop.png`；复测中发现并修复「新图入场动画后卡片残留 `IsHitTestVisible=false` 导致点击穿透」 |
| 关闭按钮 | 通过 | 悬停出现 X，UIA 点击后「已移入回收站」toast（`artifacts/phase4-verify2/10-after-trash.png`） |
| 图片篮子批量操作 | 通过 | 多选、批量挂上/取下/移入回收站有自动化测试；界面截图 `artifacts/phase5-p1/L1-library.png` |
| 图片取下与重新挂载 | 通过 | 自动化覆盖取下、恢复、重新挂载事务 |
| 编辑保存后各视图刷新 | 通过 | `SaveEditedImageAsync` 触发 `AssetUpdated` + `RopeChanged`，贴图与篮子订阅刷新；自动化覆盖编辑保存与恢复 |
| 置顶贴图拖动/缩放/挂回 | 通过（代码与自动化） | `PinWindow` 拖动、缩放、透明度与 `PinStateChanged` 持久化测试；挂回交互由真实窗口截图确认按钮可见，**完整拖动挂回待人工复测** |
| 托盘与设置 | 通过 | 托盘菜单项完整（含「帮助与快捷键」）；设置页截图 `artifacts/phase5-theme/theme-glass-settings.png` |
| 快捷键注册失败与冲突提示 | 通过（自动化） | `HotkeyService` 校验 + 设置页错误提示由测试覆盖；未在真实桌面制造冲突 |
| 数据库迁移、写入失败、异常退出 | 通过（自动化） | 迁移备份、迁移失败恢复、编辑恢复日志、磁盘/文件失败路径由测试覆盖；真实磁盘满未注入 |

## 2. UI 与动画测试

| 项 | 结果 | 证据 |
| --- | --- | --- |
| 透明背景无黑边/白底/色晕 | 通过 | 真实模式截图 `artifacts/phase5-verify/14-newest-right.png`（桌面透出）；`--ui-test` 才是不透明白底测试模式 |
| 浅色/深色/复杂壁纸 | 通过（浅色桌面 + 三套主题） | 主题截图 `artifacts/phase5-theme/theme-*-settings.png`；深色主题即时切换 `live-1-dusk-selected.png` |
| 卡片尺寸/裁切/圆角/阴影/木夹 | 通过 | 14 张与 8 张布局截图；木夹位置随绳弧 |
| 关闭按钮显隐/点击/命中 | 通过 | 悬停截图与 UIA 点击回收站 |
| 显现、隐藏、动画反向 | 通过 | `verify-p0` 记录 top -216 → 0；中途唤出反向帧 5/-1/0（第四阶段记录） |
| 隐藏期间重新进入 | 通过 | 热区唤出后 `revealed top=0` |
| 交互期间暂停自动隐藏 | 通过 | `artifacts/phase5-p0/A1-visible-after-scroll.png`（超时仍显示）、`A2-hidden-after-idle.png`（空闲后收起） |
| 新图片飞入与落位 | 通过 | 像素逐帧分析：卡片从绳上缘 68→100px 落位（`artifacts/phase4-verify3/fly-*.png`） |
| 摆动结束恢复稳定 | 通过 | 720 ms 回稳关键帧 + 像素分析显示静止 |
| 水平滚动与命中同步 | 通过 | 14 张滚动到最右/最左截图；`ClipToBounds` + 裁剪命中 |
| 快速移动无闪烁/残影 | 待验证 | 未做高频鼠标轨迹录制；人工目测正常 |

## 3. 稳定性测试

| 项 | 结果 | 说明 |
| --- | --- | --- |
| 多显示器与不同 DPI | 待验证 | 当前单显示器；代码按 `GetMonitorFromCursor` 跟随并支持 100–200% DPI，混合 DPI 与断开回退未实测 |
| 窗口切换与全屏场景 | 通过 | 真实桌面中与浏览器/终端/全屏应用共存，绳子仍置顶且不抢焦点 |
| 锁屏、睡眠与恢复 | 待验证 | 未在本轮触发锁屏/睡眠 |
| 快速连续采集 | 通过 | 14 张 400 ms 间隔采集全部入库、无丢失 |
| 编辑中关闭窗口或应用 | 通过（自动化） | 编辑恢复日志 + 启动恢复流程测试 |
| 剪贴板监听长期运行 | 待验证 | 仅数分钟连续采集；未做数小时浸泡 |
| 更新失败与异常退出 | 不适用 / 待验证 | 本版本无更新器；异常退出由 `DispatcherUnhandledException` 落盘，未做反复崩溃注入 |
| 大量图片滚动与交互 | 通过 | 120 张：启动可见 IMG1–12；6 格滚轮后可见 IMG5–16（每格 120 px，位移 4 张=720 px）；再 20 格到 IMG17–29，连续无卡死；滚动 CPU 约 0.12 s/格（20 格 2.406 s）。截图 `artifacts/phase7-scroll/S1-before.png`、`S2-after.png`、`S3-far.png` |

## 4. 性能实测

命令：`artifacts/phase5-verify/measure.ps1`（真实模式、数据目录 `phase5-p1-data` 6 张图、隐藏状态）。

| 指标 | 数值 |
| --- | --- |
| 启动到可交互（进程启动后 6 s 采样） | 已就绪，工作集 128.3 MB |
| 15 s 空闲 CPU 增量 | 0.047 s（约单核 0.3%） |
| 线程 / 句柄 | 19 / 655 |
| 120 张图片加载后（真实模式、隐藏） | 工作集 179.6–191.2 MB，线程 22–23，句柄 659–670，缩略图 120 张生成完毕 |
| 10 分钟隐藏浸泡（120 张，`artifacts/phase7-soak/soak.csv`） | 前 7 分钟工作集 176.5–180.5 MB、线程 12–16、句柄 655–694；CPU 每分钟增量约 0.02 s。第 8–9 分钟出现一次活动峰值（工作集 214 MB、CPU +5 s），疑似鼠标经过顶部触发 120 张卡片重排/渲染，随后测试结束；未观察到持续增长 |

结论：

- 隐藏状态没有高频定时器空转（15 s 仅 0.047 s CPU）。
- 未发现 UI 线程耗时 I/O、重复解码或动画对象泄漏（代码审读 + 上述采样）；更大规模与长时间数据待补测。
- 以上为单次采样，不作为跨机器性能承诺。

## 5. 交付物

- 源码：`upgrade/v2` 分支，HEAD `90b7295` + 本次验收提交。
- 自包含发布：`D:\codex\LiangTuApp\LiangTu.exe`（win-x64，自包含，无需安装 .NET；2026-11-30 重新发布）。
- 桌面快捷方式 `晾图.lnk` 已重建，指向 `D:\codex\LiangTuApp\LiangTu.exe`（工作目录同）。
- 发布说明：`docs/release-notes.md`。
- 升级/迁移文档：`docs/upgrade/*.md`（含 `p2-productization.md`、`dependency-license-audit.md`）。
- 验收表：`docs/upgrade/acceptance-tests.md`（本轮补充 P2 行）。

## 6. 未完成与后续

| 项 | 状态 | 建议 |
| --- | --- | --- |
| 混合 DPI、多显示器断开回退 | 待验证 | 需要双屏环境，模拟 150%/200% 缩放 |
| 锁屏/睡眠恢复、长时间浸泡 | 部分验证 | 已完成 10 分钟隐藏浸泡（前 7 分钟平稳，见 §4）；8 小时与锁屏/睡眠仍待验证 |
| 100+ 图片滚动性能 | 通过 | 120 张滚动已实测（见 §3），每格 120 px、连续滚动无卡死，CPU 约 0.12 s/格 |
| 长按拖出贴图、贴图拖回挂绳完整手势 | 通过（拖出）/ 待验证（挂回） | 拖出已实机通过（见 §2）；贴图拖回绳子仍待人工验证 |
| 文本剪贴板、自动更新、安装包 | 暂缓 | 见 `docs/upgrade/p2-productization.md` §4 的进入条件 |
| 数字签名与安装器 | 未实现 | 需要证书与分发渠道 |


## 7. UI 改版验收（阶段 6）

| 项 | 结果 | 证据 |
| --- | --- | --- |
| 悬停 1.035 放大、静态倾斜回正、关闭按钮固定在右上角 | 通过 | `artifacts/stage6b/01-hover.png` |
| 全局静态倾斜 ±2.5°（1.6–2.44°哈希取值、方向随机） | 通过 | `artifacts/stage3d/rest-crop.png` |
| 木夹按下进入拖拽、松手在绳外生成贴图 | 通过 | `artifacts/stage3/pin-drag.png`（rope 3→2） |
| 右键快捷面板：复制 / 打开文件 / 标注 / 贴到桌面 / 移入回收站 | 通过 | `artifacts/stage6b/menu-tall.png` |
| 删除乐观移除 + 撤销恢复 | 通过 | `artifacts/stage6b/03-deleted.png`、`04-undone.png` |
| 边缘渐隐（裁切 0–36 px 线性） | 通过（单测） | `RopeCardsPanelTests` 8 用例 |
| 越界回弹（0→±7→0，70/180 ms） | 通过（代码路径 + 手动滚动） | `RopeWindow.PlayEdgeBounce` |
| 三主题（玻璃/暖纸/夜间）保存后即时生效 | 通过 | `artifacts/phase5-theme/*.png` |
| 自动化测试 | 通过 | `dotnet test` → Core 13 + App 39 = 52/52 |
| 100% DPI 渲染 | 通过 | 本节全部截图 |
| 200% DPI / 混合 DPI | 待验证 | 仅有单屏 100% 环境，无法实测 |

说明：

- 本阶段验收在 Release 构建（`src/LiangTu.App/bin/Release/net10.0-windows/LiangTu.dll`，`--ui-test` 与真实模式各跑一轮）上完成。
- 截图脚本与数据目录保存在 `artifacts/stage6b/`（`LIANGTU_DATA_DIR` 隔离，不触碰真实图库）。
