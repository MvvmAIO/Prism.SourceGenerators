; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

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
