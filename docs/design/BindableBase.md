# Design Doc: BindableBase

## 概述

`BindableBaseGenerator` 为无 `BindableBase` 基类的 partial 类型生成 INPC 基础设施。

## 实现概览

- `BindableBaseGenerator.cs`
- 与 `PropertyChangingGenerator` 协调 `INotifyPropertyChanging`

## API 与契约

`[BindableBase]` 于未继承 `Prism.Mvvm.BindableBase` 的 **partial class** 或 **partial record class**：生成 `INotifyPropertyChanged`、`SetProperty`、`RaisePropertyChanged` 与 `OnPropertyChanged`。若基类已负责通知（包括同轮带 `[BindableBase]` 的父类），派生类复用该事件与方法。现有的兼容公开字段式事件由生成的辅助方法直接触发。密封类采用私有非虚方法，可继承类保留受保护的虚拟事件钩子。

`PropertyChangingGenerator` 为每个类型选择一个生成入口。由 `[BindableBase]` 生成的通知类型负责自己的伴随文件，其余观察属性选择首个带特性的成员作为入口。每个类型独立输出，无需聚合整个编译的候选集合。

在 C# 7.3 下，生成的 `PropertyChanged`、`PropertyChanging` 事件及 `SetProperty`、`RaisePropertyChanged`、`RaisePropertyChanging` 方法签名省略可空引用类型标注。C# 8 及更高版本的生成文件发出 `#nullable enable` 并为这些签名添加可空引用类型标注。

### 诊断

| ID | 说明 |
|----|------|
| PSG0004 | 类非 partial |
| PSG5004 | 已有成员不能满足通知或验证助手的可见性与签名要求 |

### 不变量

- 始终考虑 `INotifyPropertyChanging`；可通过 `FeatureSwitches` 关闭运行时行为。

## 参考

- `Prism.SourceGenerators.Integration.Tests/ObservableRegressionTests.cs`

## 共享成员的所有权

生成器和 PropertyChanging 伴随文件共享 BindableBaseMetadataExtractor 的声明选择。跨文件重复特性不再产生第二个相同 hint。合成的 SetProperty、事件、Raise 和 On 方法参与属性及命令命名检查。缺少 partial 的嵌套类型按文档合并修复，见 [Architecture](Architecture.md)。
