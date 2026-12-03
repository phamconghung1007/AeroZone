using System.Text.Json;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class PriceCoverageTests
{
    [Fact]
    public void SharedVectorsMatchCoverageAndStructuredDiagnostics()
    {
        using var vectors = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "price-coverage-vectors.json")));
        Assert.Equal(36, vectors.RootElement.GetArrayLength());
        foreach (var vector in vectors.RootElement.EnumerateArray())
        {
            var rows = vector.GetProperty("rows").EnumerateArray().Select(row => new PriceDraftRow(
                row[0].GetString()!, row[1].GetString()!, row[2].GetString()!, row[3].GetString()!)).ToArray();
            var expected = vector.GetProperty("issues").EnumerateArray().Select(issue => issue.GetString()).ToArray();
            var result = PriceCoverageValidator.CheckCoverage(vector.GetProperty("day").GetString(), rows);
            var actual = result.Issues.Select(issue => $"{issue.Code}|{issue.Row}|{issue.Field}|{issue.StartMinute}|{issue.EndMinute}").ToArray();
            Assert.True(expected.SequenceEqual(actual), $"{vector.GetProperty("name")}: expected [{string.Join(", ", expected)}], actual [{string.Join(", ", actual)}]");
            Assert.Equal(expected.Length == 0, result.Valid);
            Assert.Equal(result.Bands.OrderBy(band => band.StartMinute).ToArray(), result.Bands.ToArray());
        }
    }
}
