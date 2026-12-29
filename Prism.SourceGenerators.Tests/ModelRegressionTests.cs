using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Prism.SourceGenerators.Helpers;
using Xunit;

namespace Prism.SourceGenerators.Tests;

public class ModelRegressionTests
{
    [Fact]
    public void Empty_sequences_use_one_dictionary_key()
    {
        var keys = new HashSet<EquatableArray<string>> { default };
        var empty = ImmutableArray<string>.Empty.AsEquatableArray();
        Assert.Equal(default, empty);
        Assert.Contains(empty, keys);
        Assert.Equal(default(EquatableArray<string>).GetHashCode(), empty.GetHashCode());
    }

    [Fact]
    public void Case_arity_and_record_containers_survive_generation()
    {
        var result = GeneratorTestHarness.Run("""
            namespace @event;
            [BindableBase] public partial class Abc { }
            [BindableBase] public partial class ABC { }
            [BindableBase] public partial class Abc<T> { }
            [BindableBase] public partial class Abc_1 { }
            public partial record struct Container<T>
            {
                [BindableBase] public partial class @class { }
            }
            """);
        var hints = result.GeneratedSources.Select(s => s.HintName).ToArray();
        Assert.Equal(5, hints.Count(h => h.EndsWith(".BindableBase.g.cs", StringComparison.Ordinal)));
        Assert.Equal(hints.Length, hints.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
