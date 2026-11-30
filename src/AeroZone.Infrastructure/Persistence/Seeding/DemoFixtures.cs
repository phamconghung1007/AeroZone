using AeroZone.Domain;

namespace AeroZone.Infrastructure.Persistence.Seeding;

internal static class DemoFixtures
{
    public const string Password = "123456";
    public const string WalkInName = "Khách lẻ";

    public static readonly string[] Branches = ["Cầu Giấy", "Đống Đa", "Thanh Xuân"];

    public static readonly (string Name, int Points, decimal Discount)[] Tiers =
        [("Đồng", 0, 0m), ("Bạc", 500, 5m), ("Vàng", 1500, 10m)];

    public static readonly (string Username, string Name, Role Role, string? Branch)[] Users =
    [
        ("admin", "Hệ Thống Admin", Role.Admin, null),
        ("manager1", "Nguyễn Văn Quản Lý", Role.Manager, "Cầu Giấy"),
        ("manager2", "Trần Thị Quản Lý", Role.Manager, "Đống Đa"),
        ("manager3", "Lê Văn Quản Lý", Role.Manager, "Thanh Xuân"),
        ("staff1_1", "Lê Thu Staff", Role.Staff, "Cầu Giấy"),
        ("staff1_2", "Hoàng Nam Staff", Role.Staff, "Cầu Giấy"),
        ("staff2_1", "Vũ Minh Staff", Role.Staff, "Đống Đa"),
        ("staff3_1", "Bùi Hằng Staff", Role.Staff, "Thanh Xuân"),
        ("customer1", "Nguyễn Văn An", Role.Customer, null),
        ("customer2", "Trần Thị Bình", Role.Customer, null),
        ("customer3", "Lê Hoàng Cường", Role.Customer, null)
    ];

    public static readonly (string Username, string Phone, string Tier, int Points)[] Customers =
        [("customer1", "0900000001", "Vàng", 1600), ("customer2", "0900000002", "Bạc", 750), ("customer3", "0900000003", "Đồng", 120)];

    public static readonly (DayType Day, int Start, int End, decimal Rate)[] PriceRules =
    [
        (DayType.Weekday, 360, 1020, 80000m), (DayType.Weekday, 1020, 1260, 120000m), (DayType.Weekday, 1260, 1440, 80000m),
        (DayType.Weekend, 360, 1020, 100000m), (DayType.Weekend, 1020, 1260, 150000m), (DayType.Weekend, 1260, 1440, 100000m)
    ];

    public static readonly (string Key, string Value, string Description, int Min, int Max, int Step)[] Settings =
    [
        ("DepositPercent", "30", "Tỷ lệ tiền cọc (%)", 0, 100, 1),
        ("MinDurationMinutes", "60", "Thời lượng đặt sân tối thiểu (phút, cố định)", 60, 60, 30),
        ("MaxDurationMinutes", "240", "Thời lượng đặt sân tối đa (phút)", 60, 1080, 30),
        ("DepositDeadlineHours", "2", "Hạn thanh toán cọc (giờ)", 1, 24, 1),
        ("FreeCancelHours", "24", "Thời gian báo trước để hủy miễn phí (giờ)", 1, 168, 1),
        ("NoShowGraceMinutes", "30", "Ân hạn chờ khách đến (phút)", 0, 120, 1),
        ("MaxPendingPerCustomer", "3", "Số đơn online chờ cọc tối đa mỗi khách", 1, 20, 1),
        ("LoginMaxAttempts", "5", "Số lần đăng nhập sai trước khi khóa tạm", 3, 10, 1),
        ("LoginLockoutMinutes", "15", "Thời gian khóa đăng nhập (phút)", 1, 120, 1),
        ("BankTransferGraceMinutes", "10", "Ân hạn tiếp nhận chuyển khoản (phút)", 0, 60, 1),
        ("MinOnlineLeadMinutes", "30", "Thời gian đặt sân online trước giờ chơi tối thiểu (phút)", 30, 1440, 30)
    ];

    public static string OpeningKey(string username) => $"seed:opening:{username}";

    public static string CourtName(int number) => $"Sân {number:00}";
}
