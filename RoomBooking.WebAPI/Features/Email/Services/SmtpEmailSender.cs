using System.Net;
using System.Net.Mail;
using ErrorOr;
using Microsoft.Extensions.Options;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.WebAPI.Features.Email;
using RoomBooking.WebAPI.Features.Email.Options;

namespace RoomBooking.WebAPI.Features.Email.Services;

public sealed class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    private SmtpOptions Settings { get; } = options.Value;

    public bool IsConfigured => Settings.IsConfigured;

    public async Task<ErrorOr<Success>> SendAsync(EmailOutboxEntity email, CancellationToken cancellationToken)
    {
        if(!Settings.IsConfigured)
        {
            return EmailErrors.SmtpNotConfigured();
        }

        try
        {
            using MailMessage message = new(Settings.From!, email.Recipient, email.Subject, email.Body);
            using SmtpClient client = new(Settings.Host!, Settings.Port)
            {
                EnableSsl = Settings.EnableSsl
            };
            if(!string.IsNullOrWhiteSpace(Settings.Username))
            {
                client.Credentials = new NetworkCredential(Settings.Username, Settings.Password);
            }
            await client.SendMailAsync(message, cancellationToken);
            return Result.Success;
        }
        catch(Exception exception) when(exception is SmtpException or ArgumentException or FormatException or InvalidOperationException or IOException)
        {
            return EmailErrors.DeliveryFailed(exception.Message);
        }
    }
}
