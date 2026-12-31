; Shipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

## Release 0.8.3

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PSG0009 | Prism.SourceGenerators | Error | Containing type must be partial
PSG1003 | Prism.SourceGenerators | Error | Invalid or conflicting command name, including notification members and hooks
PSG1004 | Prism.SourceGenerators | Error | Invalid timeout or cancellation configuration
PSG1005 | Prism.SourceGenerators | Error | Non-nullable value type parameter on a synchronous DelegateCommand
PSG1006 | Prism.SourceGenerators | Warning | Unconstrained synchronous command parameter may be a non-nullable value type
PSG4003 | Prism.SourceGenerators | Error | Named scoped registration is unavailable
PSG4004 | Prism.SourceGenerators | Error | Duplicate navigation/dialog view key or duplicate window key
PSG4005 | Prism.SourceGenerators | Error | Open or inaccessible registration type
PSG4006 | Prism.SourceGenerators | Error | Incompatible dialog view model or window
PSG4007 | Prism.SourceGenerators | Error | Required Prism registration API unavailable
PSG4008 | Prism.SourceGenerators | Error | Required ViewModelType is missing
PSG5002 | Prism.SourceGenerators | Error | Unsupported partial property shape or language version
PSG5003 | Prism.SourceGenerators | Warning | Validation requires a public getter
PSG5004 | Prism.SourceGenerators | Error | Incompatible notification or validation member
PSG5005 | Prism.SourceGenerators | Error | Invalid or conflicting observable property name, including notification members and hooks
PSG5006 | Prism.SourceGenerators | Warning | Invalid notification target
PSG5007 | Prism.SourceGenerators | Warning | Attribute cannot be forwarded
PSG7009 | Prism.SourceGenerators | Error | Missing Prism navigation API
PSG7010 | Prism.SourceGenerators | Error | Invalid navigation target path
PSG7011 | Prism.SourceGenerators | Warning | Inaccessible, hidden or unwritable binding
PSG7106 | Prism.SourceGenerators | Error | Missing Prism dialog API
PSG7107 | Prism.SourceGenerators | Error | Incompatible dialog title

## Release 0.8.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PSG7006 | Prism.SourceGenerators | Error | [FromNavigationParameter] can only be applied to fields or properties
PSG7007 | Prism.SourceGenerators | Warning | [FromNavigationParameter] requires [ObservableProperty]
PSG7008 | Prism.SourceGenerators | Error | [FromNavigationParameter] key cannot be empty
PSG7103 | Prism.SourceGenerators | Error | [FromDialogParameter] can only be applied to fields or properties
PSG7104 | Prism.SourceGenerators | Warning | [FromDialogParameter] requires [ObservableProperty]
PSG7105 | Prism.SourceGenerators | Error | [FromDialogParameter] key cannot be empty

## Release 0.7.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PSG7001 | Prism.SourceGenerators | Error | IRegionManager member not found
PSG7002 | Prism.SourceGenerators | Error | Region is required for [NavigateCommand]
PSG7003 | Prism.SourceGenerators | Error | Target is required for [NavigateCommand]
PSG7004 | Prism.SourceGenerators | Error | [NavigateOnChanged] requires [ObservableProperty]
PSG7005 | Prism.SourceGenerators | Error | TargetMember is required for [NavigateOnChanged]
PSG7101 | Prism.SourceGenerators | Error | IDialogService member not found
PSG7102 | Prism.SourceGenerators | Error | Name is required for [ShowDialogCommand]

## Release 0.6.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PSG0007 | Prism.SourceGenerators | Error | Class with [NavigationAware] must be partial
PSG0008 | Prism.SourceGenerators | Error | Class with [DialogAware] must be partial
PSG6001 | Prism.SourceGenerators | Info | Use partial property for [ObservableProperty] (C# 13+)

## Release 0.4.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PSG0005 | Prism.SourceGenerators | Error | Class with [BindableValidator] must be partial
PSG0006 | Prism.SourceGenerators | Error | [BindableValidator] is only supported on classes
PSG5001 | Prism.SourceGenerators | Warning | [NotifyDataErrorInfo] requires BindableValidator base type

## Release 0.3.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PSG2005 | Prism.SourceGenerators | Warning | [NotifyCanExecuteChangedFor] command not found
PSG2006 | Prism.SourceGenerators | Warning | CanExecute member has incompatible signature
PSG4001 | Prism.SourceGenerators | Warning | ServiceType is not assignable from implementation type
PSG4002 | Prism.SourceGenerators | Warning | ViewModelType could not be resolved

## Release 0.1.6

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PSG3002 | Prism.SourceGenerators | Error | AsyncDelegateCommand package required for Prism prior to 9.0

## Release 0.1.2

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PSG0001 | Prism.SourceGenerators | Error | Class with [ObservableProperty] members must be partial
PSG0002 | Prism.SourceGenerators | Error | Class with command generation attribute must be partial
PSG0003 | Prism.SourceGenerators | Error | Property with [ObservableProperty] must be partial
PSG0004 | Prism.SourceGenerators | Error | Class with [BindableBase] must be partial
PSG1001 | Prism.SourceGenerators | Error | Invalid [DelegateCommand] method signature
PSG1002 | Prism.SourceGenerators | Error | Invalid [AsyncDelegateCommand] method signature
PSG2001 | Prism.SourceGenerators | Warning | Catch handler not found
PSG2002 | Prism.SourceGenerators | Warning | Catch handler has incompatible signature
PSG2003 | Prism.SourceGenerators | Warning | CanExecute member not found
PSG2004 | Prism.SourceGenerators | Warning | Observed property not found
