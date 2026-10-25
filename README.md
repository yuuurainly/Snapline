# 晾图

Windows 原生截图与桌面参考资料工具。当前处于 **阶段 0：工程环境与骨架**，尚未实现截图、剪贴板收集、晾衣绳、标注或贴图功能。

## 技术基线

- .NET 10 LTS（`10.0.402` SDK，`net10.0-windows`）
- C# + WPF
- MSTest 4（仅测试环境依赖）
- Win32、SQLite 与本地文件系统将在对应功能阶段接入

## 项目结构

```text
src/
  LiangTu.App/          WPF 启动壳、组合根与后续 Windows 适配器
  LiangTu.Core/         可测试的领域逻辑与状态机，不依赖 WPF/Win32
tests/
  LiangTu.Core.Tests/   核心逻辑自动化测试
docs/
  architecture.md       架构边界与技术决策
  phase-0.md            阶段 0 环境记录与验收结果
```

## 本地构建

本机 SDK 位于 `D:\codex\.dotnet\dotnet.exe`。如果 `dotnet` 已在 `PATH` 中，可直接使用同名的 `dotnet` 命令。

```powershell
$dotnet = "D:\codex\.dotnet\dotnet.exe"
$env:DOTNET_CLI_HOME = "D:\codex\.dotnet-home"
$env:NUGET_PACKAGES = "D:\codex\.nuget\packages"

& $dotnet restore .\LiangTu.slnx --configfile .\NuGet.Config
& $dotnet build .\LiangTu.slnx --no-restore
& $dotnet test .\LiangTu.slnx --no-build --no-restore
& $dotnet run --project .\src\LiangTu.App\LiangTu.App.csproj --no-build --no-restore
```

## 阶段原则

每次只交付一个可验证的纵向切片。阶段 0 不提前实现后续功能；功能阶段必须同时覆盖关键失败路径、持久化行为和恢复逻辑。
