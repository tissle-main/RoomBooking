using FluentValidation;
using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.WebAPI.Features.Search.SearchRooms;

public sealed class SearchRoomsQueryValidator : AbstractValidator<SearchRoomsQuery>
{
    public const string UnknownEquipmentErrorCode = "UnknownEquipment";
    private static readonly string KnownCodes = string.Join(", ", Enum.GetNames<RoomEquipmentCode>());

    public SearchRoomsQueryValidator()
    {
        base.RuleFor(q => q.Name).MaximumLength(RoomEntityConstaints.NameMaxLength);
        base.RuleFor(q => q.MinCapacity).GreaterThanOrEqualTo(RoomEntityConstaints.CapacityMin);
        base.RuleForEach(q => q.Equipment)
            .Must(IsKnownCode)
            .WithErrorCode(UnknownEquipmentErrorCode)
            .WithMessage(q => $"Unknown equipment code. Known codes: {KnownCodes}.");
    }

    /// <summary>A name of <see cref="RoomEquipmentCode"/>, in any case. Numbers are not accepted, though Enum.TryParse would take them.</summary>
    public static bool IsKnownCode(string? code)
    {
        return code is not null && Enum.GetNames<RoomEquipmentCode>().Contains(code, StringComparer.OrdinalIgnoreCase);
    }
}
