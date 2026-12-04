using System.Globalization;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class BookingRequestTests
{
    [Fact]
    public void KeyAcceptsOnlyCanonicalLowercaseAsciiAndPhysicalLength()
    {
        Assert.True(BookingRequest.IsValidKey("0"));
        Assert.True(BookingRequest.IsValidKey(new string('z', 64)));
        Assert.All(new string?[] { null, "", new('a', 65), "A1", "a ", " a", "a-b", "a_b", "é", "ａ", "a\u0000", "١" },
            value => Assert.False(BookingRequest.IsValidKey(value)));
    }

    [Fact]
    public void CanonicalHashHasStableEncodingAndSeparatesBusinessFields()
    {
        var start = new DateTime(2026, 12, 9, 9, 0, 0);
        var times = new BookingTimes(start, start.AddHours(1));
        var slot = new BookingSlot(17, times);
        var contact = new BookingContact("Nguyễn | A", "0987654321", "a|b");
        var hash = BookingRequest.Hash(slot, 12, BookingChannel.Online, contact);
        Assert.Equal("B8ABC2AB52CFE1BA72258D8B46A5C86F63101172D1C55DCA436FA58AAF643327", hash);
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Equal(hash, BookingRequest.Hash(slot, 12, BookingChannel.Online, contact));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
        Assert.All(new[]
        {
            BookingRequest.Hash(slot with { CourtId = 18 }, 12, BookingChannel.Online, contact),
            BookingRequest.Hash(slot with { Times = times with { Start = start.AddMinutes(30) } }, 12, BookingChannel.Online, contact),
            BookingRequest.Hash(slot with { Times = times with { End = start.AddHours(2) } }, 12, BookingChannel.Online, contact),
            BookingRequest.Hash(slot, 13, BookingChannel.Online, contact),
            BookingRequest.Hash(slot, 12, BookingChannel.Counter, contact),
            BookingRequest.Hash(slot, 12, BookingChannel.Online, contact with { Name = "Nguyễn | A|" }),
            BookingRequest.Hash(slot, 12, BookingChannel.Online, contact with { Phone = "0987654322" }),
            BookingRequest.Hash(slot, 12, BookingChannel.Online, contact with { Notes = null })
        }, different => Assert.NotEqual(hash, different));
        Assert.True(BookingRequest.IsValidText("Tiếng Việt 🏸"));
        Assert.False(BookingRequest.IsValidText("\ud800"));
        Assert.False(BookingRequest.IsValidText("\udfff"));
    }
}
