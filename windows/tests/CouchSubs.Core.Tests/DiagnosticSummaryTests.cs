// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;
namespace CouchSubs.Core.Tests;

public class DiagnosticSummaryTests
{
    [Fact]
    public void ReportsNearestRankLatencyAndNeverExportsOpaqueFields()
    {
        var rows = Enumerable.Range(1, 20).Select(i => JsonSerializer.Serialize(new
        {
            Event = "dubbing.synthesis", Milliseconds = i, Source = "PRIVATE_DEVICE",
            Character = "PRIVATE_PLAYER", Boundary = "PRIVATE_MESSAGE", Line = 1234567
        })).Append("{").Append("""{"Event":"PRIVATE_EVENT"}""");
        var report = DiagnosticSummary.FromLines(rows, "0.3.83");
        Assert.DoesNotContain("PRIVATE", report);
        Assert.DoesNotContain("1234567", report);
        using var json = JsonDocument.Parse(report);
        Assert.Equal(1, json.RootElement.GetProperty("InvalidRows").GetInt32());
        var group = Assert.Single(json.RootElement.GetProperty("Metrics").EnumerateArray());
        Assert.Equal(10, group.GetProperty("P50ms").GetInt32());
        Assert.Equal(19, group.GetProperty("P95ms").GetInt32());
        Assert.Equal(1, group.GetProperty("UniqueCharacters").GetInt32());
    }

    [Fact]
    public void EmptyReportAndUntimedDropsAreValid()
    {
        Assert.Contains("Metrics", DiagnosticSummary.FromLines([], "dev"));
        var report = DiagnosticSummary.FromLines(["""{"Event":"diagnostics.events_dropped","Samples":27}"""], "dev");
        Assert.Contains("\"LostEvents\": 27", report);
    }
}
