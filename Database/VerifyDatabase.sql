SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.__SchemaMigrations', N'U') IS NULL
    THROW 51100, 'Migration history table is missing.', 1;

IF (SELECT COUNT(*) FROM dbo.__SchemaMigrations) <> 4
    THROW 51101, 'Expected migration history entries 001 through 004.', 1;

IF EXISTS
(
    SELECT Required.ScriptName
    FROM (VALUES
        (N'001_CreateDatabase.sql'),
        (N'002_CreateSchema.sql'),
        (N'003_SeedData.sql'),
        (N'004_SecurityAndIntegrityConstraints.sql')
    ) AS Required(ScriptName)
    EXCEPT
    SELECT ScriptName FROM dbo.__SchemaMigrations
)
    THROW 51102, 'One or more required migrations are missing.', 1;

IF EXISTS
(
    SELECT Required.TableName
    FROM (VALUES
        (N'Activities'), (N'AppUsers'), (N'Boats'), (N'Currencies'),
        (N'DiveSites'), (N'Equipment'), (N'Reservations'), (N'Roles'),
        (N'Staff'), (N'StaffRoles'), (N'TransactionCategories'),
        (N'Transactions')
    ) AS Required(TableName)
    WHERE OBJECT_ID(N'dbo.' + Required.TableName, N'U') IS NULL
)
    THROW 51103, 'One or more required tables are missing.', 1;

IF EXISTS
(
    SELECT Required.TableName, Required.ColumnName
    FROM (VALUES
        (N'Activities', N'Id'), (N'Activities', N'Name'),
        (N'Activities', N'DefaultPrice'), (N'Activities', N'CurrencyId'),
        (N'Activities', N'Description'), (N'Activities', N'IsActive'),
        (N'AppUsers', N'Id'), (N'AppUsers', N'Username'),
        (N'AppUsers', N'PasswordHash'), (N'AppUsers', N'DisplayName'),
        (N'AppUsers', N'SystemRole'), (N'AppUsers', N'IsActive'),
        (N'AppUsers', N'CreatedAt'), (N'AppUsers', N'SecurityVersion'),
        (N'Boats', N'Id'), (N'Boats', N'Name'),
        (N'Boats', N'RegistrationNumber'), (N'Boats', N'Capacity'),
        (N'Boats', N'Notes'), (N'Boats', N'IsActive'),
        (N'Currencies', N'Id'), (N'Currencies', N'Code'),
        (N'Currencies', N'Name'), (N'Currencies', N'Symbol'),
        (N'Currencies', N'IsActive'),
        (N'DiveSites', N'Id'), (N'DiveSites', N'Name'),
        (N'DiveSites', N'Location'), (N'DiveSites', N'Latitude'),
        (N'DiveSites', N'Longitude'), (N'DiveSites', N'MaximumDepthMeters'),
        (N'DiveSites', N'Description'), (N'DiveSites', N'IsActive'),
        (N'Equipment', N'Id'), (N'Equipment', N'Name'),
        (N'Equipment', N'Category'), (N'Equipment', N'SerialNumber'),
        (N'Equipment', N'Brand'), (N'Equipment', N'Model'),
        (N'Equipment', N'Quantity'), (N'Equipment', N'Notes'),
        (N'Equipment', N'IsActive'), (N'Equipment', N'UnitPrice'),
        (N'Equipment', N'CurrencyId'),
        (N'Reservations', N'Id'), (N'Reservations', N'ReservationDate'),
        (N'Reservations', N'StartTime'), (N'Reservations', N'ActivityId'),
        (N'Reservations', N'DiveSiteId'), (N'Reservations', N'BoatId'),
        (N'Reservations', N'StaffId'),
        (N'Reservations', N'ParticipantCount'),
        (N'Reservations', N'Status'), (N'Reservations', N'UnitPrice'),
        (N'Reservations', N'CurrencyId'),
        (N'Reservations', N'TotalAmount'), (N'Reservations', N'Notes'),
        (N'Roles', N'Id'), (N'Roles', N'Name'),
        (N'Roles', N'Description'), (N'Roles', N'IsActive'),
        (N'Staff', N'Id'), (N'Staff', N'FirstName'),
        (N'Staff', N'LastName'), (N'Staff', N'Phone'),
        (N'Staff', N'Email'), (N'Staff', N'CertificationAgency'),
        (N'Staff', N'InstructorNumber'), (N'Staff', N'Notes'),
        (N'Staff', N'IsActive'),
        (N'StaffRoles', N'StaffId'), (N'StaffRoles', N'RoleId'),
        (N'TransactionCategories', N'Id'),
        (N'TransactionCategories', N'Name'),
        (N'TransactionCategories', N'Type'),
        (N'TransactionCategories', N'Description'),
        (N'TransactionCategories', N'IsActive'),
        (N'Transactions', N'Id'),
        (N'Transactions', N'TransactionDate'),
        (N'Transactions', N'CategoryId'),
        (N'Transactions', N'Amount'),
        (N'Transactions', N'CurrencyId'),
        (N'Transactions', N'Description')
    ) AS Required(TableName, ColumnName)
    WHERE COL_LENGTH(
        N'dbo.' + Required.TableName,
        Required.ColumnName) IS NULL
)
    THROW 51109, 'One or more required columns are missing.', 1;

IF EXISTS
(
    SELECT Required.ObjectName
    FROM (VALUES
        (N'FK_Activities_Currencies'),
        (N'FK_Equipment_Currencies'),
        (N'FK_Reservations_Activities'),
        (N'FK_Reservations_Boats'),
        (N'FK_Reservations_Currencies'),
        (N'FK_Reservations_DiveSites'),
        (N'FK_Reservations_Staff'),
        (N'FK_StaffRoles_Roles'),
        (N'FK_StaffRoles_Staff'),
        (N'FK_Transactions_Currencies'),
        (N'FK_Transactions_TransactionCategories')
    ) AS Required(ObjectName)
    WHERE NOT EXISTS
    (
        SELECT 1 FROM sys.foreign_keys F
        WHERE F.name = Required.ObjectName AND F.is_disabled = 0
    )
)
    THROW 51110, 'One or more required foreign keys are missing.', 1;

IF EXISTS
(
    SELECT Required.ObjectName
    FROM (VALUES
        (N'UX_Reservations_ActiveBoatDate'),
        (N'UX_Reservations_ActiveStaffDate'),
        (N'IX_Reservations_DateStartTime'),
        (N'IX_Transactions_DateCurrencyCategory'),
        (N'UX_TransactionCategories_NameType')
    ) AS Required(ObjectName)
    WHERE NOT EXISTS
    (
        SELECT 1 FROM sys.indexes I
        WHERE I.name = Required.ObjectName
    )
)
    THROW 51104, 'One or more required indexes are missing.', 1;

IF EXISTS
(
    SELECT Required.ObjectName
    FROM (VALUES
        (N'CK_Boats_CapacityRange'),
        (N'CK_Equipment_QuantityRange'),
        (N'CK_Equipment_UnitPrice'),
        (N'CK_Equipment_PriceCurrencyPair'),
        (N'CK_DiveSites_Latitude'),
        (N'CK_DiveSites_Longitude'),
        (N'CK_DiveSites_MaximumDepth'),
        (N'CK_Reservations_ParticipantCountRange'),
        (N'CK_Reservations_TotalCalculation'),
        (N'CK_AppUsers_SecurityVersion')
    ) AS Required(ObjectName)
    WHERE NOT EXISTS
    (
        SELECT 1 FROM sys.check_constraints C
        WHERE C.name = Required.ObjectName AND C.is_disabled = 0
    )
)
    THROW 51105, 'One or more required check constraints are missing.', 1;

IF OBJECT_ID(N'dbo.TR_AppUsers_KeepActiveAdmin', N'TR') IS NULL
    THROW 51106, 'The active administrator trigger is missing.', 1;

IF (SELECT COUNT(*) FROM dbo.Currencies WHERE Code IN (N'TRY', N'USD', N'EUR', N'GBP')) <> 4
    THROW 51107, 'Required currency reference data is missing.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.AppUsers
    WHERE Username IS NULL OR PasswordHash IS NULL
)
    THROW 51108, 'Invalid application user data detected.', 1;

SELECT N'Database verification succeeded.' AS Result;
GO
