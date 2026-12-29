using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Models;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Prism.SourceGenerators;

/// <summary>
/// Roslyn syntax for <c>[BindableValidator]</c> companion partials.
/// </summary>
internal static class BindableValidatorSyntax
{
    private static readonly Lazy<ImmutableArray<MemberDeclarationSyntax>> Notifications = new(() => ParseNotificationMembers("?"));
    private static readonly Lazy<ImmutableArray<MemberDeclarationSyntax>> LegacyNotifications = new(() => ParseNotificationMembers(""));
    private static readonly Lazy<ImmutableArray<MemberDeclarationSyntax>> Validation = new(() => ParseValidationMembers("?"));
    private static readonly Lazy<ImmutableArray<MemberDeclarationSyntax>> LegacyValidation = new(() => ParseValidationMembers(""));

    public static CompilationUnitSyntax CreateCompilationUnit(BindableValidatorGenerationInfo info)
    {
        var notifications = info.Hierarchy.SupportsCSharp8 ? Notifications : LegacyNotifications;
        var validation = info.Hierarchy.SupportsCSharp8 ? Validation : LegacyValidation;
        return info.EmitMode switch
        {
            BindableValidatorEmitMode.InheritBindableValidator => CreateInherit(info.Hierarchy),
            BindableValidatorEmitMode.InlineFull => info.Hierarchy.GetCompilationUnit(
                BindableBaseSyntax.SelectMembers(notifications.Value, info.Changed).AddRange(validation.Value),
                CreateInterfaceBaseList(inpc: true, indei: true)),
            BindableValidatorEmitMode.InlineValidationOnly => info.Hierarchy.GetCompilationUnit(
                validation.Value,
                CreateInterfaceBaseList(inpc: false, indei: true)),
            _ => throw new ArgumentOutOfRangeException(nameof(info)),
        };
    }

    private static CompilationUnitSyntax CreateInherit(HierarchyInfo hierarchy)
    {
        BaseListSyntax baseList = BaseList(
            SingletonSeparatedList<BaseTypeSyntax>(
                SimpleBaseType(ParseTypeName("global::Prism.SourceGenerators.BindableValidator"))));

        return hierarchy.GetCompilationUnit(ImmutableArray<MemberDeclarationSyntax>.Empty, baseList);
    }

    private static BaseListSyntax CreateInterfaceBaseList(bool inpc, bool indei)
    {
        if (inpc && indei)
        {
            return BaseList(
                SeparatedList<BaseTypeSyntax>(
                    new SyntaxNodeOrToken[]
                    {
                        SimpleBaseType(ParseTypeName("global::System.ComponentModel.INotifyPropertyChanged")),
                        Token(SyntaxKind.CommaToken),
                        SimpleBaseType(ParseTypeName("global::System.ComponentModel.INotifyDataErrorInfo")),
                    }));
        }

        if (indei)
        {
            return BaseList(
                SingletonSeparatedList<BaseTypeSyntax>(
                    SimpleBaseType(ParseTypeName("global::System.ComponentModel.INotifyDataErrorInfo"))));
        }

        throw new ArgumentException("At least one interface must be requested.");
    }

    private static ImmutableArray<MemberDeclarationSyntax> ParseNotificationMembers(string nullable) =>
        ParseMembersFromClassBody(
            $$"""
            /// <inheritdoc cref="global::System.ComponentModel.INotifyPropertyChanged.PropertyChanged"/>
            public event global::System.ComponentModel.PropertyChangedEventHandler{{nullable}} PropertyChanged;

            protected bool SetProperty<T>(ref T storage, T value, [global::System.Runtime.CompilerServices.CallerMemberName] string{{nullable}} propertyName = null)
            {
                if (global::System.Collections.Generic.EqualityComparer<T>.Default.Equals(storage, value))
                {
                    return false;
                }

                storage = value;
                RaisePropertyChanged(propertyName);
                return true;
            }

            protected bool SetProperty<T>(ref T storage, T value, global::System.Action{{nullable}} onChanged, [global::System.Runtime.CompilerServices.CallerMemberName] string{{nullable}} propertyName = null)
            {
                if (global::System.Collections.Generic.EqualityComparer<T>.Default.Equals(storage, value))
                {
                    return false;
                }

                storage = value;
                onChanged?.Invoke();
                RaisePropertyChanged(propertyName);
                return true;
            }

            protected void RaisePropertyChanged([global::System.Runtime.CompilerServices.CallerMemberName] string{{nullable}} propertyName = null)
            {
                OnPropertyChanged(new global::System.ComponentModel.PropertyChangedEventArgs(propertyName));
            }

            protected virtual void OnPropertyChanged(global::System.ComponentModel.PropertyChangedEventArgs args)
            {
                PropertyChanged?.Invoke(this, args);
            }

            """);

    // Both inline modes must commit and notify in the same order as the Core validator.
    // All references are qualified so consumers need no implicit imports.
    private static ImmutableArray<MemberDeclarationSyntax> ParseValidationMembers(string nullable) =>
        ParseMembersFromClassBody(
            $$"""
            private global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<global::System.ComponentModel.DataAnnotations.ValidationResult>> __psg_errors =
                new global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<global::System.ComponentModel.DataAnnotations.ValidationResult>>();
            private int __psg_revision;
            private global::System.Collections.Generic.HashSet<string>{{nullable}} __psg_pendingErrorNotifications;

            private global::System.ComponentModel.DataAnnotations.ValidationContext __psg_ValidationContext =>
                new global::System.ComponentModel.DataAnnotations.ValidationContext(this);

            /// <inheritdoc cref="global::System.ComponentModel.INotifyDataErrorInfo.ErrorsChanged"/>
            public event global::System.EventHandler<global::System.ComponentModel.DataErrorsChangedEventArgs>{{nullable}} ErrorsChanged;

            public bool HasErrors => __psg_errors.Count != 0;

            public global::System.Collections.IEnumerable GetErrors(string{{nullable}} propertyName)
            {
                if (string.IsNullOrEmpty(propertyName))
                {
                    var snapshot = new global::System.Collections.Generic.List<global::System.ComponentModel.DataAnnotations.ValidationResult>();
                    foreach (var group in __psg_errors.Values)
                        snapshot.AddRange(group);
                    return snapshot.AsReadOnly();
                }

                if (__psg_errors.TryGetValue(propertyName, out var errors))
                    return errors.AsReadOnly();
                return global::System.Array.Empty<global::System.ComponentModel.DataAnnotations.ValidationResult>();
            }

            public void ValidateProperty(object{{nullable}} value, [global::System.Runtime.CompilerServices.CallerMemberName] string{{nullable}} propertyName = null)
            {
                if (propertyName is null)
                    throw new global::System.ArgumentNullException(nameof(propertyName));

                var context = __psg_ValidationContext;
                context.MemberName = propertyName;
                var property = GetType().GetProperty(propertyName);
                var display = property is null ? null : global::System.Attribute.GetCustomAttribute(
                    property, typeof(global::System.ComponentModel.DataAnnotations.DisplayAttribute))
                    as global::System.ComponentModel.DataAnnotations.DisplayAttribute;
                context.DisplayName = display?.GetName() ?? propertyName;

                var errors = new global::System.Collections.Generic.List<global::System.ComponentModel.DataAnnotations.ValidationResult>();
                if (global::System.ComponentModel.DataAnnotations.Validator.TryValidateProperty(value, context, errors))
                {
                    ClearErrors(propertyName);
                    return;
                }

                __psg_errors[propertyName] = errors;
                __psg_OnErrorsChanged(propertyName, ++__psg_revision);
            }

            public void ValidateAllProperties()
            {
                var results = new global::System.Collections.Generic.List<global::System.ComponentModel.DataAnnotations.ValidationResult>();
                global::System.ComponentModel.DataAnnotations.Validator.TryValidateObject(this, __psg_ValidationContext, results, true);
                var next = new global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<global::System.ComponentModel.DataAnnotations.ValidationResult>>();
                foreach (var result in results)
                {
                    foreach (string name in global::System.Linq.Enumerable.DefaultIfEmpty(result.MemberNames, string.Empty))
                    {
                        string key = name ?? string.Empty;
                        if (!next.TryGetValue(key, out var list))
                        {
                            list = new global::System.Collections.Generic.List<global::System.ComponentModel.DataAnnotations.ValidationResult>();
                            next.Add(key, list);
                        }
                        list.Add(result);
                    }
                }
                __psg_ReplaceErrors(next);
            }

            private void __psg_ReplaceErrors(global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<global::System.ComponentModel.DataAnnotations.ValidationResult>> next)
            {
                var changed = new global::System.Collections.Generic.HashSet<string>(__psg_errors.Keys);
                changed.UnionWith(next.Keys);
                // A nested batch takes over undelivered names. A single-property edit
                // invalidates only that name, so unrelated notifications still run.
                if (__psg_pendingErrorNotifications != null)
                    changed.UnionWith(__psg_pendingErrorNotifications);
                if (changed.Count == 0)
                    return;
                __psg_errors = next;
                __psg_pendingErrorNotifications = changed;
                ++__psg_revision;
                var keys = new string[changed.Count];
                changed.CopyTo(keys);
                try
                {
                    foreach (string key in keys)
                    {
                        if (!global::System.Object.ReferenceEquals(__psg_pendingErrorNotifications, changed))
                            break;
                        if (changed.Contains(key))
                            __psg_OnErrorsChanged(key, __psg_revision);
                    }
                }
                finally
                {
                    if (global::System.Object.ReferenceEquals(__psg_pendingErrorNotifications, changed))
                        __psg_pendingErrorNotifications = null;
                }
            }

            public void ClearAllErrors()
            {
                if (HasErrors)
                    __psg_ReplaceErrors(new global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.List<global::System.ComponentModel.DataAnnotations.ValidationResult>>());
            }

            public void ClearErrors(string{{nullable}} propertyName = null)
            {
                if (propertyName is null)
                {
                    ClearAllErrors();
                    return;
                }

                if (__psg_errors.Remove(propertyName))
                    __psg_OnErrorsChanged(propertyName, ++__psg_revision);
            }

            private void __psg_OnErrorsChanged(string propertyName, int batch)
            {
                __psg_pendingErrorNotifications?.Remove(propertyName);
                ErrorsChanged?.Invoke(this, new global::System.ComponentModel.DataErrorsChangedEventArgs(propertyName));
                if (batch == __psg_revision)
                    RaisePropertyChanged(nameof(HasErrors));
            }
            """);

    private static ImmutableArray<MemberDeclarationSyntax> ParseMembersFromClassBody(string classBodyMembers)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        string wrapped =
            """
            #nullable enable
            partial class __PsgBindableValidatorTemplate
            {
            """ + classBodyMembers + """
            }
            """;

        SyntaxTree tree = CSharpSyntaxTree.ParseText(wrapped, options);
        ClassDeclarationSyntax cls = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First();
        return ImmutableArray.CreateRange(cls.Members);
    }
}
