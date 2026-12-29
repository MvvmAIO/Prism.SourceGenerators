using System.Linq;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Prism.SourceGenerators.Tests;

public sealed class HarnessTests
{
    [Fact]
    public void File_scoped_consumer_compiles_and_each_bad_binding_is_reported_once()
    {
        var output = GeneratorTestHarness.Run("""
            namespace Demo;
            [NavigationAware]
            public partial class Page
            {
                [FromNavigationParameter] public int First { get; set; }
                [FromNavigationParameter] public int Second { get; set; }
            }
            """);
        Assert.Empty(output.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        var warnings = output.Diagnostics.Where(d => d.Id == "PSG7007").ToArray();
        Assert.Equal(2, warnings.Length);
        Assert.NotEqual(warnings[0].Location.SourceSpan, warnings[1].Location.SourceSpan);
    }
}
