# UI 改版阶段 5：滚动与入场

## 目标

- 滚动到内容边缘时，卡片不再被硬切；部分露出视口的卡片按露出比例渐隐。
- 滚动越过边界时给一次轻微回弹反馈，明确"到头了"。
- 入场动画时长/错峰抽成常量，后续阶段 6 验收时可直接调参。

## 实现

### 1. 边缘渐隐（`src/LiangTu.App/Controls/RopeCardsPanel.cs`）

- 附加属性 `EdgeFadeProperty`（double，默认 1），`GetEdgeFade/SetEdgeFade`。
- `public const double EdgeFadeWidth = 36d;`
- `ComputeEdgeFade(left, width, viewportWidth)`：
  - 完全在视口外返回 0；
  - `leftFactor = clamp((left + 36) / 36)`、`rightFactor = clamp((viewportWidth - right + 36) / 36)`；
  - 两者取 min，等于"被裁掉多少就淡多少"，裁掉 36px 时完全透明。
- `ArrangeChild` 每次排布后 `SetEdgeFade(child, ComputeEdgeFade(...))`。
- `RopeWindow.xaml` 卡片根 `RopeCardRoot`：
  `Opacity="{Binding Path=(controls:RopeCardsPanel.EdgeFade), RelativeSource={RelativeSource AncestorType={x:Type ListBoxItem}}}"`，
  与容器 `Opacity` 的入场淡入相乘，互不覆盖。

### 2. 边界回弹（`src/LiangTu.App/Windows/RopeWindow.xaml.cs`）

- 字段 `_bounceTransform`，构造函数中挂到 `RopeList.RenderTransform`。
- 滚轮越界时调用 `PlayEdgeBounce(direction)`：`0 → ±7 → 0`，70ms 到峰值、180ms 回正，`CubicEase EaseOut`。
- 回弹只动 `TranslateTransform.X`，不参与布局，避免触发整排重排。

### 3. 动画常量

| 常量 | 值 |
| --- | --- |
| `EntryStaggerMs` | 45 |
| `EntryFlyDuration` | 420ms |
| `EntrySwingDuration` | 720ms |
| `ScrollAnimationDuration` | 180ms |
| `EdgeBounceDuration` | 180ms |

## 验证

- 单测 `tests/LiangTu.App.Tests/RopeCardsPanelTests.cs`：8 个 `ComputeEdgeFade` 用例（居中/左出 18px/完全出界/右侧出界/零宽）。
- `dotnet test tests/LiangTu.App.Tests` → 39/39。
- 截图：`artifacts/stage5/rest18.png`（18 张卡整排居中）、`artifacts/stage5/scrolled18.png`（滚到最新，边缘不被硬切）。
- 说明：渐隐只在卡片"被视口裁掉 1–36px"时可见；卡片完整时 `EdgeFade = 1`，不可见时为 0，与单测一致。

## 已知边界

- 渐隐按"裁切宽度"计算，卡片被裁超过 36px 即完全透明，因此贴边滚动时最外侧卡片会提前消失（预期行为，避免半张卡悬在窗口外）。
- 回弹仅在越界滚轮时触发一次，触控板连续惯性滚动会合并成一次。
