using AeroZone.Application.Abstractions;

namespace AeroZone.Infrastructure.Messaging;

public sealed class FakeEmailSender(
    DeliveryStatus status = DeliveryStatus.Accepted, Action<EmailMessage>? capture = null) : IEmailSender
{
    public Task<DeliveryStatus> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (status == DeliveryStatus.Accepted)
            capture?.Invoke(message);
        return Task.FromResult(status);
    }
}

public sealed class FakeSmsSender(
    DeliveryStatus status = DeliveryStatus.Accepted, Action<SmsMessage>? capture = null) : ISmsSender
{
    public Task<DeliveryStatus> SendAsync(SmsMessage message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (status == DeliveryStatus.Accepted)
            capture?.Invoke(message);
        return Task.FromResult(status);
    }
}
