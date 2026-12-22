////////////////////////////////////////////////////////////////////////////////////////
//
// RelaxVersioner - Git tag/branch based, full-automatic version generator.
// Copyright (c) Kouji Matsui (@kozy_kekyo, @kekyo@mi.kekyo.net)
//
// Licensed under Apache-v2: https://opensource.org/licenses/Apache-2.0
//
////////////////////////////////////////////////////////////////////////////////////////

using GitReader;
using GitReader.Primitive;
using NUnit.Framework;
using System.IO;
using System.Threading.Tasks;

namespace RelaxVersioner;

[Parallelizable(ParallelScope.All)]
public sealed class AnalyzerTests
{
    [TestCase("NothingAnyTags1", "0.0.4")]
    [TestCase("NothingAnyTags2", "0.0.5")]
    [TestCase("NothingAnyTags3", "0.0.5")]
    [TestCase("NothingAnyTags4", "0.0.6")]
    [TestCase("TagInTop", "0.15.2")]
    [TestCase("TagInPrimary", "0.10.1")]
    [TestCase("TagInSecondary", "0.20.1")]
    [TestCase("TagInBoth", "0.10.5")]
    [TestCase("MultiRoot1", "0.10.6")]
    [TestCase("MultiRoot2", "0.10.22")]
    // Created with git init --ref-format=reftable. HEAD is one commit past the annotated tag v1.2.3.
    [TestCase("Reftable", "1.2.4")]
    public async Task LookupVersionLabel(string repositoryName, string expectedString)
    {
        using var repository = await Repository.Factory.OpenPrimitiveAsync(
            Path.Combine(TestsSetUp.BasePath, repositoryName));

        var actual = await Analyzer.LookupVersionLabelAsync(repository, false, default);

        Assert.That(actual.ToString(), Is.EqualTo(expectedString));
    }
}
