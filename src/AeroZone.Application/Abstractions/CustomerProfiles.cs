using AeroZone.Application.Common;

namespace AeroZone.Application.Abstractions;

public sealed record CustomerFilter(string? Search = null, bool? Active = null, int? TierId = null, int Page = 1, bool Descending = false);
public sealed record CustomerRow(int Id, string Name, string? Email, string? Phone, bool EmailVerified, bool PhoneVerified,
    int? OriginBranchId, bool Linked, bool Active, bool WalkIn, string Tier, int Points, byte[] Version)
{
    public override string ToString() => nameof(CustomerRow);
}
public sealed record CounterCustomerInput(string? Name, string? Email, string? Phone, int? OriginBranchId, bool ContactFieldsPresent)
{
    public override string ToString() => nameof(CounterCustomerInput);
}
public sealed record CustomerLookup(int Id, string MaskedName, bool Active, string Tier)
{
    public Guid? BookingSelectionProof { get; init; }
    public override string ToString() => nameof(CustomerLookup);
}
public sealed record CustomerTierChoice(int Id, string Name);
public sealed record BookingCustomerChoice(int Id, string Name, string? Phone)
{
    public override string ToString() => nameof(BookingCustomerChoice);
}
public sealed record CustomerList(ManagementPage<CustomerRow> Page, IReadOnlyList<CustomerTierChoice> Tiers);

public interface ICustomerOperations
{
    Task<Result<CustomerList>> ListAsync(CustomerFilter filter, CancellationToken ct);
    Task<Result<CustomerRow>> FindAsync(int id, CancellationToken ct);
    Task<Result<IReadOnlyList<BookingCustomerChoice>>> SearchForBookingAsync(string? query, CancellationToken ct);
    Task<Result<CustomerLookup>> LookupAsync(string? phone, Guid correlation, CancellationToken ct);
    Task<Result<int>> SaveAsync(int? id, CounterCustomerInput input, byte[]? version, Guid correlation, CancellationToken ct);
    Task<Result<int>> DeactivateAsync(int id, byte[] version, Guid correlation, CancellationToken ct);
}

public interface ICustomerProfile
{
    Task<Result<CustomerRow>> GetAsync(int? requestedId, CancellationToken ct);
    Task<Result<int>> RenameAsync(string? name, byte[] version, Guid correlation, CancellationToken ct);
}
