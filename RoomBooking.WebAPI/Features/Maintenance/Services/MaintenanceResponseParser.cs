using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErrorOr;
using RoomBooking.Data.Entities.Maintenance;

namespace RoomBooking.WebAPI.Features.Maintenance.Services;

/// <summary>
/// Reads the maintenance service's answer: a JSON array of objects with <c>externalId</c>, <c>roomId</c>, <c>start</c> and
/// <c>end</c> (other properties are ignored). The list is accepted only as a whole: any problem rejects all of it, so a partly
/// broken answer never replaces part of the schedule.
/// </summary>
public static partial class MaintenanceResponseParser
{
    public const string ExternalIdProperty = "externalId";
    public const string RoomIdProperty = "roomId";
    public const string StartProperty = "start";
    public const string EndProperty = "end";
    /// <summary>At most this many problems are reported; one is enough to reject the list.</summary>
    public const int MaxReportedErrors = 20;

    /// <summary>An ISO 8601 time must state its offset (<c>Z</c> or <c>±hh:mm</c>): a time without one is ambiguous.</summary>
    [GeneratedRegex(@"(Z|[+-]\d{2}:?\d{2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OffsetSuffix();

    public static ErrorOr<IReadOnlyList<MaintenanceWindowData>> Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch(JsonException exception)
        {
            return MaintenanceErrors.SourceResponseInvalid($"the body is not JSON ({exception.Message})");
        }

        using(document)
        {
            if(document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return MaintenanceErrors.SourceResponseInvalid($"the body is a JSON {document.RootElement.ValueKind}, not an array of windows");
            }

            List<Error> errors = [];
            List<MaintenanceWindowData> windows = [];
            //The database compares ids without case (its unique index too), so duplicates are found the same way.
            Dictionary<string, int> indexByExternalId = new(StringComparer.OrdinalIgnoreCase);
            int index = 0;
            foreach(JsonElement element in document.RootElement.EnumerateArray())
            {
                MaintenanceWindowData? window = ParseWindow(element, index, errors);
                if(window is not null)
                {
                    if(indexByExternalId.TryGetValue(window.ExternalId, out int firstIndex))
                    {
                        errors.Add(MaintenanceErrors.SourceResponseInvalid(
                            $"[{index}].{ExternalIdProperty} '{window.ExternalId}' repeats the id of [{firstIndex}]"
                        ));
                    }
                    else
                    {
                        indexByExternalId.Add(window.ExternalId, index);
                        windows.Add(window);
                    }
                }
                index++;
            }

            if(errors.Count > 0)
            {
                return errors.Take(MaxReportedErrors).ToList();
            }
            return windows;
        }
    }

    private static MaintenanceWindowData? ParseWindow(JsonElement element, int index, List<Error> errors)
    {
        if(element.ValueKind != JsonValueKind.Object)
        {
            errors.Add(MaintenanceErrors.SourceResponseInvalid($"[{index}] is a JSON {element.ValueKind}, not a window object"));
            return null;
        }

        int errorCount = errors.Count;
        string? externalId = ReadString(element, index, ExternalIdProperty, errors);
        if(externalId is not null)
        {
            if(string.IsNullOrWhiteSpace(externalId))
            {
                errors.Add(MaintenanceErrors.SourceResponseInvalid($"[{index}].{ExternalIdProperty} is empty"));
            }
            else if(externalId.Length > MaintenanceWindowEntityConstraints.ExternalIdMaxLength)
            {
                errors.Add(MaintenanceErrors.SourceResponseInvalid(
                    $"[{index}].{ExternalIdProperty} is longer than {MaintenanceWindowEntityConstraints.ExternalIdMaxLength} characters"
                ));
            }
        }

        Guid roomId = Guid.Empty;
        string? roomIdText = ReadString(element, index, RoomIdProperty, errors);
        if(roomIdText is not null && (!Guid.TryParse(roomIdText, CultureInfo.InvariantCulture, out roomId) || roomId == Guid.Empty))
        {
            errors.Add(MaintenanceErrors.SourceResponseInvalid($"[{index}].{RoomIdProperty} '{roomIdText}' is not a room id"));
        }

        DateTimeOffset? start = ReadUtcTime(element, index, StartProperty, errors);
        DateTimeOffset? end = ReadUtcTime(element, index, EndProperty, errors);
        if(start is not null && end is not null && end <= start)
        {
            errors.Add(MaintenanceErrors.SourceResponseInvalid($"[{index}].{EndProperty} is not later than {StartProperty}"));
        }

        if(errors.Count > errorCount)
        {
            return null;
        }
        return new MaintenanceWindowData(externalId!, roomId, start!.Value, end!.Value);
    }

    private static string? ReadString(JsonElement element, int index, string property, List<Error> errors)
    {
        if(!element.TryGetProperty(property, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            errors.Add(MaintenanceErrors.SourceResponseInvalid($"[{index}].{property} is missing"));
            return null;
        }
        if(value.ValueKind != JsonValueKind.String)
        {
            errors.Add(MaintenanceErrors.SourceResponseInvalid($"[{index}].{property} is a JSON {value.ValueKind}, not a string"));
            return null;
        }
        return value.GetString();
    }

    private static DateTimeOffset? ReadUtcTime(JsonElement element, int index, string property, List<Error> errors)
    {
        string? text = ReadString(element, index, property, errors);
        if(text is null)
        {
            return null;
        }
        if(!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset time) || !OffsetSuffix().IsMatch(text))
        {
            errors.Add(MaintenanceErrors.SourceResponseInvalid($"[{index}].{property} '{text}' is not an ISO 8601 time with an offset"));
            return null;
        }
        if(time.Offset != TimeSpan.Zero)
        {
            errors.Add(MaintenanceErrors.SourceResponseInvalid($"[{index}].{property} '{text}' is not in UTC"));
            return null;
        }
        return time;
    }
}
