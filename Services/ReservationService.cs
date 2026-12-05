using System.Data;
using Dapper;
using DiveCenterManager.Data;
using DiveCenterManager.ViewModels;
using Microsoft.Data.SqlClient;

namespace DiveCenterManager.Services;

public class ReservationService
{
    private readonly SqlConnectionFactory _connectionFactory;

    public ReservationService(SqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<IEnumerable<ReservationListItemViewModel>> GetAllAsync()
    {
        const string sql = """
            SELECT
                R.Id,
                R.ReservationDate,
                R.StartTime,
                A.Name AS ActivityName,
                DS.Name AS DiveSiteName,
                B.Name AS BoatName,
                CASE
                    WHEN S.Id IS NULL THEN NULL
                    ELSE S.FirstName + ' ' + S.LastName
                END AS StaffName,
                R.ParticipantCount,
                R.Status,
                R.UnitPrice,
                R.TotalAmount,
                C.Code AS CurrencyCode,
                C.Symbol AS CurrencySymbol,
                R.Notes
            FROM Reservations R
            INNER JOIN Activities A ON R.ActivityId = A.Id
            INNER JOIN Currencies C ON R.CurrencyId = C.Id
            LEFT JOIN DiveSites DS ON R.DiveSiteId = DS.Id
            LEFT JOIN Boats B ON R.BoatId = B.Id
            LEFT JOIN Staff S ON R.StaffId = S.Id
            ORDER BY
                R.ReservationDate DESC,
                R.StartTime DESC,
                R.Id DESC;
            """;

        using var connection = _connectionFactory.CreateConnection();

        return await connection.QueryAsync<ReservationListItemViewModel>(sql);
    }

    public async Task<int> CreateAsync(
        ReservationCreateViewModel model)
    {
        ValidateSchedule(model.StartTime, model.ParticipantCount);

        var reservationDate = model.ReservationDate.Date;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync();

        await using var transaction =
            await connection.BeginTransactionAsync(
                IsolationLevel.Serializable);

        try
        {
            var activity = await GetActiveActivityPriceAsync(
                connection,
                transaction,
                model.ActivityId);

            await ValidateDiveSiteAsync(
                connection,
                transaction,
                model.DiveSiteId);

            await ValidateResourcesAsync(
                connection,
                transaction,
                reservationDate,
                model.BoatId,
                model.StaffId,
                model.ParticipantCount,
                excludedReservationId: null);

            var totalAmount =
                activity.DefaultPrice * model.ParticipantCount;

            const string sql = """
                INSERT INTO Reservations
                (
                    ReservationDate,
                    StartTime,
                    ActivityId,
                    DiveSiteId,
                    BoatId,
                    StaffId,
                    ParticipantCount,
                    Status,
                    UnitPrice,
                    CurrencyId,
                    TotalAmount,
                    Notes
                )
                VALUES
                (
                    @ReservationDate,
                    @StartTime,
                    @ActivityId,
                    @DiveSiteId,
                    @BoatId,
                    @StaffId,
                    @ParticipantCount,
                    N'Pending',
                    @UnitPrice,
                    @CurrencyId,
                    @TotalAmount,
                    @Notes
                );

                SELECT CAST(SCOPE_IDENTITY() AS INT);
                """;

            var reservationId =
                await connection.QuerySingleAsync<int>(
                    sql,
                    new
                    {
                        ReservationDate = reservationDate,
                        model.StartTime,
                        model.ActivityId,
                        model.DiveSiteId,
                        model.BoatId,
                        model.StaffId,
                        model.ParticipantCount,
                        UnitPrice = activity.DefaultPrice,
                        activity.CurrencyId,
                        TotalAmount = totalAmount,
                        model.Notes
                    },
                    transaction);

            await transaction.CommitAsync();
            return reservationId;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new InvalidOperationException(
                "The selected boat or staff member is no longer available for this date.",
                ex);
        }
    }

    public async Task SetStatusAsync(
        int id,
        string status)
    {
        string[] knownStatuses =
        [
            "Pending",
            "Confirmed",
            "Completed",
            "Cancelled",
            "NoShow"
        ];

        if (!knownStatuses.Contains(status))
        {
            throw new ArgumentException(
                "Invalid reservation status.",
                nameof(status));
        }

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync();

        await using var transaction =
            await connection.BeginTransactionAsync(
                IsolationLevel.Serializable);

        const string selectSql = """
            SELECT Status
            FROM Reservations WITH (UPDLOCK, HOLDLOCK)
            WHERE Id = @Id;
            """;

        var currentStatus =
            await connection.QuerySingleOrDefaultAsync<string>(
                selectSql,
                new { Id = id },
                transaction);

        if (currentStatus is null)
        {
            throw new InvalidOperationException(
                "Reservation not found.");
        }

        if (!IsAllowedStatusTransition(currentStatus, status))
        {
            throw new InvalidOperationException(
                $"Reservation status cannot change from {currentStatus} to {status}.");
        }

        const string updateSql = """
            UPDATE Reservations
            SET Status = @Status
            WHERE Id = @Id;
            """;

        await connection.ExecuteAsync(
            updateSql,
            new { Id = id, Status = status },
            transaction);

        await transaction.CommitAsync();
    }

    public async Task<ReservationEditViewModel?> GetByIdAsync(int id)
    {
        const string sql = """
            SELECT
                Id,
                ReservationDate,
                StartTime,
                ActivityId,
                DiveSiteId,
                BoatId,
                StaffId,
                ParticipantCount,
                Notes
            FROM Reservations
            WHERE Id = @Id;
            """;

        using var connection = _connectionFactory.CreateConnection();

        return await connection
            .QuerySingleOrDefaultAsync<ReservationEditViewModel>(
                sql,
                new { Id = id });
    }

    public async Task UpdateAsync(
        ReservationEditViewModel model)
    {
        ValidateSchedule(model.StartTime, model.ParticipantCount);

        var reservationDate = model.ReservationDate.Date;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync();

        await using var transaction =
            await connection.BeginTransactionAsync(
                IsolationLevel.Serializable);

        try
        {
            const string existingSql = """
                SELECT
                    ActivityId,
                    UnitPrice,
                    CurrencyId
                FROM Reservations WITH (UPDLOCK, HOLDLOCK)
                WHERE Id = @Id;
                """;

            var existing =
                await connection.QuerySingleOrDefaultAsync<(
                    int ActivityId,
                    decimal UnitPrice,
                    int CurrencyId)>(
                    existingSql,
                    new { model.Id },
                    transaction);

            if (existing.ActivityId == 0)
            {
                throw new InvalidOperationException(
                    "Reservation not found.");
            }

            decimal unitPrice;
            int currencyId;

            if (existing.ActivityId != model.ActivityId)
            {
                var activity = await GetActiveActivityPriceAsync(
                    connection,
                    transaction,
                    model.ActivityId);

                unitPrice = activity.DefaultPrice;
                currencyId = activity.CurrencyId;
            }
            else
            {
                unitPrice = existing.UnitPrice;
                currencyId = existing.CurrencyId;
            }

            await ValidateDiveSiteAsync(
                connection,
                transaction,
                model.DiveSiteId);

            await ValidateResourcesAsync(
                connection,
                transaction,
                reservationDate,
                model.BoatId,
                model.StaffId,
                model.ParticipantCount,
                model.Id);

            var totalAmount = unitPrice * model.ParticipantCount;

            const string updateSql = """
                UPDATE Reservations
                SET
                    ReservationDate = @ReservationDate,
                    StartTime = @StartTime,
                    ActivityId = @ActivityId,
                    DiveSiteId = @DiveSiteId,
                    BoatId = @BoatId,
                    StaffId = @StaffId,
                    ParticipantCount = @ParticipantCount,
                    UnitPrice = @UnitPrice,
                    CurrencyId = @CurrencyId,
                    TotalAmount = @TotalAmount,
                    Notes = @Notes
                WHERE Id = @Id;
                """;

            await connection.ExecuteAsync(
                updateSql,
                new
                {
                    model.Id,
                    ReservationDate = reservationDate,
                    model.StartTime,
                    model.ActivityId,
                    model.DiveSiteId,
                    model.BoatId,
                    model.StaffId,
                    model.ParticipantCount,
                    UnitPrice = unitPrice,
                    CurrencyId = currencyId,
                    TotalAmount = totalAmount,
                    model.Notes
                },
                transaction);

            await transaction.CommitAsync();
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new InvalidOperationException(
                "The selected boat or staff member is no longer available for this date.",
                ex);
        }
    }

    public async Task<IEnumerable<CalendarReservationViewModel>>
        GetCalendarAsync(int year, int month)
    {
        var startDate = new DateTime(year, month, 1);
        var endDate = startDate.AddMonths(1);

        const string sql = """
            SELECT
                R.Id,
                R.ReservationDate,
                R.StartTime,
                A.Name AS ActivityName,
                DS.Name AS DiveSiteName,
                B.Name AS BoatName,
                CASE
                    WHEN S.Id IS NULL THEN NULL
                    ELSE S.FirstName + ' ' + S.LastName
                END AS StaffName,
                R.ParticipantCount,
                R.Status
            FROM Reservations R
            INNER JOIN Activities A ON R.ActivityId = A.Id
            LEFT JOIN DiveSites DS ON R.DiveSiteId = DS.Id
            LEFT JOIN Boats B ON R.BoatId = B.Id
            LEFT JOIN Staff S ON R.StaffId = S.Id
            WHERE
                R.ReservationDate >= @StartDate
                AND R.ReservationDate < @EndDate
            ORDER BY
                R.ReservationDate,
                R.StartTime;
            """;

        using var connection = _connectionFactory.CreateConnection();

        return await connection.QueryAsync<CalendarReservationViewModel>(
            sql,
            new { StartDate = startDate, EndDate = endDate });
    }

    private static void ValidateSchedule(
        TimeSpan startTime,
        int participantCount)
    {
        if (startTime < TimeSpan.Zero ||
            startTime >= TimeSpan.FromDays(1))
        {
            throw new InvalidOperationException(
                "Start time must be within a single day.");
        }

        if (participantCount is < 1 or > 500)
        {
            throw new InvalidOperationException(
                "Participant count must be between 1 and 500.");
        }
    }

    private static bool IsAllowedStatusTransition(
        string currentStatus,
        string newStatus)
    {
        return currentStatus switch
        {
            "Pending" => newStatus is "Confirmed" or "Cancelled",
            "Confirmed" => newStatus is
                "Completed" or "Cancelled" or "NoShow",
            _ => false
        };
    }

    private static async Task<(decimal DefaultPrice, int CurrencyId)>
        GetActiveActivityPriceAsync(
            SqlConnection connection,
            IDbTransaction transaction,
            int activityId)
    {
        const string sql = """
            SELECT
                DefaultPrice,
                CurrencyId
            FROM Activities WITH (UPDLOCK, HOLDLOCK)
            WHERE
                Id = @ActivityId
                AND IsActive = 1;
            """;

        var activity =
            await connection.QuerySingleOrDefaultAsync<(
                decimal DefaultPrice,
                int CurrencyId)>(
                sql,
                new { ActivityId = activityId },
                transaction);

        if (activity.CurrencyId == 0)
        {
            throw new InvalidOperationException(
                "The selected activity does not exist or is inactive.");
        }

        return activity;
    }

    private static async Task ValidateDiveSiteAsync(
        SqlConnection connection,
        IDbTransaction transaction,
        int? diveSiteId)
    {
        if (!diveSiteId.HasValue)
        {
            return;
        }

        const string sql = """
            SELECT COUNT(1)
            FROM DiveSites WITH (UPDLOCK, HOLDLOCK)
            WHERE
                Id = @DiveSiteId
                AND IsActive = 1;
            """;

        var exists = await connection.QuerySingleAsync<int>(
            sql,
            new { DiveSiteId = diveSiteId.Value },
            transaction);

        if (exists == 0)
        {
            throw new InvalidOperationException(
                "The selected dive site does not exist or is inactive.");
        }
    }

    private static async Task ValidateResourcesAsync(
        SqlConnection connection,
        IDbTransaction transaction,
        DateTime reservationDate,
        int? boatId,
        int? staffId,
        int participantCount,
        int? excludedReservationId)
    {
        if (boatId.HasValue)
        {
            await AcquireApplicationLockAsync(
                connection,
                transaction,
                $"Reservations:Boat:{boatId.Value}:{reservationDate:yyyyMMdd}");

            const string boatSql = """
                SELECT Capacity
                FROM Boats WITH (UPDLOCK, HOLDLOCK)
                WHERE Id = @BoatId AND IsActive = 1;
                """;

            var capacity =
                await connection.QuerySingleOrDefaultAsync<int?>(
                    boatSql,
                    new { BoatId = boatId.Value },
                    transaction);

            if (!capacity.HasValue)
            {
                throw new InvalidOperationException(
                    "The selected boat does not exist or is inactive.");
            }

            if (capacity.Value < participantCount)
            {
                throw new InvalidOperationException(
                    "The selected boat does not have enough capacity.");
            }

            const string boatConflictSql = """
                SELECT COUNT(1)
                FROM Reservations WITH (UPDLOCK, HOLDLOCK)
                WHERE
                    BoatId = @BoatId
                    AND ReservationDate = @ReservationDate
                    AND (@ExcludedReservationId IS NULL
                        OR Id <> @ExcludedReservationId)
                    AND Status NOT IN (N'Cancelled', N'NoShow');
                """;

            var conflictCount =
                await connection.QuerySingleAsync<int>(
                    boatConflictSql,
                    new
                    {
                        BoatId = boatId.Value,
                        ReservationDate = reservationDate,
                        ExcludedReservationId = excludedReservationId
                    },
                    transaction);

            if (conflictCount > 0)
            {
                throw new InvalidOperationException(
                    "The selected boat is already assigned to another reservation on this date.");
            }
        }

        if (staffId.HasValue)
        {
            await AcquireApplicationLockAsync(
                connection,
                transaction,
                $"Reservations:Staff:{staffId.Value}:{reservationDate:yyyyMMdd}");

            const string staffSql = """
                SELECT COUNT(1)
                FROM Staff WITH (UPDLOCK, HOLDLOCK)
                WHERE Id = @StaffId AND IsActive = 1;
                """;

            var exists = await connection.QuerySingleAsync<int>(
                staffSql,
                new { StaffId = staffId.Value },
                transaction);

            if (exists == 0)
            {
                throw new InvalidOperationException(
                    "The selected staff member does not exist or is inactive.");
            }

            const string staffConflictSql = """
                SELECT COUNT(1)
                FROM Reservations WITH (UPDLOCK, HOLDLOCK)
                WHERE
                    StaffId = @StaffId
                    AND ReservationDate = @ReservationDate
                    AND (@ExcludedReservationId IS NULL
                        OR Id <> @ExcludedReservationId)
                    AND Status NOT IN (N'Cancelled', N'NoShow');
                """;

            var conflictCount =
                await connection.QuerySingleAsync<int>(
                    staffConflictSql,
                    new
                    {
                        StaffId = staffId.Value,
                        ReservationDate = reservationDate,
                        ExcludedReservationId = excludedReservationId
                    },
                    transaction);

            if (conflictCount > 0)
            {
                throw new InvalidOperationException(
                    "The selected staff member is already assigned to another reservation on this date.");
            }
        }
    }

    private static async Task AcquireApplicationLockAsync(
        SqlConnection connection,
        IDbTransaction transaction,
        string resource)
    {
        const string sql = """
            DECLARE @Result INT;

            EXEC @Result = sys.sp_getapplock
                @Resource = @Resource,
                @LockMode = N'Exclusive',
                @LockOwner = N'Transaction',
                @LockTimeout = 10000;

            SELECT @Result;
            """;

        var result = await connection.QuerySingleAsync<int>(
            sql,
            new { Resource = resource },
            transaction);

        if (result < 0)
        {
            throw new InvalidOperationException(
                "The reservation could not acquire the required database lock.");
        }
    }
}
