namespace SubmarinesDashboard;

/// <summary>
/// Voyage duration derived from the game's own sector data.
/// </summary>
/// <remarks>
/// The client stores only the return time, so the start of a voyage has to be
/// reconstructed to draw a progress bar. The workshop timer is built from the
/// route: travel time between consecutive sectors plus the survey time of each
/// destination, plus a fixed twelve hours. The constants and the twelve hour
/// component are the ones the client uses (the same model as the public
/// SubmarineTracker planner, which matches in-game timers).
/// </remarks>
public static class VoyageDuration
{
    /// <summary>Unconditional part of every voyage, twelve hours.</summary>
    public const int FixedSeconds = 12 * 60 * 60;

    /// <summary>Safety bound: no real voyage is longer than a week.</summary>
    public const int MaxSeconds = 7 * 24 * 60 * 60;

    /// <summary>One surveyed sector: sheet coordinates and survey minutes.</summary>
    public readonly record struct Sector(int X, int Y, int Z, int SurveyMinutes);

    /// <summary>
    /// Whole voyage in seconds, or null when the route or speed cannot produce a
    /// sane answer.
    /// </summary>
    public static int? ComputeSeconds(Sector start, IReadOnlyList<Sector> route, int speed)
    {
        if (route.Count is 0 or > 5 || speed < 1)
        {
            return null;
        }

        var total = (long)FixedSeconds;
        var previous = start;

        foreach (var sector in route)
        {
            total += TravelSeconds(previous, sector, speed);
            total += SurveySeconds(sector, speed);
            previous = sector;
        }

        return total is > 0 and <= MaxSeconds ? (int)total : null;
    }

    /// <summary>Travel time between two sectors at the given speed.</summary>
    public static long TravelSeconds(Sector from, Sector to, int speed)
    {
        var dx = (double)from.X - to.X;
        var dy = (double)from.Y - to.Y;
        var dz = (double)from.Z - to.Z;
        var distance = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));

        return (long)Math.Floor(distance * 3990 / (speed * 100.0) * 60);
    }

    /// <summary>Time spent surveying one sector at the given speed.</summary>
    public static long SurveySeconds(Sector sector, int speed) =>
        (long)Math.Floor(sector.SurveyMinutes * 7000 / (speed * 100.0) * 60);
}
