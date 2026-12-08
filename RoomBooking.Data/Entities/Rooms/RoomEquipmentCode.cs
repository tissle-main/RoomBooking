using System.Text.Json.Serialization;

namespace RoomBooking.Data.Entities.Rooms;

/// <summary>
/// The fixed set of equipment a room can have. It is stored by name in <c>RoomEquipment.Code</c> and is also the value clients send
/// in a room search, so a member is never renamed; a new kind of equipment is a new member.
/// It is written as its name in JSON too (<c>"Camera"</c>), the same as in the search query.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RoomEquipmentCode>))]
public enum RoomEquipmentCode
{
    Camera,
    Screen,
    Microphone,
    Whiteboard,
    Speakerphone
}
