using System.Data;
using Dapper;
using DiveCenterManager.Data;
using DiveCenterManager.ViewModels;

namespace DiveCenterManager.Services;

public class TransactionService
{
    private readonly SqlConnectionFactory _connectionFactory;

    public TransactionService(SqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<IEnumerable<TransactionListItemViewModel>> GetAllAsync()
    {
        const string sql = """
            SELECT
                T.Id,
                T.TransactionDate,
                TC.Name AS CategoryName,
                TC.Type,
                T.Amount,
                C.Code AS CurrencyCode,
                C.Symbol AS CurrencySymbol,
                T.Description
            FROM Transactions T

            INNER JOIN TransactionCategories TC
                ON T.CategoryId = TC.Id

            INNER JOIN Currencies C
                ON T.CurrencyId = C.Id

            ORDER BY
                T.TransactionDate DESC,
                T.Id DESC;
            """;

        using var connection = _connectionFactory.CreateConnection();

        return await connection.QueryAsync<TransactionListItemViewModel>(sql);
    }
    public async Task<int> CreateAsync(TransactionCreateViewModel model)
{
    const string sql = """
        INSERT INTO Transactions
        (
            TransactionDate,
            CategoryId,
            Amount,
            CurrencyId,
            Description
        )
        VALUES
        (
            @TransactionDate,
            @CategoryId,
            @Amount,
            @CurrencyId,
            @Description
        );

        SELECT CAST(SCOPE_IDENTITY() AS INT);
        """;

    using var connection = _connectionFactory.CreateConnection();

    await connection.OpenAsync();

    await using var transaction =
        await connection.BeginTransactionAsync(
            IsolationLevel.Serializable);

    await ValidateReferencesAsync(
        connection,
        transaction,
        model.CategoryId,
        model.CurrencyId);

    var transactionId = await connection.QuerySingleAsync<int>(
        sql,
        new
        {
            model.TransactionDate,
            model.CategoryId,
            model.Amount,
            model.CurrencyId,
            model.Description
        },
        transaction);

    await transaction.CommitAsync();
    return transactionId;
}
public async Task<TransactionCreateViewModel?> GetByIdAsync(int id)
{
    const string sql = """
        SELECT
            TransactionDate,
            CategoryId,
            Amount,
            CurrencyId,
            Description
        FROM Transactions
        WHERE Id = @Id;
        """;

    using var connection = _connectionFactory.CreateConnection();

    return await connection.QuerySingleOrDefaultAsync<TransactionCreateViewModel>(
        sql,
        new { Id = id });
}
public async Task UpdateAsync(
    int id,
    TransactionCreateViewModel model)
{
    const string sql = """
        UPDATE Transactions
        SET
            TransactionDate = @TransactionDate,
            CategoryId = @CategoryId,
            Amount = @Amount,
            CurrencyId = @CurrencyId,
            Description = @Description
        WHERE Id = @Id;
        """;

    using var connection = _connectionFactory.CreateConnection();

    await connection.OpenAsync();

    await using var transaction =
        await connection.BeginTransactionAsync(
            IsolationLevel.Serializable);

    await ValidateReferencesAsync(
        connection,
        transaction,
        model.CategoryId,
        model.CurrencyId);

    var affectedRows = await connection.ExecuteAsync(
        sql,
        new
        {
            Id = id,
            model.TransactionDate,
            model.CategoryId,
            model.Amount,
            model.CurrencyId,
            model.Description
        },
        transaction);

    if (affectedRows == 0)
    {
        throw new InvalidOperationException(
            "Transaction not found.");
    }

    await transaction.CommitAsync();
}
public async Task DeleteAsync(int id)
{
    const string sql = """
        DELETE FROM Transactions
        WHERE Id = @Id;
        """;

    using var connection = _connectionFactory.CreateConnection();

    await connection.ExecuteAsync(
        sql,
        new { Id = id });
}

private static async Task ValidateReferencesAsync(
    Microsoft.Data.SqlClient.SqlConnection connection,
    IDbTransaction transaction,
    int categoryId,
    int currencyId)
{
    const string sql = """
        SELECT
            CASE WHEN EXISTS
            (
                SELECT 1
                FROM TransactionCategories
                WHERE Id = @CategoryId AND IsActive = 1
            ) THEN CAST(1 AS BIT) ELSE CAST(0 AS BIT) END,
            CASE WHEN EXISTS
            (
                SELECT 1
                FROM Currencies
                WHERE Id = @CurrencyId AND IsActive = 1
            ) THEN CAST(1 AS BIT) ELSE CAST(0 AS BIT) END;
        """;

    var result = await connection.QuerySingleAsync<(
        bool CategoryIsValid,
        bool CurrencyIsValid)>(
        sql,
        new
        {
            CategoryId = categoryId,
            CurrencyId = currencyId
        },
        transaction);

    if (!result.CategoryIsValid)
    {
        throw new InvalidOperationException(
            "The selected transaction category does not exist or is inactive.");
    }

    if (!result.CurrencyIsValid)
    {
        throw new InvalidOperationException(
            "The selected currency does not exist or is inactive.");
    }
}
}
