using System.Globalization;
using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.WebAPI.Features.Search.Services;

/// <summary>Builds the Meilisearch filter of a room search.</summary>
public static class RoomSearchFilter
{
    /// <summary>
    /// Rooms that seat at least <paramref name="minCapacity"/> people, have EVERY code of <paramref name="equipment"/> and, when
    /// <paramref name="isFree"/> is given, are free (<c>true</c>) or paid (<c>false</c>):
    /// <c>capacity &gt;= 8 AND equipment = "Camera" AND equipment = "Screen" AND isFree = true</c>. On an array attribute <c>=</c> matches when any
    /// element equals the value, so one condition per code joined with <c>AND</c> requires all of them. <c>null</c> when there is
    /// nothing to filter by.
    /// </summary>
    public static string? Build(int? minCapacity, IEnumerable<RoomEquipmentCode> equipment, bool? isFree = null)
    {
        List<string> conditions = [];
        if(minCapacity is int capacity)
        {
            conditions.Add($"{RoomSearchDocument.CapacityField} >= {capacity.ToString(CultureInfo.InvariantCulture)}");
        }
        //Codes are enum names (letters only), so they need no escaping inside the quotes.
        conditions.AddRange(equipment.Distinct().Order().Select(code => $"{RoomSearchDocument.EquipmentField} = \"{code}\""));
        if(isFree is bool free)
        {
            conditions.Add($"{RoomSearchDocument.IsFreeField} = {(free ? "true" : "false")}");
        }
        return conditions.Count == 0 ? null : string.Join(" AND ", conditions);
    }
}
