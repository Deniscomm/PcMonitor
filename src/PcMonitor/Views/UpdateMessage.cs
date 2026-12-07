namespace PcMonitor.Views;

public sealed record UpdateMessage(string Title, string Body, DateTimeOffset PublishedAt);
