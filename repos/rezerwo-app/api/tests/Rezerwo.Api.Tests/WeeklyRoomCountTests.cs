using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;
using Rezerwo.Api.Rooms;

namespace Rezerwo.Api.Tests;

[TestFixture]
public sealed class WeeklyRoomCountTests
{
    private const int Warsaw = 1; // room "Wisła", Europe/Warsaw
    private const int WarsawBoard = 3; // "Warta", equipment: tablica
    private const int Lisbon = 7; // room "Tejo", Europe/Lisbon

    private static ApiFactory Start(string? now = null, bool clearBookings = true)
    {
        var app = new ApiFactory();
        if (now is not null)
            app.Clock.AdjustTime(DateTimeOffset.Parse(now));
        _ = app.Server; // starts the host and seeds relative to the clock
        if (clearBookings)
            using (var c = app.Services.GetRequiredService<Db>().Open())
                c.Execute("DELETE FROM bookings");
        return app;
    }

    private static void Insert(
        ApiFactory app,
        int room,
        string startUtc,
        string status = "confirmed",
        int durationMinutes = 60
    )
    {
        var start = DateTime.SpecifyKind(
            DateTimeOffset.Parse(startUtc).UtcDateTime,
            DateTimeKind.Utc
        );
        using var c = app.Services.GetRequiredService<Db>().Open();
        c.Execute(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,created_at_utc) "
                + "VALUES(@room,1,1,'t',1,@start,@end,@status,0,0,@start)",
            new
            {
                room,
                start,
                end = start.AddMinutes(durationMinutes),
                status,
            }
        );
    }

    private static async Task<JsonElement[]> GetRooms(ApiFactory app, string query = "")
    {
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        return (await client.GetFromJsonAsync<JsonElement[]>("/rooms" + query))!;
    }

    private static async Task<Dictionary<int, int>> Counts(ApiFactory app, string query = "") =>
        (await GetRooms(app, query)).ToDictionary(
            r => r.GetProperty("id").GetInt32(),
            r => r.GetProperty("weekly_booking_count").GetInt32()
        );

    [Test]
    public async Task Seed_counts_with_default_clock()
    {
        using var app = Start(clearBookings: false);
        var counts = await Counts(app);
        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 4,
                    [2] = 4,
                    [3] = 4,
                    [4] = 4,
                    [5] = 4,
                    [7] = 0,
                    [8] = 0,
                    [9] = 0,
                }
            )
        );
        Assert.That(counts.ContainsKey(6), Is.False, "inactive room is not listed");
    }

    [Test]
    public async Task Rooms_without_bookings_have_zero()
    {
        using var app = Start();
        Assert.That((await Counts(app)).Values, Is.All.EqualTo(0));
    }

    [Test]
    public async Task Warsaw_and_Lisbon_use_their_own_zones()
    {
        // 2026-12-07 05:30Z is Monday 06:30 in Warsaw (this week) and 05:30 in Lisbon (previous week).
        using var app = Start("2026-12-09T10:00:00Z");
        Insert(app, Warsaw, "2026-12-07T05:30:00Z");
        Insert(app, Lisbon, "2026-12-07T05:30:00Z");
        var counts = await Counts(app);
        Assert.That(counts[Warsaw], Is.EqualTo(1));
        Assert.That(counts[Lisbon], Is.EqualTo(0));
    }

    // Week of 2026-12-07 (winter): Warsaw 05:00Z..05:00Z, Lisbon 06:00Z..06:00Z.
    [TestCase(Warsaw, "2026-12-07T04:59:00Z", 0)]
    [TestCase(Warsaw, "2026-12-07T05:00:00Z", 1)]
    [TestCase(Warsaw, "2026-12-14T04:59:00Z", 1)]
    [TestCase(Warsaw, "2026-12-14T05:00:00Z", 0)]
    [TestCase(Lisbon, "2026-12-07T05:59:00Z", 0)]
    [TestCase(Lisbon, "2026-12-07T06:00:00Z", 1)]
    [TestCase(Lisbon, "2026-12-14T05:59:00Z", 1)]
    [TestCase(Lisbon, "2026-12-14T06:00:00Z", 0)]
    public async Task Week_boundaries(int room, string startsAtUtc, int expected)
    {
        using var app = Start("2026-12-10T12:00:00Z");
        Insert(app, room, startsAtUtc);
        Assert.That((await Counts(app))[room], Is.EqualTo(expected));
    }

    [Test]
    public async Task Monday_before_six_still_belongs_to_previous_week()
    {
        // Warsaw: Monday 2026-12-14 05:30 local = 04:30Z, still the week of 2026-12-07.
        using var app = Start("2026-12-14T04:30:00Z");
        Insert(app, Warsaw, "2026-12-10T10:00:00Z");
        Insert(app, Warsaw, "2026-12-14T05:00:00Z"); // next week
        Insert(app, Lisbon, "2026-12-10T10:00:00Z");
        Insert(app, Lisbon, "2026-12-14T06:00:00Z"); // next week
        var counts = await Counts(app);
        Assert.That(counts[Warsaw], Is.EqualTo(1));
        Assert.That(counts[Lisbon], Is.EqualTo(1));
    }

    [Test]
    public async Task Monday_after_six_starts_new_week()
    {
        // 05:00Z is exactly Monday 06:00 in Warsaw (new week) but 05:00 in Lisbon (old week).
        using var app = Start("2026-12-14T05:00:00Z");
        Insert(app, Warsaw, "2026-12-10T10:00:00Z");
        Insert(app, Warsaw, "2026-12-14T05:00:00Z");
        Insert(app, Lisbon, "2026-12-10T10:00:00Z");
        Insert(app, Lisbon, "2026-12-14T06:00:00Z");
        var counts = await Counts(app);
        Assert.That(counts[Warsaw], Is.EqualTo(1));
        Assert.That(counts[Lisbon], Is.EqualTo(1));
    }

    [Test]
    public async Task Cancelled_bookings_are_not_counted()
    {
        using var app = Start("2026-12-09T10:00:00Z");
        Insert(app, Warsaw, "2026-12-09T09:00:00Z");
        Insert(app, Warsaw, "2026-12-09T11:00:00Z", status: "cancelled");
        Assert.That((await Counts(app))[Warsaw], Is.EqualTo(1));
    }

    [Test]
    public async Task Booking_starting_before_the_week_is_not_counted()
    {
        using var app = Start("2026-12-09T10:00:00Z");
        Insert(app, Warsaw, "2026-12-07T04:30:00Z", durationMinutes: 120); // ends inside the week
        Assert.That((await Counts(app))[Warsaw], Is.EqualTo(0));
    }

    [Test]
    public async Task Multiple_bookings_are_summed_per_room()
    {
        using var app = Start("2026-12-09T10:00:00Z");
        Insert(app, Warsaw, "2026-12-08T09:00:00Z");
        Insert(app, Warsaw, "2026-12-09T09:00:00Z");
        Insert(app, WarsawBoard, "2026-12-09T09:00:00Z");
        var counts = await Counts(app);
        Assert.That(counts[Warsaw], Is.EqualTo(2));
        Assert.That(counts[WarsawBoard], Is.EqualTo(1));
    }

    // Spring: Warsaw switches on 2027-03-28 (week is 167 h), Lisbon too (week 06:00 WET .. 06:00 WEST).
    [TestCase(Warsaw, "2027-03-22T04:59:00Z", 0)]
    [TestCase(Warsaw, "2027-03-22T05:00:00Z", 1)]
    [TestCase(Warsaw, "2027-03-29T03:59:00Z", 1)]
    [TestCase(Warsaw, "2027-03-29T04:00:00Z", 0)]
    [TestCase(Lisbon, "2027-03-22T05:59:00Z", 0)]
    [TestCase(Lisbon, "2027-03-22T06:00:00Z", 1)]
    [TestCase(Lisbon, "2027-03-29T04:59:00Z", 1)]
    [TestCase(Lisbon, "2027-03-29T05:00:00Z", 0)]
    // Autumn: change on 2026-10-25 (week is 169 h).
    [TestCase(Warsaw, "2026-10-19T03:59:00Z", 0)]
    [TestCase(Warsaw, "2026-10-19T04:00:00Z", 1)]
    [TestCase(Warsaw, "2026-10-26T04:59:00Z", 1)]
    [TestCase(Warsaw, "2026-10-26T05:00:00Z", 0)]
    [TestCase(Lisbon, "2026-10-19T04:59:00Z", 0)]
    [TestCase(Lisbon, "2026-10-19T05:00:00Z", 1)]
    [TestCase(Lisbon, "2026-10-26T05:59:00Z", 1)]
    [TestCase(Lisbon, "2026-10-26T06:00:00Z", 0)]
    public async Task Week_with_time_change(int room, string startsAtUtc, int expected)
    {
        var now = startsAtUtc.StartsWith("2027") ? "2027-03-25T12:00:00Z" : "2026-10-22T12:00:00Z";
        using var app = Start(now);
        Insert(app, room, startsAtUtc);
        Assert.That((await Counts(app))[room], Is.EqualTo(expected));
    }

    [Test]
    public async Task Filters_by_office_and_equipment_keep_counts()
    {
        using var app = Start("2026-12-09T10:00:00Z");
        Insert(app, Warsaw, "2026-12-09T09:00:00Z");
        Insert(app, WarsawBoard, "2026-12-09T09:00:00Z");
        Insert(app, Lisbon, "2026-12-09T09:00:00Z");

        var office = await Counts(app, "?officeId=2");
        Assert.That(office.Keys, Is.EquivalentTo(new[] { 7, 8, 9 }));
        Assert.That(office[Lisbon], Is.EqualTo(1));

        var board = await Counts(app, "?equipment=TABLICA");
        Assert.That(board.Keys, Is.EquivalentTo(new[] { 1, 2, 3, 8 })); // room 6 is inactive
        Assert.That(board[Warsaw], Is.EqualTo(1));
        Assert.That(board[WarsawBoard], Is.EqualTo(1));
        Assert.That(board[8], Is.EqualTo(0));

        var both = await Counts(app, "?officeId=1&equipment=tablica");
        Assert.That(both.Keys, Is.EquivalentTo(new[] { 1, 2, 3 }));
    }

    [Test]
    public async Task Availability_and_admin_rooms_do_not_expose_the_field()
    {
        using var app = Start("2026-12-09T10:00:00Z");
        Insert(app, Warsaw, "2026-12-09T09:00:00Z");
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "7");

        var availability = await client.GetStringAsync("/rooms/1/availability?date=2026-12-09");
        Assert.That(availability, Does.Not.Contain("weekly_booking_count"));

        using var created = await client.PostAsJsonAsync(
            "/admin/rooms",
            new RoomRequest(1, "Nowa", 4, 1000, null)
        );
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await created.Content.ReadAsStringAsync(), Does.Not.Contain("weekly_booking_count"));

        using var updated = await client.PutAsJsonAsync(
            "/admin/rooms/1",
            new RoomRequest(1, "Wisła", 12, 12000, null)
        );
        Assert.That(await updated.Content.ReadAsStringAsync(), Does.Not.Contain("weekly_booking_count"));
    }
}
