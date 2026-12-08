using Microsoft.EntityFrameworkCore;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.WebAPI.Features.Rooms;

/// <summary>
/// The rooms every database gets at startup, so search by capacity and equipment can be tried on a fresh or an existing database.
/// A room is added only when no room has its name, so existing rooms, and demo rooms someone has changed, are left as they are.
/// </summary>
public static class RoomDemoData
{
    public static IReadOnlyList<RoomEntity> CreateRooms()
    {
        return [
            Room("Room 1", isFree: true),
            Room("Room 2"),
            Room("Room 3"),
            Room("Орбіта", 10, RoomEquipmentCode.Camera, RoomEquipmentCode.Screen, RoomEquipmentCode.Microphone),
            Room("Комета", 6, RoomEquipmentCode.Camera, RoomEquipmentCode.Screen),
            Room("Галактика", 12, RoomEquipmentCode.Screen, RoomEquipmentCode.Whiteboard),
            Room("Сатурн", isFree: true, 16, RoomEquipmentCode.Camera, RoomEquipmentCode.Screen, RoomEquipmentCode.Microphone, RoomEquipmentCode.Speakerphone),
            Room("Зеніт", 4, RoomEquipmentCode.Whiteboard)
        ];
    }

    public static async ValueTask SeedAsync(AppDbContext dbContext, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<RoomEntity> rooms = CreateRooms();
        string[] names = rooms.Select(room => room.Name).ToArray();
        HashSet<string> existing = (await dbContext.Rooms.Where(room => names.Contains(room.Name))
            .Select(room => room.Name)
            .ToArrayAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        await dbContext.Rooms.AddRangeAsync(rooms.Where(room => !existing.Contains(room.Name)), cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static RoomEntity Room(string name, int capacity = RoomEntityConstaints.DefaultCapacity, params RoomEquipmentCode[] equipment)
    {
        return Room(name, isFree: false, capacity, equipment);
    }

    private static RoomEntity Room(string name, bool isFree, int capacity = RoomEntityConstaints.DefaultCapacity, params RoomEquipmentCode[] equipment)
    {
        RoomEntity room = new() { Name = name, IsFree = isFree, Capacity = capacity };
        room.Equipment.AddRange(equipment.Select(code => new RoomEquipmentEntity { RoomId = room.Id, Code = code }));
        return room;
    }
}
