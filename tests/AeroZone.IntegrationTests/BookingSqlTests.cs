using System.Data.Common;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed partial class BookingSqlTests(SqlServerFixture fixture, ITestOutputHelper output)
{
    private static readonly DateTime Wednesday = new(2026, 12, 9);
    private static readonly BookingContact CounterContact = new("  Khách thử nghiệm  ", null, "  Ghi chú riêng  ");
    private static readonly BookingContact OnlineContact = new("Khách trực tuyến", "+84987654321", null);
    private static string NewBookingKey() => Guid.NewGuid().ToString("N");

    [Fact]
    public Task AvailabilityAndPreviewUseDayNeighborsWithoutWritingOrExposingOwners() => WithScenarioAsync(async s =>
    {
        var bookingCount = await s.Db.Bookings.CountAsync();
        var auditCount = await s.Db.AuditLogs.CountAsync();
        using var root = new AeroZoneWebApplicationFactory();
        using var scope = root.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IBookingService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAvailabilityService>());

        var otherCourt = await s.Db.Courts.Where(x => x.BranchId == s.Branch.Id && x.Id != s.Court.Id).FirstAsync();
        otherCourt.IsActive = false;
        var expired = Stored(s, s.Court.Id, 780, 840, BookingStatus.Pending);
        expired.Channel = BookingChannel.Online;
        expired.ContactPhone = "0900000001";
        expired.DepositDeadlineAt = expired.HoldExpiresAt = Wednesday.AddDays(-1).AddHours(7);
        s.Db.Bookings.AddRange(Stored(s, s.Court.Id, 480, 540, BookingStatus.Completed),
            Stored(s, s.Court.Id, 660, 720, BookingStatus.NoShow),
            expired,
            Stored(s, s.Court.Id, 990, 1050, BookingStatus.Cancelled),
            Stored(s, otherCourt.Id, 540, 600, BookingStatus.Confirmed),
            Stored(s, s.Court.Id, 540, 600, BookingStatus.Confirmed, days: 1));
        await s.Db.SaveChangesAsync();

        var online = s.Availability(s.CustomerUser);
        var grid = Ok(await online.ReadOnlineAsync(new(s.Branch.Id, DateOnly.FromDateTime(Wednesday)), default));
        Assert.DoesNotContain(grid.Courts, x => x.Court.Id == otherCourt.Id);
        var court = Assert.Single(grid.Courts, x => x.Court.Id == s.Court.Id);
        Assert.Equal(36, court.Slots.Count);
        Assert.Equal(Wednesday.AddDays(1), court.Slots[^1].End);
        Assert.Equal(new[] { 480, 510, 660, 690, 780, 810 }, court.Slots.Where(x => x.Occupied)
            .Select(x => (int)(x.Start - Wednesday).TotalMinutes));
        var json = System.Text.Json.JsonSerializer.Serialize(grid);
        Assert.DoesNotContain("Contact", json);
        Assert.DoesNotContain("CustomerId", json);
        Assert.DoesNotContain("Private owner data", json);
        var request = new AvailabilityRequest(s.Branch.Id, DateOnly.FromDateTime(Wednesday), s.Court.Id, At(570, 630));
        Assert.Equal("BKG_GAP_30", Ok(await online.ReadOnlineAsync(request, default)).Candidate!.Error?.Code);
        Assert.Equal("BKG_GAP_30", Ok(await online.ReadOnlineAsync(request with { Candidate = At(540, 630) }, default)).Candidate!.Error?.Code);
        Assert.True(Ok(await online.ReadOnlineAsync(request with { Candidate = At(540, 600) }, default)).Candidate!.IsSuccess);
        Assert.Equal("BKG_DURATION_MIN", Ok(await online.ReadOnlineAsync(request with { Candidate = At(540, 570) }, default)).Candidate!.Error?.Code);
        Assert.Equal("BKG_GAP_30", Ok(await online.ReadOnlineAsync(request with { Candidate = At(1320, 1410) }, default)).Candidate!.Error?.Code);
        Assert.Equal("BKG_OVERLAP", (await s.Booking(s.CustomerUser).PreviewOnlineAsync(new(s.Court.Id, At(780, 840)), default)).Error?.Code);
        Assert.Equal("BKG_FORBIDDEN", (await s.Availability(s.Staff).ReadCounterAsync(request with { BranchId = s.OtherCourt.BranchId, CourtId = null, Candidate = null }, default)).Error?.Code);
        Assert.Equal("BKG_FORBIDDEN", (await s.Availability(null).ReadOnlineAsync(request, default)).Error?.Code);
        var quote = Ok(await s.Booking(s.CustomerUser).PreviewOnlineAsync(new(s.Court.Id, At(990, 1110)), default)).Quote;
        Assert.Equal((220000m, 198000m, 60000m), (quote.OriginalAmount, quote.FinalAmount, quote.DepositAmount));
        Assert.Equal(bookingCount + 6, await s.Db.Bookings.CountAsync());
        Assert.Equal(auditCount, await s.Db.AuditLogs.CountAsync());
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync());
        Assert.Empty(await s.Db.BookingPriceDetails.ToArrayAsync());
        Assert.Empty(await s.Db.Payments.ToArrayAsync());
    });

    [Fact]
    public Task CounterCreatePersistsExactQuotesAndKeepsHistoricalSnapshots() => WithScenarioAsync(async s =>
    {
        s.Customer.PhoneNumber = null;
        s.Customer.PhoneVerifiedAt = null;
        await s.Db.SaveChangesAsync();
        var service = s.Booking(s.Staff);
        var pick = new CounterCustomerSelection(s.Customer.Id);
        var slot = new BookingSlot(s.Court.Id, At(990, 1110));
        var created = Ok(await service.CreateCounterAsync(slot, pick, CounterContact, NewBookingKey(), Guid.NewGuid(), default));
        var row = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == created.Id);
        Assert.Equal("BK20261209-001", row.BookingCode);
        Assert.Equal((220000m, 10m, 198000m, 60000m), (row.OriginalAmount, row.DiscountPercent, row.FinalAmount, row.DepositAmount));
        Assert.Equal((BookingStatus.Pending, BookingChannel.Counter, BookingType.Single, s.Staff.Id),
            (row.Status, row.Channel, row.BookingType, row.CreatedByUserId!.Value));
        Assert.Equal("Khách thử nghiệm", row.ContactName);
        Assert.Equal("Ghi chú riêng", row.Notes);
        Assert.Null(row.ContactPhone);
        Assert.Null(row.DepositDeadlineAt);
        Assert.Null(row.HoldExpiresAt);
        Assert.Equal((30m, 2, 24, 30, 10), (row.DepositPercentSnapshot, row.DepositDeadlineHoursSnapshot,
            row.FreeCancelHoursSnapshot, row.NoShowGraceMinutesSnapshot, row.BankTransferGraceMinutesSnapshot));
        await AssertBlocksAsync(s.Db, row, [40000m, 60000m, 60000m, 60000m]);
        var preview = Ok(await service.PreviewCounterAsync(new(s.Court.Id, At(990, 1050, 7)), pick, default));
        Assert.Equal(100000m, preview.Quote.OriginalAmount);
        var rate = await s.Db.PriceRules.SingleAsync(x => x.DayType == DayType.Weekday && x.StartMinute == 360);
        rate.PricePerHour = 80001m;
        await s.Db.SaveChangesAsync();
        var fractional = Ok(await service.CreateCounterAsync(new(s.Court.Id, At(990, 1050, 7)), pick, CounterContact, NewBookingKey(), Guid.NewGuid(), default));
        var fractionalRow = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == fractional.Id);
        Assert.Equal((100001m, 90001m, 28000m), (fractionalRow.OriginalAmount, fractionalRow.FinalAmount, fractionalRow.DepositAmount));
        await AssertBlocksAsync(s.Db, fractionalRow, [40000.5m, 60000m]);
        var weekend = Ok(await service.CreateCounterAsync(new(s.Court.Id, At(990, 1110, 3)), pick, CounterContact, NewBookingKey(), Guid.NewGuid(), default));
        Assert.Equal((275000m, 247500m, 75000m), (weekend.Snapshot.Quote.OriginalAmount, weekend.Snapshot.Quote.FinalAmount, weekend.Snapshot.Quote.DepositAmount));
        await s.SetSettingsAsync(("DepositPercent", "0"), ("FreeCancelHours", "48"), ("NoShowGraceMinutes", "45"), ("BankTransferGraceMinutes", "20"));
        var tier = await s.Db.MembershipTiers.SingleAsync(x => x.Id == s.Customer.MembershipTierId);
        tier.DiscountPercent = 5m;
        s.Customer.FullName = "Thay đổi hồ sơ";
        await s.Db.SaveChangesAsync();
        var zero = Ok(await service.CreateCounterAsync(new(s.Court.Id, At(990, 1050, 14)), pick, CounterContact, NewBookingKey(), Guid.NewGuid(), default));
        var zeroRow = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == zero.Id);
        Assert.Equal((BookingStatus.Confirmed, 0m, 5m, 0m, 48, 45, 20),
            (zeroRow.Status, zeroRow.DepositAmount, zeroRow.DiscountPercent, zeroRow.DepositPercentSnapshot,
                zeroRow.FreeCancelHoursSnapshot, zeroRow.NoShowGraceMinutesSnapshot, zeroRow.BankTransferGraceMinutesSnapshot));
        var old = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == row.Id);
        Assert.Equal((row.ContactName, row.FinalAmount, 30m, 24, 30, 10), (old.ContactName, old.FinalAmount, old.DepositPercentSnapshot,
            old.FreeCancelHoursSnapshot, old.NoShowGraceMinutesSnapshot, old.BankTransferGraceMinutesSnapshot));
        var audits = await s.Db.AuditLogs.Where(x => x.Action == "Booking.Created").ToArrayAsync();
        Assert.Equal(4, audits.Length);
        Assert.All(audits, x =>
        {
            Assert.Equal(AuditOutcome.Succeeded, x.Outcome);
            Assert.Equal(s.Staff.Id, x.UserId);
            Assert.Equal(s.Branch.Id, x.ActorBranchId);
            Assert.DoesNotContain("Ghi chú riêng", x.NewValues);
            Assert.DoesNotContain("Khách thử nghiệm", x.NewValues);
            Assert.True(BookingRequest.IsValidKey(x.RequestKey));
        });
        await AssertNoLedgerAsync(s.Db);
    });

    [Fact]
    public Task OnlineOwnIdentityLeadContactAndCounterPaymentDeadlinesUseCurrentState() => WithScenarioAsync(async s =>
    {
        var slot = new BookingSlot(s.OtherCourt.Id, At(540, 600));
        s.Clock.Now = new(Wednesday.AddHours(8).AddMinutes(30).AddSeconds(1), TimeSpan.FromHours(7));
        var customer = s.Booking(s.CustomerUser, claimCustomer: int.MaxValue);
        Assert.Equal("BKG_FORBIDDEN", (await s.Booking(s.Staff).CreateOnlinePayAtCounterAsync(slot, OnlineContact, NewBookingKey(), Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal("BKG_FORBIDDEN", (await customer.CreateCounterAsync(slot, new(s.Customer.Id), CounterContact, NewBookingKey(), Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal("BKG_PAST", (await customer.CreateOnlinePayAtCounterAsync(slot, OnlineContact, NewBookingKey(), Guid.NewGuid(), default)).Error?.Code);
        s.Clock.Now = s.Clock.Now.AddSeconds(-1).AddMilliseconds(999);
        Assert.Equal("BKG_CONTACT_REQUIRED", (await customer.CreateOnlinePayAtCounterAsync(slot, OnlineContact with { Phone = null }, NewBookingKey(), Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal("BKG_CONTACT_REQUIRED", (await customer.CreateOnlinePayAtCounterAsync(slot, OnlineContact with { Name = " " }, NewBookingKey(), Guid.NewGuid(), default)).Error?.Code);
        foreach (var bad in new[] { OnlineContact with { Phone = "09invalid" }, OnlineContact with { Name = new string('x', 101) },
                     OnlineContact with { Notes = new string('x', 501) } })
            Assert.Equal("VAL_FORMAT", (await customer.CreateOnlinePayAtCounterAsync(slot, bad, NewBookingKey(), Guid.NewGuid(), default)).Error?.Code);
        Assert.Empty(await s.Db.Bookings.ToArrayAsync());
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync());
        var created = Ok(await customer.CreateOnlinePayAtCounterAsync(slot, OnlineContact, NewBookingKey(), Guid.NewGuid(), default));
        var row = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == created.Id);
        Assert.Equal((s.Customer.Id, s.CustomerUser.Id, s.OtherCourt.Id), (row.CustomerId, row.CreatedByUserId!.Value, row.CourtId));
        Assert.Equal((BookingStatus.Pending, BookingChannel.Online), (row.Status, row.Channel));
        Assert.Equal(Wednesday.AddHours(9), row.DepositDeadlineAt);
        Assert.Equal(row.DepositDeadlineAt, row.HoldExpiresAt);
        Assert.Equal(Wednesday.AddHours(8).AddMinutes(30), row.CreatedAt);
        Assert.Equal("0987654321", row.ContactPhone);
        Assert.Null(row.PayRef);
        Assert.Null(row.BankBinSnapshot);
        Assert.Null(row.BankAccountNumberSnapshot);
        Assert.Null(row.BankAccountNameSnapshot);
        Assert.Null(row.BankNameSnapshot);
        var profile = await s.Db.Customers.AsNoTracking().SingleAsync(x => x.Id == s.Customer.Id);
        Assert.Equal(s.Customer.PhoneNumber, profile.PhoneNumber);
        Assert.Equal(s.Customer.PhoneVerifiedAt, profile.PhoneVerifiedAt);
        Assert.Equal(s.CustomerUser.SecurityStamp, await s.Db.Users.Where(x => x.Id == s.CustomerUser.Id).Select(x => x.SecurityStamp).SingleAsync());
        var later = Ok(await customer.CreateOnlinePayAtCounterAsync(new(s.OtherCourt.Id, At(540, 600, 1)), OnlineContact, NewBookingKey(), Guid.NewGuid(), default));
        Assert.Equal(Wednesday.AddHours(10).AddMinutes(30), later.DepositDeadlineAt);
        Assert.Equal(later.DepositDeadlineAt, later.HoldExpiresAt);
        await s.SetSettingsAsync(("DepositPercent", "0"));
        var zero = Ok(await customer.CreateOnlinePayAtCounterAsync(new(s.OtherCourt.Id, At(540, 600, 2)), OnlineContact, NewBookingKey(), Guid.NewGuid(), default));
        Assert.Equal(BookingStatus.Confirmed, zero.Status);
        var zeroRow = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == zero.Id);
        Assert.Null(zeroRow.DepositDeadlineAt);
        Assert.Null(zeroRow.HoldExpiresAt);
        Assert.Null(zeroRow.PayRef);
        Assert.Equal(0m, zeroRow.DepositAmount);
        await AssertNoLedgerAsync(s.Db);
    });

    [Fact]
    public Task CounterScopeRequiresActorBoundExactLookupAndRevalidatesPhoneAndLifecycle() => WithScenarioAsync(async s =>
    {
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        var service = s.Booking(s.Staff);
        var other = await s.Db.Customers.SingleAsync(x => x.PhoneNumber == "0900000002");
        var selection = new CounterCustomerSelection(other.Id);
        Assert.Equal("BKG_FORBIDDEN", (await service.PreviewCounterAsync(slot, selection, default)).Error?.Code);
        var key = Guid.NewGuid();
        var adminKey = Guid.NewGuid();
        var adminProof = Ok(await s.Customers(s.Admin).LookupAsync(other.PhoneNumber, adminKey, default)).BookingSelectionProof;
        Assert.NotNull(adminProof);
        Assert.Equal("BKG_FORBIDDEN", (await service.PreviewCounterAsync(slot, new(other.Id, adminProof), default)).Error?.Code);
        var staffProof = Ok(await s.Customers(s.Staff).LookupAsync("+84900000002", key, default)).BookingSelectionProof;
        Assert.NotNull(staffProof);
        Assert.False((await s.Customers(s.Staff).FindAsync(other.Id, default)).IsSuccess);
        var proof = new CounterCustomerSelection(other.Id, staffProof);
        Assert.True((await service.PreviewCounterAsync(slot, proof, default)).IsSuccess);
        Assert.Equal("BKG_FORBIDDEN", (await service.CreateCounterAsync(slot with { CourtId = s.OtherCourt.Id }, proof, CounterContact, NewBookingKey(), Guid.NewGuid(), default)).Error?.Code);
        other.PhoneNumber = "0900000092";
        await s.Db.SaveChangesAsync();
        Assert.Equal("BKG_FORBIDDEN", (await service.CreateCounterAsync(slot, proof, CounterContact, NewBookingKey(), Guid.NewGuid(), default)).Error?.Code);
        key = Guid.NewGuid();
        staffProof = Ok(await s.Customers(s.Staff).LookupAsync(other.PhoneNumber, key, default)).BookingSelectionProof;
        Assert.NotNull(staffProof);
        proof = new(other.Id, staffProof);
        Assert.True((await service.CreateCounterAsync(slot, proof, CounterContact, NewBookingKey(), Guid.NewGuid(), default)).IsSuccess);
        Assert.True((await service.PreviewCounterAsync(slot with { Times = At(540, 600, 1) }, selection, default)).IsSuccess);
        var manager = await s.Db.Users.SingleAsync(x => x.Username == "manager1");
        Assert.True((await s.Booking(manager).PreviewCounterAsync(slot with { Times = At(540, 600, 1) }, selection, default)).IsSuccess);
        s.Staff.MustChangePassword = true;
        await s.Db.SaveChangesAsync();
        Assert.Equal("BKG_FORBIDDEN", (await service.PreviewCounterAsync(slot, selection, default)).Error?.Code);
        s.Staff.MustChangePassword = false;
        s.Staff.IsActive = false;
        await s.Db.SaveChangesAsync();
        Assert.Equal("BKG_FORBIDDEN", (await service.PreviewCounterAsync(slot, selection, default)).Error?.Code);
        s.Staff.IsActive = true;
        s.Staff.SecurityStamp = Guid.NewGuid().ToString("N").PadLeft(64, '0');
        await s.Db.SaveChangesAsync();
        Assert.Equal("BKG_FORBIDDEN", (await service.PreviewCounterAsync(slot, selection, default)).Error?.Code);
        Assert.Single(await s.Db.Bookings.ToArrayAsync());
        Assert.True(await s.Db.AuditLogs.AnyAsync(x => x.Action == "Booking.Created" && x.Outcome == AuditOutcome.Denied));
    });

    [Fact]
    public Task ExactLookupProofExpiresAndIsBoundToSessionActorAndCurrentAuthorization() => WithScenarioAsync(async s =>
    {
        const string session = "counter-session";
        var customer = await s.Db.Customers.SingleAsync(x => x.PhoneNumber == "0900000002");
        var other = await s.Db.Customers.SingleAsync(x => x.PhoneNumber == "0900000003");
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        var lookup = s.Customers(s.Staff, session);
        var booking = s.Booking(s.Staff, session: session);
        var failedCorrelation = Guid.NewGuid();
        Assert.False((await lookup.LookupAsync("0700000000", failedCorrelation, default)).IsSuccess);
        Assert.Equal("BKG_FORBIDDEN", (await booking.PreviewCounterAsync(slot, new(customer.Id, failedCorrelation), default)).Error?.Code);
        async Task<CounterCustomerSelection> SelectAsync()
        {
            var correlation = Guid.NewGuid();
            var token = Ok(await lookup.LookupAsync(customer.PhoneNumber, correlation, default)).BookingSelectionProof;
            Assert.NotNull(token);
            Assert.NotEqual(correlation, token);
            return new(customer.Id, token);
        }
        var proof = await SelectAsync();
        Assert.Equal("BKG_FORBIDDEN", (await booking.PreviewCounterAsync(slot, proof with { CustomerId = other.Id }, default)).Error?.Code);
        Assert.Equal("BKG_FORBIDDEN", (await s.Booking(s.Staff, session: "new-login").PreviewCounterAsync(slot, proof, default)).Error?.Code);
        var otherActor = await s.Db.Users.SingleAsync(x => x.Username == "staff1_2");
        Assert.Equal("BKG_FORBIDDEN", (await s.Booking(otherActor, session: session).PreviewCounterAsync(slot, proof, default)).Error?.Code);
        s.Clock.Now = s.Clock.Now.AddMinutes(4).AddSeconds(59);
        Assert.True((await booking.PreviewCounterAsync(slot, proof, default)).IsSuccess);
        s.Clock.Now = s.Clock.Now.AddSeconds(1);
        Assert.Equal("BKG_FORBIDDEN", (await booking.PreviewCounterAsync(slot, proof, default)).Error?.Code);
        proof = await SelectAsync();
        var replaced = await SelectAsync();
        Assert.Equal("BKG_FORBIDDEN", (await booking.PreviewCounterAsync(slot, proof, default)).Error?.Code);
        s.Proofs.Revoke(session);
        Assert.Equal("BKG_FORBIDDEN", (await booking.PreviewCounterAsync(slot, replaced, default)).Error?.Code);
        Assert.Null(Ok(await lookup.LookupAsync(customer.PhoneNumber, Guid.NewGuid(), default)).BookingSelectionProof);
        var current = Ok(await s.Customers(s.Staff, "reauthenticated").LookupAsync(customer.PhoneNumber, Guid.NewGuid(), default));
        var renewed = new CounterCustomerSelection(customer.Id, current.BookingSelectionProof);
        Assert.True((await s.Booking(s.Staff, session: "reauthenticated").PreviewCounterAsync(slot, renewed, default)).IsSuccess);
        s.Staff.SecurityStamp = Guid.NewGuid().ToString("N").PadLeft(64, '0');
        await s.Db.SaveChangesAsync();
        Assert.Equal("BKG_FORBIDDEN", (await s.Booking(s.Staff, session: "reauthenticated").PreviewCounterAsync(slot, renewed, default)).Error?.Code);
        var roleProof = Ok(await s.Customers(s.Staff, "reauthenticated").LookupAsync(customer.PhoneNumber, Guid.NewGuid(), default));
        s.Staff.Role = Role.Manager;
        await s.Db.SaveChangesAsync();
        Assert.Equal("BKG_FORBIDDEN", (await s.Booking(s.Staff, session: "reauthenticated").PreviewCounterAsync(
            slot, new(customer.Id, roleProof.BookingSelectionProof), default)).Error?.Code);
        var transfer = Ok(await s.Customers(s.Staff, "reauthenticated").LookupAsync(customer.PhoneNumber, Guid.NewGuid(), default));
        s.Staff.BranchId = s.OtherCourt.BranchId;
        await s.Db.SaveChangesAsync();
        Assert.Equal("BKG_FORBIDDEN", (await s.Booking(s.Staff, session: "reauthenticated").PreviewCounterAsync(
            slot with { CourtId = s.OtherCourt.Id }, new(customer.Id, transfer.BookingSelectionProof), default)).Error?.Code);
        customer.IsActive = false;
        await s.Db.SaveChangesAsync();
        var inactive = Ok(await s.Customers(s.Staff, "reauthenticated").LookupAsync(customer.PhoneNumber, Guid.NewGuid(), default));
        Assert.False(inactive.Active);
        Assert.Null(inactive.BookingSelectionProof);
        Assert.Empty(await s.Db.Bookings.ToArrayAsync());
    });

    [Fact]
    public Task SequenceUsesOperatingDayAcrossCourtsAndStopsAtMaximum() => WithScenarioAsync(async s =>
    {
        var service = s.Booking(s.Admin);
        var pick = new CounterCustomerSelection(s.Customer.Id);
        Task<Result<CreatedBooking>> Book(int court, int days) => service.CreateCounterAsync(new(court, At(540, 600, days)), pick, CounterContact, NewBookingKey(), Guid.NewGuid(), default);
        Assert.Equal("BK20261209-001", Ok(await Book(s.Court.Id, 0)).Code);
        Assert.Equal("BK20261209-002", Ok(await Book(s.OtherCourt.Id, 0)).Code);
        Assert.Equal("BK20261210-001", Ok(await Book(s.Court.Id, 1)).Code);
        var sequence = await s.Db.BookingCodeSequences.SingleAsync(x => x.BookingDate == DateOnly.FromDateTime(Wednesday.AddDays(1)));
        sequence.LastSequence = 999;
        await s.Db.SaveChangesAsync();
        Assert.Equal("BK20261210-1000", Ok(await Book(s.OtherCourt.Id, 1)).Code);
        var maxDate = DateOnly.FromDateTime(Wednesday.AddDays(2));
        s.Db.BookingCodeSequences.Add(new BookingCodeSequence { BookingDate = maxDate, LastSequence = 999_999_998 });
        await s.Db.SaveChangesAsync();
        Assert.Equal("BK20261211-999999999", Ok(await Book(s.Court.Id, 2)).Code);
        Assert.Equal("BKG_INVALID_STATE", (await Book(s.OtherCourt.Id, 2)).Error?.Code);
        Assert.Equal(999_999_999, await s.Db.BookingCodeSequences.Where(x => x.BookingDate == maxDate).Select(x => x.LastSequence).SingleAsync());
        Assert.Equal(5, await s.Db.Bookings.CountAsync());
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public Task SqlFailureRollsBackSequenceBookingBlocksAndSuccessAudit(int save) => WithScenarioAsync(async s =>
    {
        var date = DateOnly.FromDateTime(Wednesday);
        if (save != 1)
        {
            s.Db.BookingCodeSequences.Add(new BookingCodeSequence { BookingDate = date, LastSequence = 9 });
            await s.Db.SaveChangesAsync();
        }
        var result = await s.Booking(s.Staff, interceptor: new SqlFailureAfterSave(save)).CreateCounterAsync(
            new(s.Court.Id, At(540, 600)), new(s.Customer.Id), CounterContact, NewBookingKey(), Guid.NewGuid(), default);
        Assert.Equal("BKG_INVALID_STATE", result.Error?.Code);
        Assert.Empty(await s.Db.Bookings.ToArrayAsync());
        Assert.Empty(await s.Db.BookingPriceDetails.ToArrayAsync());
        var sequences = await s.Db.BookingCodeSequences.AsNoTracking().ToArrayAsync();
        if (save == 1)
            Assert.Empty(sequences);
        else
            Assert.Equal(9, Assert.Single(sequences).LastSequence);
        var failure = await s.Db.AuditLogs.SingleAsync(x => x.Action == "Booking.Created");
        Assert.Equal(AuditOutcome.Failed, failure.Outcome);
        Assert.Null(failure.RequestKey);
        var profile = await s.Db.Customers.AsNoTracking().SingleAsync(x => x.Id == s.Customer.Id);
        Assert.Equal((s.Customer.PhoneNumber, s.Customer.PhoneVerifiedAt, s.Customer.UserId, s.Customer.TotalPoints),
            (profile.PhoneNumber, profile.PhoneVerifiedAt, profile.UserId, profile.TotalPoints));
        await AssertNoLedgerAsync(s.Db);
    });

    [Fact]
    public Task MalformedStoredOccupancyFailsClosedWithoutCandidate() => WithScenarioAsync(async s =>
    {
        // Inject a legacy inconsistency in this disposable database only.
        await s.Db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.Bookings NOCHECK CONSTRAINT CK_Bookings_Slot;");
        s.Db.Bookings.Add(Stored(s, s.Court.Id, 541, 600, BookingStatus.Confirmed));
        await s.Db.SaveChangesAsync();
        var result = await s.Availability(s.Staff).ReadCounterAsync(new(s.Branch.Id, DateOnly.FromDateTime(Wednesday)), default);
        Assert.Equal("VAL_FORMAT", result.Error?.Code);
        Assert.Null(result.Data);
    });

    [Fact]
    public Task InvalidPricesFailClosedAndRuntimeGrantsDenyUnrelatedWrites() => WithScenarioAsync(async s =>
    {
        var invalid = await s.Db.PriceRules.SingleAsync(x => x.DayType == DayType.Weekday && x.StartMinute == 360);
        invalid.IsActive = false;
        await s.Db.SaveChangesAsync();
        var service = s.Booking(s.Staff);
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        Assert.Equal("PRC_NOT_COVERED", (await service.CreateCounterAsync(slot, new(s.Customer.Id), CounterContact, NewBookingKey(), Guid.NewGuid(), default)).Error?.Code);
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync());
        invalid.IsActive = true;
        await s.Db.SaveChangesAsync();
        Assert.True((await service.CreateCounterAsync(slot, new(s.Customer.Id), CounterContact, NewBookingKey(), Guid.NewGuid(), default)).IsSuccess);
        Assert.True((await service.CreateCounterAsync(slot with { Times = At(600, 660) }, new(s.Customer.Id), CounterContact, NewBookingKey(), Guid.NewGuid(), default)).IsSuccess);
        await using var connection = new SqlConnection(s.Runtime);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        foreach (var sql in new[] {
            "UPDATE dbo.Bookings SET PriceRevision=PriceRevision WHERE 1=0", "DELETE dbo.Bookings WHERE 1=0",
            "UPDATE dbo.BookingPriceDetails SET Amount=Amount WHERE 1=0", "DELETE dbo.BookingPriceDetails WHERE 1=0",
            "UPDATE dbo.BookingCodeSequences SET BookingDate=BookingDate WHERE 1=0", "DELETE dbo.BookingCodeSequences WHERE 1=0",
            "UPDATE dbo.Payments SET Amount=Amount WHERE 1=0", "DELETE dbo.Payments WHERE 1=0",
            "UPDATE dbo.RefundRequests SET BookingId=BookingId WHERE 1=0", "DELETE dbo.RefundRequests WHERE 1=0",
            "UPDATE dbo.PointTransactions SET Points=Points WHERE 1=0", "DELETE FROM dbo.PointTransactions WHERE 1=0",
            "UPDATE dbo.FixedSchedules SET EndDate=StartDate WHERE 1=0", "UPDATE dbo.BankTransactions SET Amount=Amount WHERE 1=0",
            "CREATE TABLE dbo.BookingPermissionProbe (Id int)" })
        {
            command.CommandText = sql;
            var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
            Assert.Contains(error.Number, new[] { 229, 230, 262 });
        }
    });

    private async Task WithScenarioAsync(Func<Scenario, Task> test) => await fixture.WithDatabaseAsync(async (db, _) =>
    {
        await SeedAsync(db);
        var staff = await db.Users.SingleAsync(x => x.Username == "staff1_1");
        var admin = await db.Users.SingleAsync(x => x.Username == "admin");
        var user = await db.Users.SingleAsync(x => x.Username == "customer1");
        var customer = await db.Customers.SingleAsync(x => x.UserId == user.Id);
        var branch = await db.Branches.SingleAsync(x => x.Id == staff.BranchId);
        customer.OriginBranchId = branch.Id;
        await db.SaveChangesAsync();
        var court = await db.Courts.Where(x => x.BranchId == branch.Id).OrderBy(x => x.Id).FirstAsync();
        var otherCourt = await db.Courts.Where(x => x.BranchId != branch.Id).OrderBy(x => x.Id).FirstAsync();
        var runtime = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
        using var proofs = new ExactPhoneSelectionProofs();
        await test(new(db, runtime, staff, admin, user, customer, branch, court, otherCourt, proofs));
    });

    private sealed record Scenario(AppDbContext Db, string Runtime, User Staff, User Admin, User CustomerUser,
        Customer Customer, Branch Branch, Court Court, Court OtherCourt, ExactPhoneSelectionProofs Proofs)
    {
        internal MutableClock Clock { get; } = new();

        internal SqlBookingService Booking(User? user, int? claimCustomer = null, IInterceptor? interceptor = null, string session = "current-session")
        {
            var current = Identity(user, claimCustomer, session);
            return new(Management(current, interceptor), current, Clock, Proofs);
        }

        internal SqlAvailabilityService Availability(User? user) => new(Management(Identity(user)), Clock);
        internal CustomerAdministration Customers(User user, string session = "current-session")
        {
            var current = Identity(user, session: session);
            return new(Management(current), current, Proofs);
        }
        internal ManagementStore Management(ICurrentUser user, IInterceptor? interceptor = null)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(Runtime);
            if (interceptor is not null)
                options.AddInterceptors(interceptor);
            return new(new PooledDbContextFactory<AppDbContext>(options.Options), user, Clock);
        }

        internal async Task SetSettingsAsync(params (string Key, string Value)[] changes)
        {
            foreach (var (key, value) in changes)
                (await Db.SystemSettings.SingleAsync(x => x.Key == key)).Value = value;
            await Db.SaveChangesAsync();
        }
    }

    private static ICurrentUser Identity(User? user, int? customer = null, string session = "current-session") => new TestIdentity(
        user is null ? null : new(user.Id, user.Username, user.Role, user.BranchId, customer), user?.SecurityStamp, user is null ? null : session);

    private sealed record TestIdentity(CurrentUserIdentity? Identity, string? SecurityStamp, string? SessionBinding) : ICurrentUser;

    private sealed class MutableClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(Wednesday.AddDays(-1).AddHours(8), TimeSpan.FromHours(7));
    }

    private sealed class SqlFailureAfterSave(int target) : SaveChangesInterceptor
    {
        private int saves;
        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context is { } db && db.Database.CurrentTransaction is not null && ++saves == target)
                await db.Database.ExecuteSqlRawAsync("THROW 51099, 'Isolated booking write failure.', 1;", cancellationToken);
            return result;
        }
    }

    private static BookingTimes At(int start, int end, int days = 0) =>
        new(Wednesday.AddDays(days).AddMinutes(start), Wednesday.AddDays(days).AddMinutes(end));

    private static T Ok<T>(Result<T> result) where T : class
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return Assert.IsType<T>(result.Data);
    }

    private static Booking Stored(Scenario s, int court, int start, int end, BookingStatus status, int days = 0)
    {
        var times = At(start, end, days);
        return new Booking
        {
            BookingCode = "BK-FIX-" + Guid.NewGuid().ToString("N")[..10],
            CourtId = court, CustomerId = s.Customer.Id, StartTime = times.Start, EndTime = times.End,
            CreatedAt = Wednesday.AddDays(-2), CreatedByUserId = s.Staff.Id, ContactName = "Private owner data",
            Status = status, Channel = BookingChannel.Counter, BookingType = BookingType.Single,
            PriceRevision = 1, DepositDeadlineHoursSnapshot = 2, FreeCancelHoursSnapshot = 24,
            CheckedInAt = status == BookingStatus.Completed ? times.Start : null,
            CompletedAt = status == BookingStatus.Completed ? times.End : null,
            CancelledAt = status == BookingStatus.Cancelled ? Wednesday.AddDays(-1) : null,
            CancelReason = status == BookingStatus.Cancelled ? "Đã hủy" : null
        };
    }

    private static async Task AssertBlocksAsync(AppDbContext db, Booking booking, decimal[] amounts)
    {
        var blocks = await db.BookingPriceDetails.AsNoTracking().Where(x => x.BookingId == booking.Id).OrderBy(x => x.StartTime).ToArrayAsync();
        Assert.Equal(amounts, blocks.Select(x => x.Amount));
        Assert.Equal(booking.EndTime, blocks[^1].EndTime);
        Assert.Equal(booking.OriginalAmount, Math.Round(blocks.Sum(x => x.Amount), 0, MidpointRounding.AwayFromZero));
        Assert.Equal(1, booking.PriceRevision);
        Assert.Equal(0m, booking.PaidAmount);
        for (var i = 0; i < blocks.Length; i++)
        {
            var block = blocks[i];
            Assert.Equal(booking.StartTime.AddMinutes(i * 30), block.StartTime);
            Assert.Equal(block.StartTime.AddMinutes(30), block.EndTime);
            Assert.Equal(amounts[i] * 2m, block.PricePerHour);
            Assert.Equal(1, block.Revision);
            Assert.True(block.IsCurrent);
        }
    }

    private static async Task AssertNoLedgerAsync(AppDbContext db)
    {
        Assert.Empty(await db.Payments.ToArrayAsync());
        Assert.Empty(await db.RefundRequests.ToArrayAsync());
        Assert.Empty(await db.BankTransactions.ToArrayAsync());
        Assert.Equal(3, await db.PointTransactions.CountAsync());
        Assert.Empty(await db.VerificationChallenges.ToArrayAsync());
    }
}
