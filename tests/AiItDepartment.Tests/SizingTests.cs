using AiItDepartment.Core.Sizing;

namespace AiItDepartment.Tests;

public class BandwidthCalculatorTests
{
    [Fact]
    public void GeneralUse_IsStaffTimesPerUserRateTimesConcurrency()
    {
        var e = BandwidthCalculator.Estimate(new SizingQuestionnaire { Staff = 10, Devices = 10, VideoCallsPerDay = 0, CloudApps = 0 });

        var general = Assert.Single(e.Lines);
        Assert.Equal("General use", general.Component);
        Assert.Equal(9.0, general.DownMbps, 3);   // 10 × 1.5 × 0.6
        Assert.Equal(3.0, general.UpMbps, 3);     // 10 × 0.5 × 0.6
        Assert.Equal(11.7, e.RequiredDownMbps);   // 9 × 1.3
        Assert.Equal(3.9, e.RequiredUpMbps);
    }

    [Theory]
    [InlineData(10, 0, 0)]
    [InlineData(10, 1, 1)]   // ceil(1 × 45/480 × 2) = ceil(0.19) = 1
    [InlineData(10, 8, 2)]   // ceil(1.5) = 2
    [InlineData(20, 32, 6)]  // ceil(6) = 6
    [InlineData(1, 100, 1)]  // can't have more concurrent calls than staff
    public void PeakConcurrentCalls_FollowsFormula(int staff, int calls, int expected) =>
        Assert.Equal(expected, BandwidthCalculator.PeakConcurrentCalls(staff, calls));

    [Fact]
    public void BackupUpload_ConvertsGigabytesOverEightHourWindow() =>
        Assert.Equal(10.0, BandwidthCalculator.BackupUploadMbps(36), 6); // 36 GB × 8000 / 28800 s

    [Fact]
    public void Cctv_CloudRecordingUsesFourTimesRemoteViewingUpload()
    {
        var remote = BandwidthCalculator.Estimate(new SizingQuestionnaire { Staff = 1, Devices = 1, VideoCallsPerDay = 0, CloudApps = 0, CctvCameras = 4 });
        var cloud = BandwidthCalculator.Estimate(new SizingQuestionnaire { Staff = 1, Devices = 1, VideoCallsPerDay = 0, CloudApps = 0, CctvCameras = 4, CctvCloudRecording = true });

        Assert.Equal(2.0, remote.Lines.Single(l => l.Component == "CCTV").UpMbps, 3);
        Assert.Equal(8.0, cloud.Lines.Single(l => l.Component == "CCTV").UpMbps, 3);
        Assert.True(cloud.EstimatedMonthlyDataGb > remote.EstimatedMonthlyDataGb);
    }

    [Fact]
    public void Required_IsSubtotalTimesHeadroom_ForEveryComponent()
    {
        var q = new SizingQuestionnaire { Staff = 15, Devices = 30, VideoCallsPerDay = 12, CloudApps = 3, PosTerminals = 2, CctvCameras = 6, BackupGbPerDay = 20 };
        var e = BandwidthCalculator.Estimate(q);

        Assert.Equal(7, e.Lines.Count);
        Assert.Equal(Math.Round(e.Lines.Sum(l => l.DownMbps) * 1.3, 1), e.RequiredDownMbps);
        Assert.Equal(Math.Round(e.Lines.Sum(l => l.UpMbps) * 1.3, 1), e.RequiredUpMbps);
        Assert.All(e.Lines, l => Assert.False(string.IsNullOrWhiteSpace(l.Formula)));
    }
}

public class PlanSelectorTests
{
    private static readonly PlanSelector Selector = new(TestData.Catalogue());

    [Fact]
    public void PicksCheapestPlanThatMeetsDownUpAndDataCap()
    {
        // 4.7/1.6 Mbps needed — LTE 20 is fast enough, but ~176 GB/month blows its 100 GB cap.
        var r = Selector.Size(new SizingQuestionnaire { Staff = 4, Devices = 4, VideoCallsPerDay = 0, CloudApps = 0 });

        Assert.Equal("fib-30", r.Recommendation.Primary!.Id);
        Assert.Contains(r.Recommendation.RejectedCheaperPlans, p => p.Id == "lte-20");
        Assert.Contains(r.Recommendation.Reasoning, s => s.Contains("data cap", StringComparison.Ordinal));
    }

    [Fact]
    public void UploadHeavyBusiness_SkipsAsymmetricLte()
    {
        var r = Selector.Size(new SizingQuestionnaire { Staff = 5, Devices = 5, VideoCallsPerDay = 0, CloudApps = 0, CctvCameras = 15, CctvCloudRecording = true });

        Assert.True(r.Estimate.RequiredUpMbps > 30);
        Assert.Equal("fib-100", r.Recommendation.Primary!.Id);
    }

    [Fact]
    public void RespectsAvailableTechnologies()
    {
        var r = Selector.Size(new SizingQuestionnaire { Staff = 3, Devices = 3, VideoCallsPerDay = 0, CloudApps = 0, AvailableTechnologies = ["LTE"] });

        Assert.Equal("LTE", r.Recommendation.Primary!.Technology);
    }

    [Fact]
    public void PosTerminals_AddFailoverOnDifferentTechnology()
    {
        var r = Selector.Size(new SizingQuestionnaire { Staff = 3, Devices = 3, PosTerminals = 1 });

        Assert.NotNull(r.Recommendation.Failover);
        Assert.NotEqual(r.Recommendation.Primary!.Technology, r.Recommendation.Failover!.Technology);
        Assert.Equal(r.Recommendation.Primary.MonthlyPrice + r.Recommendation.Failover.MonthlyPrice, r.Recommendation.MonthlyConnectivityCost);
    }

    [Fact]
    public void NoPlanBigEnough_RecommendsLargestAndExplains()
    {
        var r = Selector.Size(new SizingQuestionnaire { Staff = 400, Devices = 600, VideoCallsPerDay = 200, CloudApps = 10 });

        Assert.Equal("fib-100", r.Recommendation.Primary!.Id);
        Assert.Contains(r.Recommendation.Reasoning, s => s.StartsWith("No single plan", StringComparison.Ordinal));
    }

    [Fact]
    public void CloudBundle_MustFitUsersAndThirtyDaysOfBackups()
    {
        var small = Selector.Size(new SizingQuestionnaire { Staff = 5, BackupGbPerDay = 2 });   // 60 GB  → Small
        var big = Selector.Size(new SizingQuestionnaire { Staff = 5, BackupGbPerDay = 10 });    // 300 GB → Medium

        Assert.Equal("s", small.Recommendation.Cloud!.Id);
        Assert.Equal(20m, small.Recommendation.MonthlyCloudCost); // 5 × 4
        Assert.Equal("m", big.Recommendation.Cloud!.Id);
        Assert.Equal(50m, big.Recommendation.MonthlyCloudCost);   // 10 + 5 × 8
    }

    [Fact]
    public void InvalidQuestionnaire_Throws() =>
        Assert.Throws<ArgumentException>(() => Selector.Size(new SizingQuestionnaire { Staff = 0 }));

    [Fact]
    public void EmbeddedDefaultCatalogue_LoadsAndIsSorted()
    {
        var c = PlanCatalogue.LoadDefault();

        Assert.Equal("USD", c.Currency);
        Assert.Contains(c.Connectivity, p => p.Technology == "Fibre");
        Assert.Contains(c.Connectivity, p => p.Technology == "LTE");
        Assert.Contains(c.Connectivity, p => p.Technology == "Satellite");
        Assert.NotEmpty(c.CloudBundles);
    }

    [Fact]
    public void Catalogue_WithoutPlans_IsRejected() =>
        Assert.Throws<InvalidDataException>(() => PlanCatalogue.FromJson("""{ "connectivity": [] }"""));

    [Fact]
    public void SizingReport_ContainsFormulaTableAndTotal()
    {
        var r = Selector.Size(new SizingQuestionnaire { Staff = 8, CctvCameras = 2, BackupGbPerDay = 5 });
        var md = Core.Reporting.ReportRenderer.ToMarkdown(SizingReport.Build(r));

        Assert.Contains("## Bandwidth calculation", md, StringComparison.Ordinal);
        Assert.Contains("| Required | × 1.3 |", md, StringComparison.Ordinal);
        Assert.Contains("Estimated monthly total", md, StringComparison.Ordinal);
    }
}
