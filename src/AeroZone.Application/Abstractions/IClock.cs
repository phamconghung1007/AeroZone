namespace AeroZone.Application.Abstractions;

public interface IClock
{
    // The current instant expressed in Vietnam's time zone.
    DateTimeOffset Now { get; }
}
