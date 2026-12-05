SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF EXISTS
(
    SELECT 1
    FROM dbo.Reservations
    WHERE BoatId IS NOT NULL
      AND Status NOT IN (N'Cancelled', N'NoShow')
    GROUP BY BoatId, ReservationDate
    HAVING COUNT(*) > 1
)
BEGIN
    THROW 51000,
        'Active boat/date reservation conflicts must be resolved before this migration.',
        1;
END;

IF EXISTS
(
    SELECT 1
    FROM dbo.Reservations
    WHERE StaffId IS NOT NULL
      AND Status NOT IN (N'Cancelled', N'NoShow')
    GROUP BY StaffId, ReservationDate
    HAVING COUNT(*) > 1
)
BEGIN
    THROW 51001,
        'Active staff/date reservation conflicts must be resolved before this migration.',
        1;
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Reservations')
      AND name = N'UX_Reservations_ActiveBoatDate'
)
BEGIN
    CREATE UNIQUE INDEX UX_Reservations_ActiveBoatDate
        ON dbo.Reservations (BoatId, ReservationDate)
        WHERE BoatId IS NOT NULL
          AND Status <> N'Cancelled'
          AND Status <> N'NoShow';
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Reservations')
      AND name = N'UX_Reservations_ActiveStaffDate'
)
BEGIN
    CREATE UNIQUE INDEX UX_Reservations_ActiveStaffDate
        ON dbo.Reservations (StaffId, ReservationDate)
        WHERE StaffId IS NOT NULL
          AND Status <> N'Cancelled'
          AND Status <> N'NoShow';
END;

IF EXISTS
(
    SELECT 1
    FROM dbo.Equipment
    WHERE UnitPrice < 0
       OR (UnitPrice IS NULL AND CurrencyId IS NOT NULL)
       OR (UnitPrice IS NOT NULL AND CurrencyId IS NULL)
)
BEGIN
    THROW 51002,
        'Invalid equipment price/currency rows must be resolved before this migration.',
        1;
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.Boats')
      AND name = N'CK_Boats_CapacityRange'
)
BEGIN
    ALTER TABLE dbo.Boats WITH CHECK
        ADD CONSTRAINT CK_Boats_CapacityRange
        CHECK (Capacity BETWEEN 1 AND 500);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.Equipment')
      AND name = N'CK_Equipment_QuantityRange'
)
BEGIN
    ALTER TABLE dbo.Equipment WITH CHECK
        ADD CONSTRAINT CK_Equipment_QuantityRange
        CHECK (Quantity BETWEEN 0 AND 10000);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.Equipment')
      AND name = N'CK_Equipment_UnitPrice'
)
BEGIN
    ALTER TABLE dbo.Equipment WITH CHECK
        ADD CONSTRAINT CK_Equipment_UnitPrice
        CHECK (UnitPrice IS NULL OR UnitPrice >= 0);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.Equipment')
      AND name = N'CK_Equipment_PriceCurrencyPair'
)
BEGIN
    ALTER TABLE dbo.Equipment WITH CHECK
        ADD CONSTRAINT CK_Equipment_PriceCurrencyPair
        CHECK
        (
            (UnitPrice IS NULL AND CurrencyId IS NULL)
            OR (UnitPrice IS NOT NULL AND CurrencyId IS NOT NULL)
        );
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.DiveSites')
      AND name = N'CK_DiveSites_Latitude'
)
BEGIN
    ALTER TABLE dbo.DiveSites WITH CHECK
        ADD CONSTRAINT CK_DiveSites_Latitude
        CHECK (Latitude IS NULL OR Latitude BETWEEN -90 AND 90);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.DiveSites')
      AND name = N'CK_DiveSites_Longitude'
)
BEGIN
    ALTER TABLE dbo.DiveSites WITH CHECK
        ADD CONSTRAINT CK_DiveSites_Longitude
        CHECK (Longitude IS NULL OR Longitude BETWEEN -180 AND 180);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.DiveSites')
      AND name = N'CK_DiveSites_MaximumDepth'
)
BEGIN
    ALTER TABLE dbo.DiveSites WITH CHECK
        ADD CONSTRAINT CK_DiveSites_MaximumDepth
        CHECK
        (
            MaximumDepthMeters IS NULL
            OR MaximumDepthMeters BETWEEN 0 AND 999
        );
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.Reservations')
      AND name = N'CK_Reservations_ParticipantCountRange'
)
BEGIN
    ALTER TABLE dbo.Reservations WITH CHECK
        ADD CONSTRAINT CK_Reservations_ParticipantCountRange
        CHECK (ParticipantCount BETWEEN 1 AND 500);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.Reservations')
      AND name = N'CK_Reservations_TotalCalculation'
)
BEGIN
    ALTER TABLE dbo.Reservations WITH CHECK
        ADD CONSTRAINT CK_Reservations_TotalCalculation
        CHECK (TotalAmount = UnitPrice * ParticipantCount);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.AppUsers')
      AND name = N'CK_AppUsers_SecurityVersion'
)
BEGIN
    ALTER TABLE dbo.AppUsers WITH CHECK
        ADD CONSTRAINT CK_AppUsers_SecurityVersion
        CHECK (SecurityVersion >= 1);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.TransactionCategories')
      AND name = N'UX_TransactionCategories_NameType'
)
BEGIN
    CREATE UNIQUE INDEX UX_TransactionCategories_NameType
        ON dbo.TransactionCategories (Name, Type);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Reservations')
      AND name = N'IX_Reservations_DateStartTime'
)
BEGIN
    CREATE INDEX IX_Reservations_DateStartTime
        ON dbo.Reservations (ReservationDate, StartTime)
        INCLUDE (Status, ActivityId, ParticipantCount);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Reservations')
      AND name = N'IX_Reservations_ActivityId'
)
BEGIN
    CREATE INDEX IX_Reservations_ActivityId
        ON dbo.Reservations (ActivityId);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Reservations')
      AND name = N'IX_Reservations_CurrencyId'
)
BEGIN
    CREATE INDEX IX_Reservations_CurrencyId
        ON dbo.Reservations (CurrencyId);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Reservations')
      AND name = N'IX_Reservations_DiveSiteId'
)
BEGIN
    CREATE INDEX IX_Reservations_DiveSiteId
        ON dbo.Reservations (DiveSiteId)
        WHERE DiveSiteId IS NOT NULL;
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Transactions')
      AND name = N'IX_Transactions_DateCurrencyCategory'
)
BEGIN
    CREATE INDEX IX_Transactions_DateCurrencyCategory
        ON dbo.Transactions (TransactionDate, CurrencyId, CategoryId)
        INCLUDE (Amount);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.StaffRoles')
      AND name = N'IX_StaffRoles_RoleId'
)
BEGIN
    CREATE INDEX IX_StaffRoles_RoleId
        ON dbo.StaffRoles (RoleId);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Activities')
      AND name = N'IX_Activities_CurrencyId'
)
BEGIN
    CREATE INDEX IX_Activities_CurrencyId
        ON dbo.Activities (CurrencyId);
END;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.Equipment')
      AND name = N'IX_Equipment_CurrencyId'
)
BEGIN
    CREATE INDEX IX_Equipment_CurrencyId
        ON dbo.Equipment (CurrencyId)
        WHERE CurrencyId IS NOT NULL;
END;

EXEC(N'
CREATE OR ALTER TRIGGER dbo.TR_AppUsers_KeepActiveAdmin
ON dbo.AppUsers
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS
    (
        SELECT 1
        FROM deleted
        WHERE SystemRole = N''Admin'' AND IsActive = 1
    )
    BEGIN
        RETURN;
    END;

    DECLARE @LockResult INT;

    EXEC @LockResult = sys.sp_getapplock
        @Resource = N''AppUsers:ActiveAdmins'',
        @LockMode = N''Exclusive'',
        @LockOwner = N''Transaction'',
        @LockTimeout = 10000;

    IF @LockResult < 0
    BEGIN
        THROW 51003, ''The active-administrator lock could not be acquired.'', 1;
    END;

    IF NOT EXISTS
    (
        SELECT 1
        FROM dbo.AppUsers
        WHERE SystemRole = N''Admin'' AND IsActive = 1
    )
    BEGIN
        THROW 51004, ''The last active Admin cannot be removed or deactivated.'', 1;
    END;
END;
');

COMMIT TRANSACTION;
GO
