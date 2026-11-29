using System.Text.RegularExpressions;

namespace SubmarinesDashboard;

public sealed class PayloadValidationException : Exception
{
    public PayloadValidationException(IReadOnlyList<string> issues)
        : base("Refusing to build an invalid ingest payload: " + string.Join("; ", issues))
    {
        Issues = issues;
    }

    public IReadOnlyList<string> Issues { get; }
}

/// <summary>
/// Converts a freshly read workshop snapshot into the v1 wire contract.
/// Pure logic with no Dalamud dependency, so it is unit-testable.
/// Throws <see cref="PayloadValidationException"/> instead of sending data the backend
/// would reject with 422.
/// </summary>
public static partial class PayloadBuilder
{
    public const int MaxSubmarines = 4;
    public const int MaxSectorsPerSubmarine = 5;
    public const int MaxCount = 1_000_000;
    public const int MaxRank = 1_000;
    public const int MaxTextLength = 64;

    [GeneratedRegex("^[A-Za-z0-9-]{1,16}$", RegexOptions.CultureInvariant)]
    private static partial Regex SectorCodeRegex();

    public static IngestPayload Build(string batchId, DateTimeOffset capturedAt, CharacterWorkshopSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var issues = new List<string>();
        var batch = RequireText(batchId, "batchId", issues);

        var fcName = RequireText(snapshot.FreeCompanyName, "fc.name", issues);
        var world = RequireText(snapshot.WorldName, "fc.world", issues);
        var character = RequireText(snapshot.CharacterName, "fc.character", issues);

        if (snapshot.CeruleumTanks is < 0 or > MaxCount)
        {
            issues.Add($"stock.ceruleumTanks must be between 0 and {MaxCount}");
        }

        if (snapshot.RepairKits is < 0 or > MaxCount)
        {
            issues.Add($"stock.repairKits must be between 0 and {MaxCount}");
        }

        var submarines = snapshot.Submarines ?? Array.Empty<SubmarineSnapshot>();
        var built = new List<IngestSubmarine>(submarines.Count);
        var seenSlots = new HashSet<int>();

        if (submarines.Count is < 1 or > MaxSubmarines)
        {
            issues.Add($"submarines must contain between 1 and {MaxSubmarines} entries (got {submarines.Count})");
        }

        foreach (var submarine in submarines)
        {
            var prefix = $"submarines[slot {submarine.Slot}]";

            if (submarine.Slot is < 1 or > MaxSubmarines)
            {
                issues.Add($"{prefix}.slot must be between 1 and {MaxSubmarines}");
            }
            else if (!seenSlots.Add(submarine.Slot))
            {
                issues.Add($"{prefix}.slot is duplicated");
            }

            var name = RequireText(submarine.Name, $"{prefix}.name", issues);

            if (submarine.Rank is < 0 or > MaxRank)
            {
                issues.Add($"{prefix}.rank must be between 0 and {MaxRank}");
            }


            IReadOnlyList<string>? sectors = null;
            if (submarine.Sectors is { } providedSectors)
            {
                if (providedSectors.Count > MaxSectorsPerSubmarine)
                {
                    issues.Add($"{prefix}.sectors may contain at most {MaxSectorsPerSubmarine} entries");
                }

                var cleaned = new List<string>(providedSectors.Count);
                foreach (var sector in providedSectors)
                {
                    var code = sector?.Trim() ?? string.Empty;
                    if (!SectorCodeRegex().IsMatch(code))
                    {
                        issues.Add($"{prefix}.sectors contains an invalid sector code '{sector}'");
                        continue;
                    }

                    cleaned.Add(code);
                }

                sectors = cleaned;
            }

            var routeLabel = TrimToNull(submarine.RouteLabel);
            if (routeLabel is not null && routeLabel.Length > MaxTextLength)
            {
                issues.Add($"{prefix}.routeLabel must be at most {MaxTextLength} characters");
            }

            var hasDeparted = submarine.DepartedAt.HasValue;
            var hasReturn = submarine.ReturnAt.HasValue;
            if (hasDeparted && hasReturn && submarine.ReturnAt!.Value <= submarine.DepartedAt!.Value)
            {
                issues.Add($"{prefix}.returnAt must be after {prefix}.departedAt");
            }

            if (submarine.DurationSeconds is { } duration &&
                (duration < 60 || duration > VoyageDuration.MaxSeconds))
            {
                issues.Add($"{prefix}.durationSeconds must be between 60 and {VoyageDuration.MaxSeconds}");
            }

            built.Add(new IngestSubmarine
            {
                Slot = submarine.Slot,
                Name = name,
                Rank = submarine.Rank,
                Sectors = sectors,
                RouteLabel = routeLabel,
                DepartedAt = submarine.DepartedAt,
                ReturnAt = submarine.ReturnAt,
                DurationSeconds = submarine.DurationSeconds,
            });
        }

        if (issues.Count > 0)
        {
            throw new PayloadValidationException(issues);
        }

        return new IngestPayload
        {
            BatchId = batch,
            CapturedAt = capturedAt,
            Fc = new IngestFreeCompany
            {
                Name = fcName,
                World = world,
                Character = character,
            },
            Stock = new IngestStock
            {
                CeruleumTanks = snapshot.CeruleumTanks,
                RepairKits = snapshot.RepairKits,
            },
            Submarines = built,
        };
    }

    /// <summary>Batch ids stay well below the contract's 64 character limit.</summary>
    public static string NewBatchId(DateTimeOffset now) => $"sd-{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}";

    private static string RequireText(string? value, string field, ICollection<string> issues)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            issues.Add($"{field} must not be empty");
            return string.Empty;
        }

        if (trimmed.Length > MaxTextLength)
        {
            issues.Add($"{field} must be at most {MaxTextLength} characters");
        }

        return trimmed;
    }

    private static string? TrimToNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}

