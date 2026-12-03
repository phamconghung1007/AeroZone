using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public sealed record ManagementFilter(string? Search = null, bool? Active = null, int? BranchId = null,
    string? Sort = null, int Page = 1, CourtType? CourtType = null, Role? Role = null, bool? Locked = null);

public sealed record BranchChoice(int Id, string Name, bool IsActive);

public sealed record ManagementPage<T>(IReadOnlyList<T> Rows, int Page, int Total, IReadOnlyList<BranchChoice> Branches)
{
    public const int Size = 20;
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)Size));
}

public sealed record BranchRow(int Id, string Name, string Address, string Phone, bool IsActive, int Courts,
    string? BankName, string? AccountLastFour, byte[] Version);

public sealed record CourtRow(int Id, int BranchId, string BranchName, string Name, CourtType Type,
    bool IsActive, bool BranchActive, byte[] Version);

public sealed record UserRow(int Id, int? BranchId, string? BranchName, string Username, string FullName, Role Role,
    bool IsActive, DateTime? LockoutEnd, bool MustChangePassword, byte[] Version);

public sealed record BranchInput(string? Name, string? Address, string? Phone, bool IsActive);
public sealed record BranchBankInput(string? Name, string? Bin, string? Number, string? AccountName, bool Clear)
{
    public override string ToString() => nameof(BranchBankInput);
}
public sealed record CourtInput(int BranchId, string? Name, CourtType Type, bool IsActive);
public sealed record UserInput(int BranchId, string? Username, string? FullName, Role Role);
public sealed record TemporaryCredential(int UserId, string Password)
{
    public override string ToString() => nameof(TemporaryCredential);
}

public interface IManagementFailureAudit
{
    Task RecordBoundaryAsync(string action, int? target, Guid correlation, bool denied, CancellationToken ct);
}

public interface IBranchManagement
{
    Task<Result<ManagementPage<BranchRow>>> ListAsync(ManagementFilter filter, CancellationToken ct);
    Task<Result<BranchRow>> FindAsync(int id, CancellationToken ct);
    Task<Result<int>> SaveAsync(int? id, BranchInput input, byte[]? version, Guid correlation, CancellationToken ct);
    Task<Result<int>> SetActiveAsync(int id, bool active, byte[] version, Guid correlation, CancellationToken ct);
    Task<Result<int>> SetBankAsync(int id, BranchBankInput input, byte[] version, Guid correlation, CancellationToken ct);
}

public interface ICourtManagement
{
    Task<Result<ManagementPage<CourtRow>>> ListAsync(ManagementFilter filter, CancellationToken ct);
    Task<Result<CourtRow>> FindAsync(int id, CancellationToken ct);
    Task<Result<int>> SaveAsync(int? id, CourtInput input, byte[]? version, Guid correlation, CancellationToken ct);
    Task<Result<int>> SetActiveAsync(int id, bool active, byte[] version, Guid correlation, CancellationToken ct);
}

public interface IAvailableCourts
{
    Task<IReadOnlyList<CourtRow>> ListAsync(int branchId, CancellationToken ct);
}

public interface IUserAdministration
{
    Task<Result<ManagementPage<UserRow>>> ListAsync(ManagementFilter filter, CancellationToken ct);
    Task<Result<UserRow>> FindAsync(int id, CancellationToken ct);
    Task<Result<TemporaryCredential>> CreateAsync(UserInput input, Guid submission, Guid correlation, CancellationToken ct);
    Task<Result<int>> EditAsync(int id, UserInput input, byte[] version, Guid correlation, CancellationToken ct);
    Task<Result<int>> SetActiveAsync(int id, bool active, byte[] version, Guid correlation, CancellationToken ct);
    Task<Result<TemporaryCredential>> ResetAsync(int id, byte[] version, Guid submission, Guid correlation, CancellationToken ct);
    Task<Result<int>> UnlockAsync(int id, byte[] version, Guid correlation, CancellationToken ct);
}
