# UI 视觉规范与度量 token（阶段 2）

本文件是 UI 改版的「视觉规范」基线：把绳线、卡片、木夹、阴影、悬停与倾斜的度量收敛为
`Themes/Metrics.xaml` 中的资源，供后续阶段 3–5 直接引用；同时给出 100%–200% DPI 下的规则，
避免后续改动把尺寸写回散落的字面量。

## 1. 资源位置与加载顺序

| 项 | 值 |
| --- | --- |
| token 文件 | `src/LiangTu.App/Themes/Metrics.xaml` |
| 合并位置 | `App.xaml` → `Application.Resources.MergedDictionaries` 第一位 |
| 合并顺序 | `Metrics.xaml` → `Colors.<主题>.xaml` → `LiangTuTheme.xaml` |
| 引用方式 | XAML 中 `{StaticResource <key>}`；**不要**用 `{DynamicResource ...}` |

> 为什么不用 DynamicResource：实测在 `RopeCardsPanel`/`RopeRail` 等面板依赖属性与卡片
> DataTemplate 上使用 `{DynamicResource ...}`，导入图片后触发 WPF 布局/几何反复失效，
> 最终 `Stack overflow`（栈顶 `FrameworkElement.MeasureCore` /
> `MilUtility_PathGeometryBounds`）。改成 `StaticResource` 后同样画面稳定通过。
> 因此度量资源一律在加载时解析一次；需要运行时换肤时只替换颜色字典，不替换度量。

所有 token 都是 `sys:Double`（`xmlns:sys="clr-namespace:System;assembly=System.Runtime"`），
对应 `double` / `CornerRadius` / `Thickness` 依赖属性，不做单位换算。

## 2. Token 表

| Token | 值 | 用途 | 引用位置 |
| --- | --- | --- | --- |
| `CardCornerRadius` | 10 | 卡片图片圆角 | 卡片外框 `Border`、`RoundedImage` |
| `CardHairlineThickness` | 0.85 | 卡片内细线描边 | `RoundedImage.BorderThickness` |
| `CardOuterBorderThickness` | 3.2 | 卡片白色外框 | `RoundedImage.OuterBorderThickness` |
| `CardSpacing` | 14 | 卡片间距 | `RopeCardsPanel.Spacing` |
| `CardBaseTop` | 3 | 绳线到卡片顶部的基准距离 | `RopeCardsPanel.BaseTop` |
| `CardShadowWidth` | 26 | 卡片底部阴影椭圆宽 | 卡片阴影 `Path.Width` |
| `CardShadowHeight` | 6 | 卡片底部阴影椭圆高 | 卡片阴影 `Path.Height` |
| `RopeSag` | 24 | 绳线下垂量（同时用于卡片纵向补偿） | `RopeRail.Sag`、`RopeCardsPanel.VerticalSag` |
| `HoldHintCornerRadius` | 7 | 长按提示药丸圆角 | `HoldHint.Border.CornerRadius` |
| `ClothespinWidth` | 20 | 木夹宽 | 木夹 `Grid.Width` |
| `ClothespinHeight` | 38 | 木夹高 | 木夹 `Grid.Height` |
| `CardHoverScale` | 1.035 | 悬停放大倍率（阶段 3 使用） | 预留 |
| `CardStaticTiltDegrees` | 2.5 | 静态倾斜幅度（阶段 3 使用） | 预留 |

不在 token 内的尺寸（有明确语义，暂不参数化）：

- 卡片容器：`FrameWidth = DisplayWidth + 16`、`FrameHeight = DisplayHeight + 36`（`RopeImageViewModel`）。
- 图片显示区：最大 150×104 DIP，按原图比例缩放（`RopeImageViewModel.DisplayWidth/Height`）。
- 篮子按钮：62×58（模板内 58×54）。
- 窗口：960×204 DIP，`RopeList` 左右留 86 DIP；`--ui-test` 下铺满整屏。

## 3. DPI 规则（100%–200%）

WPF 以 DIP 布局，系统 DPI 缩放由合成器处理，因此：

1. **所有 token 保持 DIP 数值不变**，不要在 150%/200% 下手动乘系数；否则会出现「越放大越松」。
2. 窗口尺寸例外：定位/铺满时用 `SystemParameters` / `PresentationSource.FromVisual(...)
   .CompositionTarget.TransformToDevice` 把物理像素换算成 DIP，代码集中在
   `RopeWindow.ApplyMonitorGeometry` 与 `PinWindow` 定位处。
3. 图片显示仍限制在 150×104 DIP：高 DPI 下屏幕物理像素更多，但卡片在界面中的视觉占比不变；
   4K 截图会以更高像素密度呈现，不做额外放大。
4. 细线（0.85）与描边（3.2）本身是 DIP，200% 时物理像素为 1.7 / 6.4，允许亚像素抗锯齿；
   不要为了「像素对齐」把它们改成随 DPI 变化的整数，否则不同缩放下卡片厚度会跳变。
5. 验证矩阵：100%（当前唯一实测环境）、125%、150%、200%；每档检查
   卡片圆角/外框厚度/木夹尺寸/阴影位置/悬停放大后是否越界。
   > 现状：本机只有 100% 单屏，125%–200% 与混合 DPI 尚未实测，记录在
   > `docs/upgrade/final-acceptance.md` 的「待验证」项。

## 4. 与后续阶段的约定

- 阶段 3（卡片与木夹）：悬停改用 `CardHoverScale=1.035`，静态倾斜用
  `CardStaticTiltDegrees=±2.5°`；木夹过渡只改透明度/位移，不改触发的鼠标事件语义
  （按下不再直接贴图，改为拖拽/点击）。
- 阶段 4（右键面板与撤销）：面板尺寸不进 Metrics，按内容自适应；撤销 toast 复用现有 Toast。
- 阶段 5（滚动与入场）：滚动步长与入场时长保留在代码常量（120 px/格、420 ms 飞入），
  与视觉 token 解耦。
- 任何新增度量：先加到 `Metrics.xaml` 并在本表登记，再在 XAML 用 `StaticResource` 引用。
