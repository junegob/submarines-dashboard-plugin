using System.Text;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace SubmarinesDashboard;

/// <summary>
/// Reads workshop submarine state from the game client.
/// </summary>
/// <remarks>
/// Sources, verified against FFXIVClientStructs and Dalamud API 15:
/// <list type="bullet">
/// <item><c>HousingManager.Instance()-&gt;WorkshopTerritory-&gt;Submersible</c> for the four slots.</item>
/// <item><c>RankId</c>, <c>_name</c>, <c>RegisterTime</c> and <c>ReturnTime</c> (unix seconds) per slot.</item>
/// <item><c>_currentExplorationPoints</c>: up to five sector row ids for the active voyage.</item>
/// <item><c>InfoProxyFreeCompany.Instance()</c> for the free company name and id.</item>
/// <item>Item 10155 (ceruleum tank) and 10373 (repair kit) counted in the four player bags.</item>
/// </list>
///
/// What is still unverified: whether the workshop pointer is populated outside the
/// workshop zone, whether the exploration bytes are row ids in every client version,
/// and whether tank/kit counts should come from the FC chest rather than the player
/// bags. All three need a live client.
/// </remarks>
public sealed unsafe class GameSubmarineStateReader : ISubmarineStateReader
{
    private const uint CeruleumTankItemId = 10155;
    private const uint RepairKitItemId = 10373;
    private const int MaxSlots = 4;
    private const int MaxSectors = 5;

    private readonly IPlayerState _playerState;
    private readonly IDataManager _dataManager;
    private readonly IPluginLog _log;

    public GameSubmarineStateReader(IPlayerState playerState, IDataManager dataManager, IPluginLog log)
    {
        _playerState = playerState;
        _dataManager = dataManager;
        _log = log;
    }

    public CharacterWorkshopSnapshot? Read(CharacterKey character)
    {
        if (!_playerState.IsLoaded)
        {
            return null;
        }

        var company = InfoProxyFreeCompany.Instance();
        if (company == null || company->Id == 0)
        {
            _log.Verbose("No free company on this character.");
            return null;
        }

        var housing = HousingManager.Instance();
        var workshop = housing == null ? null : housing->WorkshopTerritory;
        if (workshop == null)
        {
            _log.Verbose("Workshop territory is not loaded; open the workshop once this session.");
            return null;
        }

        var (tanks, kits) = CountStock();
        var sectors = _dataManager.GetExcelSheet<SubmarineExploration>();
        var read = new List<SubmarineSnapshot>(MaxSlots);
        var slots = workshop->Submersible.Data;

        for (var index = 0; index < slots.Length && index < MaxSlots; index++)
        {
            ref var slot = ref slots[index];
            if (slot.RankId == 0)
            {
                continue;
            }

            var points = new List<string>(MaxSectors);
            var rowIds = new List<byte>(MaxSectors);
            var exploration = slot.CurrentExplorationPoints;
            for (var i = 0; i < exploration.Length && i < MaxSectors; i++)
            {
                var rowId = exploration[i];
                if (rowId == 0)
                {
                    continue;
                }

                rowIds.Add(rowId);
                points.Add(SectorName(sectors, rowId));
            }

            var deployed = slot.RegisterTime != 0 && slot.ReturnTime != 0;

            // The game does not expose when a voyage started, only when it ends.
            // Reporting RegisterTime here would be the submersible's creation date,
            // which makes every voyage look years long. The route still gives the
            // duration, so the server can rebuild the start as return minus that.
            var duration = deployed
                ? VoyageSeconds(sectors, rowIds, slot.SpeedBase + slot.SpeedBonus)
                : null;

            read.Add(new SubmarineSnapshot(
                index + 1,
                DecodeName(slot.Name),
                slot.RankId,
                points.Count > 0 ? points : null,
                null,
                null,
                deployed ? DateTimeOffset.FromUnixTimeSeconds(slot.ReturnTime) : null,
                duration));
        }

        if (read.Count == 0)
        {
            _log.Verbose("Workshop has no launched submarines yet.");
            return null;
        }

        return new CharacterWorkshopSnapshot(
            DecodeName(company->Name),
            WorldName(character.WorldId),
            character.Name,
            tanks,
            kits,
            read);
    }

    private string SectorName(ExcelSheet<SubmarineExploration>? sheet, byte rowId)
    {
        if (sheet == null)
        {
            return rowId.ToString();
        }

        var row = sheet.GetRow(rowId);
        return SectorCode.FromDestination(row.Destination.ExtractText(), rowId);
    }

    /// <summary>
    /// Rebuilds the voyage timer from the route: travel plus survey per sector,
    /// launched from the map's starting point.
    /// </summary>
    private static int? VoyageSeconds(
        ExcelSheet<SubmarineExploration>? sheet,
        IReadOnlyList<byte> route,
        int speed)
    {
        if (sheet == null || route.Count == 0 || speed < 1)
        {
            return null;
        }

        var startId = FindStartSector(sheet, route[0]);
        if (startId is null)
        {
            return null;
        }

        var start = ToSector(sheet.GetRow(startId.Value));
        var sectors = route.Select(id => ToSector(sheet.GetRow(id))).ToList();

        return VoyageDuration.ComputeSeconds(start, sectors, speed);
    }

    /// <summary>
    /// Each map begins at its own starting point; the route sector belongs to the
    /// nearest starting point at or below it.
    /// </summary>
    private static uint? FindStartSector(ExcelSheet<SubmarineExploration> sheet, byte routeId)
    {
        uint? best = null;

        foreach (var row in sheet)
        {
            if (!row.StartingPoint || row.RowId > routeId)
            {
                continue;
            }

            if (best is null || row.RowId > best)
            {
                best = row.RowId;
            }
        }

        return best;
    }

    private static VoyageDuration.Sector ToSector(SubmarineExploration row) =>
        new(row.X, row.Y, row.Z, row.SurveyDurationmin);

    /// <summary>
    /// The submarine name is a NUL-padded fixed byte array, not a Utf8String, so it must
    /// be decoded explicitly. Calling ToString() on the span yields the type name.
    /// </summary>
    private static string DecodeName(Span<byte> raw)
    {
        var end = raw.IndexOf((byte)0);
        if (end >= 0)
        {
            raw = raw[..end];
        }

        return raw.IsEmpty ? string.Empty : Encoding.UTF8.GetString(raw).Trim();
    }

    private string WorldName(uint worldId)
    {
        var sheet = _dataManager.GetExcelSheet<World>();
        var row = sheet?.GetRow(worldId);
        var name = row?.Name.ExtractText();
        return string.IsNullOrWhiteSpace(name) ? worldId.ToString() : name;
    }

    private (int Tanks, int Kits) CountStock()
    {
        var inventory = InventoryManager.Instance();
        if (inventory == null)
        {
            return (0, 0);
        }

        var tanks = 0;
        var kits = 0;

        ReadOnlySpan<InventoryType> bags =
        [
            InventoryType.Inventory1,
            InventoryType.Inventory2,
            InventoryType.Inventory3,
            InventoryType.Inventory4,
        ];

        foreach (var bag in bags)
        {
            var container = inventory->GetInventoryContainer(bag);
            if (container == null)
            {
                continue;
            }

            for (var i = 0; i < container->Size; i++)
            {
                var item = container->GetInventorySlot(i);
                if (item == null)
                {
                    continue;
                }

                if (item->ItemId == CeruleumTankItemId)
                {
                    tanks += item->Quantity;
                }
                else if (item->ItemId == RepairKitItemId)
                {
                    kits += item->Quantity;
                }
            }
        }

        return (tanks, kits);
    }
}






