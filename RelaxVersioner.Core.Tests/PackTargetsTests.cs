////////////////////////////////////////////////////////////////////////////////////////
//
// RelaxVersioner - Git tag/branch based, full-automatic version generator.
// Copyright (c) Kouji Matsui (@kozy_kekyo, @kekyo@mi.kekyo.net)
//
// Licensed under Apache-v2: https://opensource.org/licenses/Apache-2.0
//
////////////////////////////////////////////////////////////////////////////////////////

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

using NUnit.Framework;

namespace RelaxVersioner;

[NonParallelizable]
public sealed class PackTargetsTests
{
    private static readonly SemaphoreSlim tasksAssemblyLock = new(1, 1);
    private static readonly SemaphoreSlim toolingAssemblyLock = new(1, 1);
    private static string? tasksAssemblyPath;
    private static string? toolingAssemblyPath;

#if NET8_0
    /// <summary>Uses the SDK's tools when available and the .NET 10 tools otherwise.</summary>
    /// <param name="sdk">The framework requested by the SDK.</param>
    /// <param name="expected">The framework of the selected tools.</param>
    /// <returns>The asynchronous test.</returns>
    [TestCase("net11.0", "net11.0")]
    [TestCase("net99.0", "net10.0")]
    public async Task RelaxVersionerPackPrepare_SelectsInstalledTools(string sdk, string expected)
    {
        var root = GetRepositoryRoot();
        var tasksPath = await EnsureTasksAssemblyPathAsync(root);
        var temp = Directory.CreateTempSubdirectory("RelaxVersionerTools_");
        try
        {
            temp.CreateSubdirectory("tools/net10.0");
            temp.CreateSubdirectory("tools/net11.0");
            await File.WriteAllTextAsync(
                Path.Combine(temp.FullName, "Probe.proj"),
                $$"""
                <Project>
                  <Import Project="{{EscapePath(Path.Combine(root, "RelaxVersioner", "build", "RelaxVersioner.props"))}}" />
                  <PropertyGroup>
                    <_RVB_ScriptBaseDir>$(MSBuildProjectDirectory)/build</_RVB_ScriptBaseDir>
                    <_RVB_MSBuildTaskPath>{{EscapePath(tasksPath)}}</_RVB_MSBuildTaskPath>
                    <MicrosoftNETBuildTasksTFM>{{sdk}}</MicrosoftNETBuildTasksTFM>
                  </PropertyGroup>
                  <Import Project="{{EscapePath(Path.Combine(root, "RelaxVersioner", "build", "RelaxVersioner.targets"))}}" />
                </Project>
                """);

            var directory = await TestUtilities.RunCommandWithOutputAsync(
                "dotnet", temp.FullName,
                "msbuild Probe.proj -t:RelaxVersionerPackPrepare -getProperty:RelaxVersionerToolingDir -nr:false");
            Assert.That(directory.Trim(), Is.EqualTo(Path.Combine(temp.FullName, "tools", expected)));
        }
        finally
        {
            temp.Delete(true);
        }
    }

    /// <summary>Checks release notes at build time and in packages with and without a custom nuspec.</summary>
    /// <param name="target">The build or pack command to run.</param>
    /// <param name="normalize">Whether to normalize line endings, or null to use the default.</param>
    /// <param name="notes">The release notes supplied by the project, if any.</param>
    /// <returns>The asynchronous test.</returns>
    [TestCase("Build", null, null)]
    [TestCase("Build", false, null)]
    [TestCase("Build", true, "Project notes")]
    [TestCase("Pack", true, null)]
    [TestCase("PackNuspec", null, null)]
    [TestCase("PackNuspec", false, null)]
    [TestCase("PackNuspec", true, "Project & <notes>")]
    public async Task ReleaseNotes_UseCommitMessageUnlessSpecified(string target, bool? normalize, string? notes)
    {
        const string message = "First\nsecond\n\nA & B < C; D = E\r\nLast\rline\n";
        const string normalized = "First\r\nsecond\r\n\r\nA & B < C; D = E\r\nLast\r\nline\r\n";

        var root = GetRepositoryRoot();
        var tasksPath = await EnsureTasksAssemblyPathAsync(root);
        var toolingPath = await EnsureToolingAssemblyPathAsync(root);
        var temp = Directory.CreateTempSubdirectory("RelaxVersionerNotes_");
        try
        {
            await InitializeProjectRepositoryAsync(temp.FullName);

            var flag = normalize.HasValue ? new XElement("RelaxVersionerNormalizeCommitMessageLineEndings", normalize) : null;
            var releaseNotes = notes != null ? new XElement("PackageReleaseNotes", notes) : null;
            await File.WriteAllTextAsync(Path.Combine(temp.FullName, "Probe.csproj"),
                $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <Import Project="{{EscapePath(Path.Combine(root, "RelaxVersioner", "build", "RelaxVersioner.props"))}}" />
                  <PropertyGroup>
                    <TargetFramework>net8.0</TargetFramework>
                    <_RVB_MSBuildTaskPath>{{EscapePath(tasksPath)}}</_RVB_MSBuildTaskPath>
                    <RelaxVersionerToolingDir>{{EscapePath(Path.GetDirectoryName(toolingPath)!)}}</RelaxVersionerToolingDir>
                    <RelaxVersionerToolingPath>{{EscapePath(toolingPath)}}</RelaxVersionerToolingPath>
                    <RelaxVersionerCheckWorkingDirectoryStatus>false</RelaxVersionerCheckWorkingDirectoryStatus>
                    <PackageOutputPath>packages</PackageOutputPath>
                    <NoPackageAnalysis>true</NoPackageAnalysis>
                    {{flag}}
                    {{releaseNotes}}
                  </PropertyGroup>
                  <Import Project="{{EscapePath(Path.Combine(root, "RelaxVersioner", "build", "RelaxVersioner.targets"))}}" />
                </Project>
                """);
            await File.WriteAllTextAsync(Path.Combine(temp.FullName, "Probe.nuspec"),
                """
                <package>
                  <metadata>
                    <id>Probe</id>
                    <version>$PackageVersion$</version>
                    <authors>Test</authors>
                    <description>Release notes test</description>
                    <releaseNotes>$PackageReleaseNotes$</releaseNotes>
                  </metadata>
                  <files><file src="Program.cs" target="tools" /></files>
                </package>
                """);

            if (target == "Pack")
            {
                // Leave the previous result in obj, then amend only the message before packing.
                await TestUtilities.RunCommandAsync("dotnet", temp.FullName,
                    "msbuild Probe.csproj -t:RelaxVersionerBeforeCompile -nr:false");
            }
            await File.WriteAllTextAsync(Path.Combine(temp.FullName, ".git", "message"), message);
            await TestUtilities.RunGitCommandAsync(temp.FullName, "commit --amend --cleanup=verbatim -F .git/message");

            var options = target switch
            {
                "Build" => "-t:RelaxVersionerBeforeCompile",
                "Pack" => "-t:Pack -restore",
                "PackNuspec" => "-t:Pack -restore -p:NoBuild=true -p:NuspecFile=Probe.nuspec",
                _ => throw new ArgumentException(nameof(target)),
            };
            var output = await TestUtilities.RunCommandWithOutputAsync(
                "dotnet", temp.FullName,
                $"msbuild Probe.csproj {options} -getProperty:PackageReleaseNotes,RelaxVersionerResultPath -nr:false");
            using var report = JsonDocument.Parse(output);
            var properties = report.RootElement.GetProperty("Properties");
            var result = XElement.Load(properties.GetProperty("RelaxVersionerResultPath").GetString()!);
            Assert.That(result.Element("Message")?.Value, Is.EqualTo(message));
            Assert.That(properties.GetProperty("PackageReleaseNotes").GetString(),
                Is.EqualTo(notes ?? (normalize == false ? message : normalized)));

            if (target != "Build")
            {
                var package = Directory.GetFiles(Path.Combine(temp.FullName, "packages"), "*.nupkg").Single();
                using var archive = ZipFile.OpenRead(package);
                using var stream = archive.GetEntry("Probe.nuspec")!.Open();
                var nuspec = XElement.Load(stream);
                var packagedNotes = nuspec.Descendants(nuspec.Name.Namespace + "releaseNotes").Single().Value;
                Assert.That(packagedNotes, Is.EqualTo(notes ?? "First\nsecond\n\nA & B < C; D = E\nLast\nline"));
            }
        }
        finally
        {
            temp.Delete(true);
        }
    }
#endif

    [Test]
    public async Task RelaxVersionerBeforeCompile_SelectiveMode_UsesGlobalPropertiesWithoutLegacyDump()
    {
#if !NET8_0
        Assert.Ignore("This integration test runs once on net8.0.");
#else
        var repositoryRoot = GetRepositoryRoot();
        var builtTasksAssemblyPath = await EnsureTasksAssemblyPathAsync(repositoryRoot);
        var builtToolingAssemblyPath = await EnsureToolingAssemblyPathAsync(repositoryRoot);
        var builtToolingDirectoryPath = Path.GetDirectoryName(builtToolingAssemblyPath)!;
        var tempPath = Path.Combine(
            Path.GetTempPath(),
            $"RelaxVersionerSelectiveTargetsTest_{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(tempPath);
            await InitializeProjectRepositoryAsync(tempPath);
            await File.WriteAllTextAsync(
                Path.Combine(tempPath, "RelaxVersioner.rules"),
                """
                <RelaxVersioner>
                  <WriterRules>
                    <Language>C#</Language>
                    <Import>System.Reflection</Import>
                    <Rule name="AssemblyMetadata" key="RequestMarker">{RequestMarker}</Rule>
                  </WriterRules>
                </RelaxVersioner>
                """);

            var projectPath = Path.Combine(tempPath, "SelectiveProbe.csproj");
            await File.WriteAllTextAsync(
                projectPath,
                $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <Import Project="{{EscapePath(Path.Combine(repositoryRoot, "RelaxVersioner", "build", "RelaxVersioner.props"))}}" />

                  <PropertyGroup>
                    <TargetFramework>net8.0</TargetFramework>
                    <_RVB_MSBuildTaskPath>{{EscapePath(builtTasksAssemblyPath)}}</_RVB_MSBuildTaskPath>
                    <RelaxVersionerToolingRuntimeName>dotnet </RelaxVersionerToolingRuntimeName>
                    <RelaxVersionerToolingDir>{{EscapePath(builtToolingDirectoryPath)}}</RelaxVersionerToolingDir>
                    <RelaxVersionerToolingPath>{{EscapePath(builtToolingAssemblyPath)}}</RelaxVersionerToolingPath>
                    <RelaxVersionerPropertyCollectionMode>Selective</RelaxVersionerPropertyCollectionMode>
                    <RelaxVersionerCheckWorkingDirectoryStatus>false</RelaxVersionerCheckWorkingDirectoryStatus>
                  </PropertyGroup>

                  <Import Project="{{EscapePath(Path.Combine(repositoryRoot, "RelaxVersioner", "build", "RelaxVersioner.targets"))}}" />
                </Project>
                """);

            await TestUtilities.RunCommandAsync(
                "dotnet",
                tempPath,
                $"build \"{projectPath}\" -p:RequestMarker=alpha -nr:false");

            var generatedPath = Path.Combine(
                tempPath,
                "obj",
                "Debug",
                "net8.0",
                "RelaxVersioner_Metadata.cs");
            var propertiesPath = Path.Combine(
                tempPath,
                "obj",
                "Debug",
                "net8.0",
                "RelaxVersioner_Properties.xml");
            var generatedContent = await File.ReadAllTextAsync(generatedPath);

            Assert.Multiple(() =>
            {
                Assert.That(File.Exists(generatedPath), Is.True);
                Assert.That(File.Exists(propertiesPath), Is.False,
                    "Selective mode should not produce the legacy properties dump.");
                Assert.That(generatedContent, Does.Contain("RequestMarker"));
                Assert.That(generatedContent, Does.Contain("alpha"));
            });
        }
        finally
        {
            if (Directory.Exists(tempPath))
            {
                try { Directory.Delete(tempPath, true); } catch { }
            }
        }
#endif
    }

    [Test]
    public async Task RelaxVersionerBeforeCompile_CompareMode_PreservesLegacyDump()
    {
#if !NET8_0
        Assert.Ignore("This integration test runs once on net8.0.");
#else
        var repositoryRoot = GetRepositoryRoot();
        var builtTasksAssemblyPath = await EnsureTasksAssemblyPathAsync(repositoryRoot);
        var builtToolingAssemblyPath = await EnsureToolingAssemblyPathAsync(repositoryRoot);
        var builtToolingDirectoryPath = Path.GetDirectoryName(builtToolingAssemblyPath)!;
        var tempPath = Path.Combine(
            Path.GetTempPath(),
            $"RelaxVersionerCompareTargetsTest_{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(tempPath);
            await InitializeProjectRepositoryAsync(tempPath);
            await File.WriteAllTextAsync(
                Path.Combine(tempPath, "RelaxVersioner.rules"),
                """
                <RelaxVersioner>
                  <WriterRules>
                    <Language>C#</Language>
                    <Import>System.Reflection</Import>
                    <Rule name="AssemblyMetadata" key="RequestMarker">{RequestMarker}</Rule>
                  </WriterRules>
                </RelaxVersioner>
                """);

            var projectPath = Path.Combine(tempPath, "CompareProbe.csproj");
            await File.WriteAllTextAsync(
                projectPath,
                $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <Import Project="{{EscapePath(Path.Combine(repositoryRoot, "RelaxVersioner", "build", "RelaxVersioner.props"))}}" />

                  <PropertyGroup>
                    <TargetFramework>net8.0</TargetFramework>
                    <_RVB_MSBuildTaskPath>{{EscapePath(builtTasksAssemblyPath)}}</_RVB_MSBuildTaskPath>
                    <RelaxVersionerToolingRuntimeName>dotnet </RelaxVersionerToolingRuntimeName>
                    <RelaxVersionerToolingDir>{{EscapePath(builtToolingDirectoryPath)}}</RelaxVersionerToolingDir>
                    <RelaxVersionerToolingPath>{{EscapePath(builtToolingAssemblyPath)}}</RelaxVersionerToolingPath>
                    <RelaxVersionerPropertyCollectionMode>Compare</RelaxVersionerPropertyCollectionMode>
                    <RelaxVersionerCheckWorkingDirectoryStatus>false</RelaxVersionerCheckWorkingDirectoryStatus>
                  </PropertyGroup>

                  <Import Project="{{EscapePath(Path.Combine(repositoryRoot, "RelaxVersioner", "build", "RelaxVersioner.targets"))}}" />
                </Project>
                """);

            await TestUtilities.RunCommandAsync(
                "dotnet",
                tempPath,
                $"build \"{projectPath}\" -p:RequestMarker=beta -nr:false");

            var generatedPath = Path.Combine(
                tempPath,
                "obj",
                "Debug",
                "net8.0",
                "RelaxVersioner_Metadata.cs");
            var propertiesPath = Path.Combine(
                tempPath,
                "obj",
                "Debug",
                "net8.0",
                "RelaxVersioner_Properties.xml");
            var generatedContent = await File.ReadAllTextAsync(generatedPath);

            Assert.Multiple(() =>
            {
                Assert.That(File.Exists(generatedPath), Is.True);
                Assert.That(File.Exists(propertiesPath), Is.True,
                    "Compare mode should keep the legacy properties dump for actual formatting.");
                Assert.That(generatedContent, Does.Contain("RequestMarker"));
                Assert.That(generatedContent, Does.Contain("beta"));
            });
        }
        finally
        {
            if (Directory.Exists(tempPath))
            {
                try { Directory.Delete(tempPath, true); } catch { }
            }
        }
#endif
    }

    [Test]
    public async Task RelaxVersionerPackPrepare_UsesUniqueWorkspacePerBuildRequest()
    {
#if !NET8_0
        Assert.Ignore("This integration test runs once on net8.0.");
#else

        var repositoryRoot = GetRepositoryRoot();
        var builtTasksAssemblyPath = await EnsureTasksAssemblyPathAsync(repositoryRoot);
        var tempPath = Path.Combine(
            Path.GetTempPath(),
            $"RelaxVersionerPackTargetsTest_{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(tempPath);

            var projectPath = Path.Combine(tempPath, "PackWorkspaceProbe.csproj");
            await File.WriteAllTextAsync(
                projectPath,
                $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <Import Project="{{EscapePath(Path.Combine(repositoryRoot, "RelaxVersioner", "build", "RelaxVersioner.props"))}}" />

                  <PropertyGroup>
                    <TargetFramework>net8.0</TargetFramework>
                    <IsPackable>true</IsPackable>
                    <_RVB_MSBuildTaskPath>{{EscapePath(builtTasksAssemblyPath)}}</_RVB_MSBuildTaskPath>
                  </PropertyGroup>

                  <Import Project="{{EscapePath(Path.Combine(repositoryRoot, "RelaxVersioner", "build", "RelaxVersioner.targets"))}}" />

                  <Target Name="CapturePackWorkspace" DependsOnTargets="RelaxVersionerPackPrepare">
                    <WriteLinesToFile
                      File="$(BaseIntermediateOutputPath)$(RequestMarker).log"
                      Lines="$(RelaxVersionerPropertiesPath)"
                      Overwrite="true" />
                  </Target>

                  <Target Name="RunParallelPackLikeRequests">
                    <ItemGroup>
                      <_PackRequests Include="$(MSBuildProjectFullPath)" AdditionalProperties="RequestMarker=first" />
                      <_PackRequests Include="$(MSBuildProjectFullPath)" AdditionalProperties="RequestMarker=second" />
                    </ItemGroup>

                    <MSBuild
                      Projects="@(_PackRequests)"
                      Targets="CapturePackWorkspace"
                      BuildInParallel="true" />
                  </Target>
                </Project>
                """);

            await TestUtilities.RunCommandAsync(
                "dotnet",
                tempPath,
                $"msbuild \"{projectPath}\" -t:RunParallelPackLikeRequests -m:2 -nr:false");

            var firstPath = (await File.ReadAllTextAsync(Path.Combine(tempPath, "obj", "first.log"))).Trim();
            var secondPath = (await File.ReadAllTextAsync(Path.Combine(tempPath, "obj", "second.log"))).Trim();
            var legacyPackPath = Path.GetFullPath(
                Path.Combine(tempPath, "obj", "Debug", "RelaxVersioner_Properties.xml"));

            Assert.Multiple(() =>
            {
                Assert.That(firstPath, Is.Not.Empty);
                Assert.That(secondPath, Is.Not.Empty);
                Assert.That(firstPath, Is.Not.EqualTo(secondPath),
                    "Pack-like requests should not share the same properties path.");
                Assert.That(firstPath, Does.Contain("RelaxVersioner_Pack"));
                Assert.That(secondPath, Does.Contain("RelaxVersioner_Pack"));
                Assert.That(firstPath, Does.EndWith("RelaxVersioner_Properties.xml"));
                Assert.That(secondPath, Does.EndWith("RelaxVersioner_Properties.xml"));
                Assert.That(Path.GetFullPath(firstPath), Is.Not.EqualTo(legacyPackPath));
                Assert.That(Path.GetFullPath(secondPath), Is.Not.EqualTo(legacyPackPath));
                Assert.That(Path.GetDirectoryName(firstPath), Is.Not.EqualTo(Path.GetDirectoryName(secondPath)),
                    "Each request should resolve a different workspace directory.");
            });
        }
        finally
        {
            if (Directory.Exists(tempPath))
            {
                try { Directory.Delete(tempPath, true); } catch { }
            }
        }
#endif
    }

    private static async Task<string> EnsureTasksAssemblyPathAsync(string repositoryRoot)
    {
        await tasksAssemblyLock.WaitAsync();
        try
        {
            if (!string.IsNullOrWhiteSpace(tasksAssemblyPath) &&
                File.Exists(tasksAssemblyPath))
            {
                return tasksAssemblyPath;
            }

            var projectPath = Path.Combine(
                repositoryRoot,
                "RelaxVersioner.Tasks",
                "RelaxVersioner.Tasks.csproj");

            await TestUtilities.RunCommandAsync(
                "dotnet",
                repositoryRoot,
                $"build \"{projectPath}\" -c Debug -f netstandard2.0 -p:BOOTSTRAP=True -nr:false");

            tasksAssemblyPath = Path.Combine(
                repositoryRoot,
                "RelaxVersioner.Tasks",
                "bin",
                "Debug",
                "netstandard2.0",
                "RelaxVersioner.Tasks.dll");

            Assert.That(File.Exists(tasksAssemblyPath), Is.True,
                $"Task assembly should exist: {tasksAssemblyPath}");
            return tasksAssemblyPath;
        }
        finally
        {
            tasksAssemblyLock.Release();
        }
    }

    private static async Task<string> EnsureToolingAssemblyPathAsync(string repositoryRoot)
    {
        await toolingAssemblyLock.WaitAsync();
        try
        {
            if (!string.IsNullOrWhiteSpace(toolingAssemblyPath) &&
                File.Exists(toolingAssemblyPath))
            {
                return toolingAssemblyPath;
            }

            var projectPath = Path.Combine(
                repositoryRoot,
                "RelaxVersioner",
                "RelaxVersioner.csproj");

            await TestUtilities.RunCommandAsync(
                "dotnet",
                repositoryRoot,
                $"build \"{projectPath}\" -c Debug -f net8.0 -p:BOOTSTRAP=True -nr:false");

            toolingAssemblyPath = Path.Combine(
                repositoryRoot,
                "RelaxVersioner",
                "bin",
                "Debug",
                "net8.0",
                "rv.dll");

            Assert.That(File.Exists(toolingAssemblyPath), Is.True,
                $"Tooling assembly should exist: {toolingAssemblyPath}");
            return toolingAssemblyPath;
        }
        finally
        {
            toolingAssemblyLock.Release();
        }
    }

    private static string GetRepositoryRoot()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);

        while (directory != null)
        {
            if (directory.EnumerateFiles("RelaxVersioner.sln", SearchOption.TopDirectoryOnly).Any())
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root could not be located.");
    }

    private static async Task InitializeProjectRepositoryAsync(string tempPath)
    {
        await TestUtilities.InitializeGitRepositoryWithMainBranch(tempPath);
        await TestUtilities.RunGitCommandAsync(tempPath, "config user.email \"test@example.com\"");
        await TestUtilities.RunGitCommandAsync(tempPath, "config user.name \"Test User\"");
        await File.WriteAllTextAsync(
            Path.Combine(tempPath, "Program.cs"),
            """
            public static class Program
            {
                public static void Main()
                {
                }
            }
            """);
        await TestUtilities.RunGitCommandAsync(tempPath, "add .");
        await TestUtilities.RunGitCommandAsync(tempPath, "commit -m \"Initial commit\"");
    }

    private static string EscapePath(string path) =>
        path.Replace("&", "&amp;").Replace("'", "&apos;").Replace("\"", "&quot;");
}
