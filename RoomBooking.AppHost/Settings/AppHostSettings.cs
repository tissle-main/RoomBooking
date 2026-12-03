using Microsoft.Extensions.Configuration;

namespace RoomBooking.AppHost.Settings;

public sealed class AppHostSettings
{
    public DatabaseSettings Database { get; set; } = new();
    public MailpitSettings Mailpit { get; set; } = new();
    public EmailSettings Email { get; set; } = new();
    public PaymentSettings Payment { get; set; } = new();

    public static AppHostSettings FromConfiguration(IConfiguration configuration)
    {
        DatabaseSettings database = new();
        MailpitSettings mailpit = new();
        return new AppHostSettings
        {
            Database = new DatabaseSettings
            {
                Name = configuration.GetValue("Database:Name", database.Name)!
            },
            Mailpit = new MailpitSettings
            {
                HttpPort = configuration.GetValue("Mailpit:HttpPort", mailpit.HttpPort),
                SmtpPort = configuration.GetValue("Mailpit:SmtpPort", mailpit.SmtpPort),
                Persistent = configuration.GetValue("Mailpit:Persistent", mailpit.Persistent)
            },
            Email = new EmailSettings
            {
                Smtp = new SmtpSettings
                {
                    Host = configuration["Email:Smtp:Host"],
                    Port = configuration.GetValue<int?>("Email:Smtp:Port"),
                    From = configuration["Email:Smtp:From"],
                    Username = configuration["Email:Smtp:Username"],
                    Password = configuration["Email:Smtp:Password"],
                    EnableSsl = configuration.GetValue<bool?>("Email:Smtp:EnableSsl")
                },
                Support = new SupportSettings
                {
                    Address = configuration["Email:Support:Address"]
                }
            },
            Payment = new PaymentSettings
            {
                Provider = configuration.GetValue("Payment:Provider", "Simulator")!
            }
        };
    }
}
