namespace AeroZone.Application.Abstractions;

public enum DeliveryStatus
{
    Accepted,
    Rejected,
    Uncertain
}

public sealed record EmailMessage(string Destination, string Subject, string Body)
{
    public override string ToString() => nameof(EmailMessage);
}

public sealed record SmsMessage(string Destination, string Body)
{
    public override string ToString() => nameof(SmsMessage);
}

public interface IEmailSender
{
    Task<DeliveryStatus> SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

public interface ISmsSender
{
    Task<DeliveryStatus> SendAsync(SmsMessage message, CancellationToken cancellationToken);
}
