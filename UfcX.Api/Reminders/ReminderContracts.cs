namespace UfcX.Api.Reminders;

public record NotificationInfo(long Id, string Type, string Title, string Body, DateOnly? RelatedDate,
    long? MemberId, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);
