using Microsoft.Extensions.Configuration;

namespace RoomBooking.AppHost.Settings;

public sealed class AppHostSettings
{
    public DatabaseSettings Database { get; set; } = new();
    public MailpitSettings Mailpit { get; set; } = new();
    public EmailSettings Email { get; set; } = new();
    public PaymentSettings Payment { get; set; } = new();
    public ExchangeRateSettings ExchangeRates { get; set; } = new();
    public AccountantSettings Accountant { get; set; } = new();
    public AdminSettings Admin { get; set; } = new();
    public SearchSettings Search { get; set; } = new();
    public AuthSettings Auth { get; set; } = new();
    public WebApiSettings WebApi { get; set; } = new();
    public MaintenanceSettings Maintenance { get; set; } = new();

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
            },
            ExchangeRates = new ExchangeRateSettings
            {
                Provider = configuration.GetValue("ExchangeRates:Provider", "Frankfurter")!,
                FrankfurterBaseUrl = configuration["ExchangeRates:Frankfurter:BaseUrl"],
                FrankfurterProviders = configuration["ExchangeRates:Frankfurter:Providers"],
                FixedBaseCurrency = configuration["ExchangeRates:Fixed:BaseCurrency"],
                FixedRates = configuration.GetSection("ExchangeRates:Fixed:Rates").GetChildren()
                    .Where(rate => !string.IsNullOrWhiteSpace(rate.Value))
                    .ToDictionary(rate => rate.Key, rate => rate.Value!),
                FixedRateDate = configuration["ExchangeRates:Fixed:RateDate"]
            },
            Accountant = new AccountantSettings
            {
                Email = configuration["Accountant:Email"]
            },
            Admin = new AdminSettings
            {
                Email = configuration["Admin:Email"]
            },
            Search = new SearchSettings
            {
                Persistent = configuration.GetValue("Search:Persistent", new SearchSettings().Persistent)
            },
            Auth = new AuthSettings
            {
                JwtIssuer = configuration["Jwt:Issuer"],
                JwtAudience = configuration["Jwt:Audience"],
                JwtKey = configuration["Jwt:Key"],
                JwtExpireMinutes = configuration.GetValue<int?>("Jwt:ExpireMinutes"),
                RefreshTokenExpireDays = configuration.GetValue<int?>("RefreshToken:ExpireDays")
            },
            WebApi = new WebApiSettings
            {
                SecondInstance = configuration.GetValue("WebApi:SecondInstance", false)
            },
            Maintenance = new MaintenanceSettings
            {
                TimeoutSeconds = configuration.GetValue<int?>("Maintenance:TimeoutSeconds")
            }
        };
    }
}
