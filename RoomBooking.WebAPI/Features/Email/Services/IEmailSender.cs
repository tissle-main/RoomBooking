using ErrorOr;
using RoomBooking.Data.Entities.EmailOutbox;

namespace RoomBooking.WebAPI.Features.Email.Services;

public interface IEmailSender
{
    bool IsConfigured { get; }
    Task<ErrorOr<Success>> SendAsync(EmailOutboxEntity email, CancellationToken cancellationToken);
}
