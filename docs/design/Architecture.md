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

## 增量边界与批量编辑

共享代码在 4.12 和 5.0 宿主为模型投影添加 `Prism.*` 跟踪名。4.0.1 和 4.3.1 的 `Track` 直接返回输入。名称只用于测试和分析。语义提取中的语法引用查找接收宿主的取消令牌，长循环在每轮检查取消。注册管线的缓存契约见 [Register](Register.md)。

`MakePartialCodeFixProvider` 按等价键区分类型和属性。类型批处理先在每份原始语法树中找出目标及祖先，按节点去重后用一次 `ReplaceNodes` 重写。回调修改已重写的子树，保留同级修改、注释和指令。属性仍使用原有适用性检查及批处理。Document、Project、Solution 三种范围都由工作区测试覆盖。

仅对不可重复的类特性，`OwnsDeclaration` 使用首个同类型特性的语法树和跨度选定唯一输出声明。两个文件重复标注时仍由编译器报 CS0579。此规则不用于可重复注册或命令。

两个包直接打包时使用 `0.0.0-local`，Core 和四档分析器的 ProductVersion 与包一致。显式 `-p:Version` 仍优先。分发前应指定唯一版本，避免本地 NuGet 缓存重用同版本旧包。
