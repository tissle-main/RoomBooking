namespace RoomBooking.Data.Entities.EmailOutbox;

public static class EmailOutboxEntityConstraints
{
    public const int RecipientMaxLength = 320;
    public const int SubjectMaxLength = 998;
    public const int LastErrorMaxLength = 4000;
}
