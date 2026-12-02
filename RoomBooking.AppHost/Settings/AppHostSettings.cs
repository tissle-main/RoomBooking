using Microsoft.Extensions.Configuration;

namespace RoomBooking.AppHost.Settings;

public sealed class AppHostSettings
{
    public MailpitSettings Mailpit { get; set; } = new();
    public EmailSettings Email { get; set; } = new();
    public PaymentSettings Payment { get; set; } = new();

    public static AppHostSettings FromConfiguration(IConfiguration configuration)
    {
        return new AppHostSettings
        {
            Mailpit = new MailpitSettings
            {
                HttpPort = configuration.GetValue("Mailpit:HttpPort", 8025),
                SmtpPort = configuration.GetValue("Mailpit:SmtpPort", 1025)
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
