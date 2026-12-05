using Dapper;
using DiveCenterManager.Tests.Infrastructure;
using DiveCenterManager.ViewModels;
using Microsoft.Data.SqlClient;

namespace DiveCenterManager.Tests.Services;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TransactionServiceTests
{
    private readonly TestDatabaseFixture _fixture;

    public TransactionServiceTests(TestDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task FinancialWrites_ValidateReferencesAndRollbackFailedUpdates()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("Transactions");
        var service = _fixture.Transactions(databaseName);

        await using var connection =
            new SqlConnection(_fixture.ConnectionString(databaseName));
        var references = await connection.QuerySingleAsync<(
            int CategoryId, int CurrencyId)>("""
            SELECT
                (SELECT TOP (1) Id FROM dbo.TransactionCategories
                 WHERE Type = N'Income' AND IsActive = 1 ORDER BY Id),
                (SELECT Id FROM dbo.Currencies
                 WHERE Code = N'TRY' AND IsActive = 1);
            """);

        var id = await service.CreateAsync(new TransactionCreateViewModel
        {
            TransactionDate = new DateTime(2031, 6, 15),
            CategoryId = references.CategoryId,
            CurrencyId = references.CurrencyId,
            Amount = 250.75m,
            Description = "Synthetic integration test"
        });

        await connection.ExecuteAsync(
            "UPDATE dbo.Currencies SET IsActive = 0 WHERE Id = @CurrencyId;",
            new { references.CurrencyId });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateAsync(id, new TransactionCreateViewModel
            {
                TransactionDate = new DateTime(2031, 6, 16),
                CategoryId = references.CategoryId,
                CurrencyId = references.CurrencyId,
                Amount = 999m
            }));

        var stored = await connection.QuerySingleAsync<(
            DateTime TransactionDate, decimal Amount)>("""
            SELECT TransactionDate, Amount
            FROM dbo.Transactions WHERE Id = @Id;
            """, new { Id = id });

        Assert.Equal(new DateTime(2031, 6, 15), stored.TransactionDate);
        Assert.Equal(250.75m, stored.Amount);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(new TransactionCreateViewModel
            {
                TransactionDate = DateTime.Today,
                CategoryId = int.MaxValue,
                CurrencyId = references.CurrencyId,
                Amount = 1m
            }));
    }
}
