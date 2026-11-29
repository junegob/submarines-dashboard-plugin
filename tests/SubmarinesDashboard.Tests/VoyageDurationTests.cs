using SubmarinesDashboard;
using Xunit;

namespace SubmarinesDashboard.Tests;

public sealed class VoyageDurationTests
{
    [Fact]
    public void Adds_the_fixed_twelve_hours()
    {
        var start = new VoyageDuration.Sector(0, 0, 0, 0);
        var route = new[] { new VoyageDuration.Sector(0, 0, 0, 0) };

        Assert.Equal(VoyageDuration.FixedSeconds, VoyageDuration.ComputeSeconds(start, route, 100));
    }

    [Theory]
    [InlineData(100, 120, 5_040)]
    [InlineData(200, 120, 2_520)]
    public void Survey_time_scales_with_speed(int speed, int minutes, long expected)
    {
        var sector = new VoyageDuration.Sector(0, 0, 0, minutes);

        Assert.Equal(expected, VoyageDuration.SurveySeconds(sector, speed));
    }

    [Fact]
    public void Travel_time_uses_the_sector_coordinates()
    {
        var from = new VoyageDuration.Sector(0, 0, 0, 0);
        var to = new VoyageDuration.Sector(10, 0, 0, 0);

        Assert.Equal(239, VoyageDuration.TravelSeconds(from, to, 100));
    }

    [Fact]
    public void Sums_travel_and_survey_for_every_leg()
    {
        var start = new VoyageDuration.Sector(0, 0, 0, 0);
        var route = new[]
        {
            new VoyageDuration.Sector(10, 0, 0, 120),
            new VoyageDuration.Sector(10, 10, 0, 60),
        };

        // 12h fixed + travel(0,0,0 -> 10,0,0) + survey(120) + travel + survey(60)
        var expected = VoyageDuration.FixedSeconds + 239 + 5_040 + 239 + 2_520;

        Assert.Equal(expected, VoyageDuration.ComputeSeconds(start, route, 100));
    }

    [Fact]
    public void Rejects_an_empty_route()
    {
        var start = new VoyageDuration.Sector(0, 0, 0, 0);

        Assert.Null(VoyageDuration.ComputeSeconds(start, Array.Empty<VoyageDuration.Sector>(), 100));
    }

    [Fact]
    public void Rejects_a_zero_speed()
    {
        var start = new VoyageDuration.Sector(0, 0, 0, 0);
        var route = new[] { new VoyageDuration.Sector(1, 1, 1, 60) };

        Assert.Null(VoyageDuration.ComputeSeconds(start, route, 0));
    }
}
