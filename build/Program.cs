using System.IO;
using System.Linq;
using System;

using Nuke.Common;
using Nuke.Common.CI;
using Nuke.Common.Execution;
using Nuke.Common.IO;
using Nuke.Common.Tooling;
using Nuke.Common.Tools.DotNet;
using Nuke.Common.Utilities.Collections;

using static Nuke.Common.Tools.DotNet.DotNetTasks;

[ShutdownDotNetAfterServerBuild]
[UnsetVisualStudioEnvironmentVariables]
sealed class Build : NukeBuild
{
    [Parameter("Build configuration (Debug/Release)")]
    string Configuration { get; set; } = IsLocalBuild ? "Debug" : "Release";

    [Parameter("Package version override (for release/tag builds)")]
    string? Version { get; set; } = Environment.GetEnvironmentVariable("VERSION");

    AbsolutePath Root => RootDirectory;
    AbsolutePath SolutionFile => Root / "Prism.SourceGenerators.slnx";
    AbsolutePath PackageProject => Root / "Prism.SourceGenerators.Package" / "Prism.SourceGenerators.Package.csproj";
    AbsolutePath BclCommandsProject => Root / "Prism.Bcl.Commands" / "Prism.Bcl.Commands.csproj";
    AbsolutePath TestResultsDirectory => Root / "TestResults";

    public static int Main()
    {
        int result = Execute<Build>(x => x.Ci);
        // NUKE writes the tracked schema with platform-specific newlines.
        string schema = Path.Combine(RootDirectory, ".nuke", "build.schema.json");
        if (OperatingSystem.IsWindows() && File.Exists(schema))
        {
            string text = File.ReadAllText(schema);
            if (text.Contains("\r\n", StringComparison.Ordinal))
                File.WriteAllText(schema, text.ReplaceLineEndings("\n"));
        }
        return result;
    }

    Target Clean => _ => _
        .Executes(() =>
        {
            if (Directory.Exists(TestResultsDirectory))
            {
                Directory.Delete(TestResultsDirectory, recursive: true);
            }

            Directory.CreateDirectory(TestResultsDirectory);
        });

    Target Restore => _ => _
        .DependsOn(Clean)
        .Executes(() =>
        {
            DotNetRestore(s => s
                .SetProjectFile(SolutionFile));
        });

    Target Compile => _ => _
        .DependsOn(Restore)
        .Executes(() =>
        {
            DotNetBuild(s => s
                .SetProjectFile(SolutionFile)
                .SetConfiguration(Configuration)
                .EnableNoRestore()
                .When(_ => !string.IsNullOrWhiteSpace(Version), settings => settings.SetProperty("Version", Version!))
                .SetProperty("TreatWarningsAsErrors", "true"));
        });

    Target Test => _ => _
        .DependsOn(Compile)
        .Executes(() =>
        {
            // Derive the list from the solution so new suites get a distinct archive.
            var projects = System.Xml.Linq.XDocument.Load(SolutionFile).Descendants("Project")
                .Select(p => (string)p.Attribute("Path")!)
                .Where(path => path.Contains(".Tests", StringComparison.Ordinal))
                .ToArray();
            if (projects.Length == 0)
                throw new InvalidOperationException("No test projects in the solution.");

            foreach (string project in projects)
            {
                string file = Path.GetFileNameWithoutExtension(project) + ".trx";
                DotNetTest(s => s
                    .SetProjectFile(Root / project)
                    .SetConfiguration(Configuration)
                    .EnableNoBuild()
                    .SetResultsDirectory(TestResultsDirectory)
                    .SetLoggers($"trx;LogFileName={file}"));
                var result = System.Xml.Linq.XDocument.Load(TestResultsDirectory / file);
                var counters = result.Descendants().Single(x => x.Name.LocalName == "Counters");
                if ((int?)counters.Attribute("total") is not > 0 || (int?)counters.Attribute("passed") is not > 0)
                    throw new InvalidOperationException($"No tests passed for {project}.");
            }
        });

    Target Pack => _ => _
        .DependsOn(Test)
        .Executes(() =>
        {
            DotNetPack(s =>
            {
                s = s
                    .SetProject(PackageProject)
                    .SetConfiguration(Configuration)
                    .EnableNoBuild()
                    .SetProperty("ContinuousIntegrationBuild", "true");

                if (!string.IsNullOrWhiteSpace(Version))
                {
                    s = s.SetVersion(Version);
                }

                return s;
            });

            DotNetPack(s =>
            {
                s = s
                    .SetProject(BclCommandsProject)
                    .SetConfiguration(Configuration)
                    .EnableNoBuild()
                    .SetProperty("ContinuousIntegrationBuild", "true");

                if (!string.IsNullOrWhiteSpace(Version))
                {
                    s = s.SetVersion(Version);
                }

                return s;
            });
        });

    Target Ci => _ => _
        .DependsOn(Test);
}

