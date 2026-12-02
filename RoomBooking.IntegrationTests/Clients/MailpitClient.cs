using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.EmailOutbox;

namespace RoomBooking.IntegrationTests.Clients;

/// <summary>
/// Reads messages captured by Mailpit. The Mailpit container is persistent and is not cleared between tests,
/// so callers narrow the search with a value unique to their test, such as a booking id.
/// </summary>
public static class MailpitClient
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Returns the messages for <paramref name="recipient"/> with <paramref name="subject"/> whose text contains <paramref name="text"/>.</summary>
    public static async ValueTask<IReadOnlyList<JsonElement>> FindEmailsAsync(
        this AppFixture app,
        string recipient,
        string subject,
        string? text,
        CancellationToken cancellationToken
    )
    {
        string query = $"to:\"{recipient}\" subject:\"{subject}\"" + (text is null ? "" : $" \"{text}\"");
        using HttpResponseMessage response = await app.MailpitHttpClient.GetAsync(
            $"/api/v1/search?limit=200&query={Uri.EscapeDataString(query)}",
            cancellationToken
        );
        response.EnsureSuccessStatusCode();
        using JsonDocument messages = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);

        List<JsonElement> matches = [];
        foreach(JsonElement message in messages.RootElement.GetProperty("messages").EnumerateArray())
        {
            bool recipientMatches = message.GetProperty("To").EnumerateArray()
                .Any(address => address.GetProperty("Address").GetString() == recipient);
            if(recipientMatches && message.GetProperty("Subject").GetString() == subject)
            {
                matches.Add(message.Clone());
            }
        }
        return matches;
    }

    /// <summary>Waits until Mailpit has received a matching message and returns it.</summary>
    public static async ValueTask<JsonElement> WaitForEmailAsync(
        this AppFixture app,
        string recipient,
        string subject,
        CancellationToken cancellationToken,
        string? text = null
    )
    {
        DateTime timeoutAt = DateTime.UtcNow.AddSeconds(45);
        do
        {
            IReadOnlyList<JsonElement> messages = await app.FindEmailsAsync(recipient, subject, text, cancellationToken);
            if(messages.Count > 0)
            {
                return messages[0];
            }
            await Task.Delay(PollInterval, cancellationToken);
        }
        while(DateTime.UtcNow < timeoutAt);

        EmailOutboxEntity? outboxItem = await app.ExecuteDbContextAsync(async db =>
            await db.EmailOutbox.Where(item => item.Recipient == recipient && item.Subject == subject)
                .OrderByDescending(item => item.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken));
        throw new TimeoutException(
            $"No email with subject '{subject}' was received for '{recipient}'. "
            + $"Outbox state: sent at {outboxItem?.SentAt}, attempts {outboxItem?.Attempts}, last error '{outboxItem?.LastError}'."
        );
    }

    /// <summary>Returns the plain-text body of a Mailpit message.</summary>
    public static async ValueTask<string> GetEmailTextAsync(this AppFixture app, JsonElement message, CancellationToken cancellationToken)
    {
        string messageId = message.GetProperty("ID").GetString()!;
        using HttpResponseMessage response = await app.MailpitHttpClient.GetAsync($"/api/v1/message/{messageId}", cancellationToken);
        response.EnsureSuccessStatusCode();
        using JsonDocument content = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return content.RootElement.GetProperty("Text").GetString()!;
    }

    /// <summary>Waits until the outbox has no unsent messages, so everything queued so far has reached Mailpit.</summary>
    public static async ValueTask WaitForOutboxDeliveredAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        DateTime timeoutAt = DateTime.UtcNow.AddSeconds(45);
        do
        {
            bool pending = await app.ExecuteDbContextAsync(async db => await db.EmailOutbox.AnyAsync(item => item.SentAt == null, cancellationToken));
            if(!pending)
            {
                return;
            }
            await Task.Delay(PollInterval, cancellationToken);
        }
        while(DateTime.UtcNow < timeoutAt);
        throw new TimeoutException("The email outbox still has unsent messages.");
    }
}
