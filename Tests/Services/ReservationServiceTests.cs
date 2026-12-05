using Dapper;
using DiveCenterManager.Tests.Infrastructure;
using DiveCenterManager.ViewModels;
using Microsoft.Data.SqlClient;

namespace DiveCenterManager.Tests.Services;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReservationServiceTests
{
    private readonly TestDatabaseFixture _fixture;

    public ReservationServiceTests(TestDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ConcurrentCreate_AllowsOnlyOneBoatAndStaffAssignmentPerDay()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("ConcurrentReservation");
        var references =
            await _fixture.SeedReservationReferencesAsync(databaseName);
        var service = _fixture.Reservations(databaseName);
        var model = CreateModel(references, new DateTime(2031, 6, 10));

        var results = await Task.WhenAll(
            CaptureAsync(() => service.CreateAsync(model)),
            CaptureAsync(() => service.CreateAsync(model)));

        Assert.Equal(1, results.Count(result => result.Success));
        Assert.Equal(1, results.Count(result =>
            result.Exception is InvalidOperationException));

        await using var connection =
            new SqlConnection(_fixture.ConnectionString(databaseName));
        Assert.Equal(1, await connection.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM dbo.Reservations;"));
    }

    [Fact]
    public async Task CapacityAndInactiveResources_AreRejected()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("ResourceValidation");
        var references = await _fixture.SeedReservationReferencesAsync(
            databaseName,
            boatCapacity: 2);
        var service = _fixture.Reservations(databaseName);

        var overCapacity = CreateModel(
            references,
            new DateTime(2031, 6, 11));
        overCapacity.ParticipantCount = 3;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(overCapacity));

        await using var connection =
            new SqlConnection(_fixture.ConnectionString(databaseName));
        await connection.ExecuteAsync(
            "UPDATE dbo.Boats SET IsActive = 0 WHERE Id = @BoatId;",
            references);

        var inactiveBoat = CreateModel(
            references,
            new DateTime(2031, 6, 12));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(inactiveBoat));
    }

    [Fact]
    public async Task Cancellation_ReleasesResourcesAndStatusTransitionsAreEnforced()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("StatusTransitions");
        var references =
            await _fixture.SeedReservationReferencesAsync(databaseName);
        var service = _fixture.Reservations(databaseName);
        var date = new DateTime(2031, 6, 13);

        var firstId = await service.CreateAsync(CreateModel(references, date));
        await service.SetStatusAsync(firstId, "Confirmed");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SetStatusAsync(firstId, "Pending"));

        await service.SetStatusAsync(firstId, "Cancelled");
        var secondId = await service.CreateAsync(CreateModel(references, date));

        Assert.True(secondId > firstId);
    }

    [Fact]
    public async Task PriceSnapshot_IsPreservedAndTotalsAreRecalculatedAtomically()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("PriceSnapshot");
        var references =
            await _fixture.SeedReservationReferencesAsync(databaseName);
        var service = _fixture.Reservations(databaseName);

        var id = await service.CreateAsync(CreateModel(
            references,
            new DateTime(2031, 6, 14),
            participantCount: 2));

        await using var connection =
            new SqlConnection(_fixture.ConnectionString(databaseName));
        await connection.ExecuteAsync("""
            UPDATE dbo.Activities SET DefaultPrice = 999.00
            WHERE Id = @ActivityId;
            """, references);

        var edit = await service.GetByIdAsync(id);
        Assert.NotNull(edit);
        edit.ParticipantCount = 3;
        await service.UpdateAsync(edit);

        var snapshot = await connection.QuerySingleAsync<(
            decimal UnitPrice, decimal TotalAmount)>("""
            SELECT UnitPrice, TotalAmount FROM dbo.Reservations WHERE Id = @Id;
            """, new { Id = id });

        Assert.Equal(125.50m, snapshot.UnitPrice);
        Assert.Equal(376.50m, snapshot.TotalAmount);
    }

    private static ReservationCreateViewModel CreateModel(
        TestReferenceData references,
        DateTime date,
        int participantCount = 1) =>
        new()
        {
            ReservationDate = date,
            StartTime = new TimeSpan(9, 0, 0),
            ActivityId = references.ActivityId,
            DiveSiteId = references.DiveSiteId,
            BoatId = references.BoatId,
            StaffId = references.StaffId,
            ParticipantCount = participantCount
        };

    private static async Task<(bool Success, Exception? Exception)>
        CaptureAsync(Func<Task<int>> action)
    {
        try
        {
            await action();
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex);
        }
    }
}
