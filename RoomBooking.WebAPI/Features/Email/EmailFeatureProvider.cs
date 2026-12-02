using System.Data.Common;
using RoomBooking.ServiceDefaults;
using RoomBooking.WebAPI.Features.Email.Options;
using RoomBooking.WebAPI.Features.Email.Services;

namespace RoomBooking.WebAPI.Features.Email;

public sealed class EmailFeatureProvider : FeatureProvider
{
    public override void AddServices(WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<SmtpOptions>()
            .BindConfiguration(SmtpOptions.SectionName)
            .Configure(options => ConfigureMailpitEndpoint(options, builder.Configuration));
        builder.Services.AddOptions<SupportEmailOptions>()
            .BindConfiguration(SupportEmailOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<IBookingEmailFactory, BookingEmailFactory>();
        builder.Services.AddSingleton<ISupportEmailFactory, SupportEmailFactory>();
        builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
        builder.Services.AddHostedService<EmailOutboxWorker>();
    }

    private static void ConfigureMailpitEndpoint(SmtpOptions options, IConfiguration configuration)
    {
        string? connectionString = configuration.GetConnectionString(AppHostResources.Mailpit);
        if(string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        DbConnectionStringBuilder connectionStringBuilder = new() { ConnectionString = connectionString };
        if(!connectionStringBuilder.TryGetValue("endpoint", out object? endpointValue)
           || endpointValue is not string endpointAddress
           || !Uri.TryCreate(endpointAddress, UriKind.Absolute, out Uri? endpoint)
           || endpoint.Scheme != "smtp")
        {
            throw new InvalidOperationException($"The '{AppHostResources.Mailpit}' connection string must contain a valid SMTP endpoint.");
        }

        options.Host = endpoint.Host;
        options.Port = endpoint.Port;
    }
}
