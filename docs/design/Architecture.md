# Design Doc: 架构与打包

> **关联 ADR**：[ADR-001](../adr/ADR-001-multi-roslyn-analyzer-layout.md)、[ADR-002](../adr/ADR-002-shared-project-shproj.md)、[ADR-003](../adr/ADR-003-bcl-commands-split-package.md)

## 概述

本仓库产出两个 NuGet 包的分析器与特性布局，以及测试/CI 如何固定 Roslyn 版本。

## 项目划分

| 项目 | 产出 |
|------|------|
| `Prism.SourceGenerators/`（共享项） | 生成器 C# 源码 |
| `Roslyn4001` … `Roslyn5000` | 各 API 带的 `Prism.SourceGenerators.dll` |
| `Prism.SourceGenerators.Core` | `MvvmAIO.Prism.Core.dll` → `lib/netstandard2.0` |
| `Prism.SourceGenerators.Package` | 元包 + targets |
| `Prism.Bcl.Commands` | 独立 async 命令包 |

## MSBuild 选择 Roslyn 目录

SDK 根据编译器兼容性选择一份 `roslyn4.0`、`roslyn4.3`、`roslyn4.12` 或 `roslyn5.0` 分析器。导入开关关闭、存在本地分析器项目或仅间接依赖时，targets 只移除本包的分析器。Core 作为运行时依赖传递，显式 Core 引用优先。

本地 `ProjectReference` 生成器时设 `MvvmAIOPrismSourceGeneratorsImportAnalyzers=false` 避免重复 analyzer。

## Dependabot 策略

忽略：`Prism.Core`、`Microsoft.CodeAnalysis.*`、`Microsoft.Bcl.AsyncInterfaces`。`PolyfillVersion` 与 `PrismSourceGeneratorsTestsRoslynVersion` 在 `Directory.Build.props` 集中维护。

## 构建与发布

- `Prism.Bcl.Commands` 使用 .NET SDK 内置的 Source Link，避免把 `System.IO.Hashing` 作为构建依赖引入 `net8.0`。
- 两个包由同一个 [Trusted Publishing 工作流](../PUBLISHING.md) 发布。

## 参考

- [wiki/Architecture.md](../../wiki/Architecture.md)（Wiki 同步副本）
- [DEVELOPMENT.md](../DEVELOPMENT.md)
