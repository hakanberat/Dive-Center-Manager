SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

-- Currencies
INSERT INTO dbo.Currencies (Code, Name, Symbol, IsActive)
SELECT V.Code, V.Name, V.Symbol, 1
FROM (VALUES
    (N'TRY', N'Turkish Lira', N'₺'),
    (N'USD', N'US Dollar', N'$'),
    (N'EUR', N'Euro', N'€'),
    (N'GBP', N'British Pound', N'£')
) AS V(Code, Name, Symbol)
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.Currencies C
    WHERE C.Code = V.Code
);

-- Operational Roles
INSERT INTO dbo.Roles (Name, Description, IsActive)
SELECT V.Name, V.Description, 1
FROM (VALUES
    (N'Instructor', N'Scuba diving instructor'),
    (N'Divemaster', N'Dive guide'),
    (N'Captain', N'Boat captain')
) AS V(Name, Description)
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.Roles R
    WHERE R.Name = V.Name
);

-- Transaction Categories
INSERT INTO dbo.TransactionCategories
    (Name, Type, Description, IsActive)
SELECT V.Name, V.Type, V.Description, 1
FROM (VALUES
    (N'Diving Activities', N'Income', NULL),
    (N'Diving Courses', N'Income', NULL),
    (N'Equipment Rental', N'Income', NULL),
    (N'Fuel', N'Expense', NULL),
    (N'Maintenance', N'Expense', NULL),
    (N'Salaries', N'Expense', NULL),
    (N'Equipment', N'Expense', NULL),
    (N'Utilities', N'Expense', NULL),
    (N'Rent', N'Expense', NULL)
) AS V(Name, Type, Description)
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.TransactionCategories C
    WHERE C.Name = V.Name
      AND C.Type = V.Type
);

COMMIT TRANSACTION;
GO
