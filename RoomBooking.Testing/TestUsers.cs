namespace RoomBooking.Testing;

/// <summary>Emails and passwords for tests. Each invalid value breaks exactly one rule.</summary>
public static class TestUsers
{
    public const string ValidPassword = "Passw0rd1";
    /// <summary>Meets every password rule but is not the password the user registered with.</summary>
    public const string WrongPassword = "Wr0ngPassword";
    /// <summary>Seven characters: one less than AuthConstraints.PasswordMinLength.</summary>
    public const string TooShortPassword = "Passw0r";
    public const string PasswordWithoutUppercase = "passw0rd1";
    public const string PasswordWithoutLowercase = "PASSW0RD1";
    public const string PasswordWithoutDigits = "Password";
    public const string InvalidEmail = "user.example.test";

    /// <summary>An address no other test uses, so tests never collide on the unique email constraint.</summary>
    public static string UniqueEmail()
    {
        return $"user-{Guid.NewGuid():N}@example.test";
    }
}
