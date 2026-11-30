using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using AwesomeAssertions;
using NUnit.Framework;

namespace Plotly.Blazor.Tests.Golden;

/// <summary>
///     Pins down the JSON that leaves the library for a catalogue of representative charts.
/// </summary>
/// <remarks>
///     <para>
///         These tests exist so that changes to the serialization pipeline are visible as a diff instead of
///         as a broken chart in someone's application. They deliberately assert on the <em>current</em>
///         output, including its known defects — see <see cref="NumberRangeTests"/>.
///     </para>
///     <para>
///         To accept intentional changes, run the suite with <c>PLOTLY_UPDATE_GOLDEN=1</c> and review the
///         resulting diff in <c>Golden/Expected</c> before committing.
///     </para>
/// </remarks>
[TestFixture]
public class GoldenSerializationTests
{
    private const string UpdateEnvironmentVariable = "PLOTLY_UPDATE_GOLDEN";

    private static bool ShouldUpdate =>
        Environment.GetEnvironmentVariable(UpdateEnvironmentVariable) == "1";

    [OneTimeSetUp]
    public void UseInvariantCulture()
    {
        // The machine running this may well be de-DE. Serialization must not depend on it.
        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
    }

    [TestCaseSource(typeof(GoldenCases), nameof(GoldenCases.All))]
    public void WireFormatMatchesGoldenFile(string caseName, object[] interopArguments)
    {
        var actual = WireFormat.Pretty(WireFormat.Serialize(interopArguments));
        var path = GoldenFilePath(caseName);

        if (ShouldUpdate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
            Assert.Warn($"Golden file rewritten: {path}");
            return;
        }

        File.Exists(path).Should().BeTrue(
            $"golden file '{path}' is missing - run the suite with {UpdateEnvironmentVariable}=1 to create it");

        var expected = File.ReadAllText(path).ReplaceLineEndings("\n");

        actual.Should().Be(expected,
            $"the wire format of '{caseName}' changed; if that is intended, regenerate with {UpdateEnvironmentVariable}=1");
    }

    /// <summary>
    ///     Golden files live next to their source, not in the output directory, so that regenerating them
    ///     produces a reviewable diff in the working tree.
    /// </summary>
    /// <remarks>
    ///     One directory per wire format. Optimization steps 1 and 2 are byte-identical to v7.2.0 and share
    ///     <c>Expected</c>; step 3 and up get their own, so the difference between two formats is a directory
    ///     diff rather than a rewritten history.
    /// </remarks>
    private static string GoldenFilePath(string caseName, [CallerFilePath] string sourceFile = "")
    {
        var variant = ActiveOptimizations.WireFormatVariant;
        var directory = variant == "baseline" ? "Expected" : $"Expected-{variant}";

        return Path.Combine(Path.GetDirectoryName(sourceFile)!, directory, $"{caseName}.json");
    }
}
