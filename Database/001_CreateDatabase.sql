IF N'$(DatabaseName)' LIKE N'%[^A-Za-z0-9_]%'
    OR LEFT(N'$(DatabaseName)', 1) LIKE N'[^A-Za-z]'
BEGIN
    THROW 51010, 'DatabaseName contains invalid characters.', 1;
END;

IF DB_ID(N'$(DatabaseName)') IS NULL
BEGIN
    DECLARE @CreateDatabaseSql nvarchar(max) =
        N'CREATE DATABASE ' + QUOTENAME(N'$(DatabaseName)') + N';';

    EXEC sys.sp_executesql @CreateDatabaseSql;
END;
GO
