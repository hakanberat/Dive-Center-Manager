using System.ComponentModel.DataAnnotations;
using DiveCenterManager.DatabaseTools;
using DiveCenterManager.ViewModels;

namespace DiveCenterManager.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class DatabaseSafetyUnitTests
{
    private const string LocalTestMaster =
        @"Server=(local)\SQLEXPRESS;Database=master;Integrated Security=True;Encrypt=False;TrustServerCertificate=False";

    [Fact]
    public void TestingManager_RejectsOperationalDatabaseNames()
    {
        var manager = new DatabaseManager(LocalTestMaster, testing: true);

        Assert.Throws<InvalidOperationException>(() =>
            manager.BuildConnectionString("DiveCenterDb"));
        Assert.Throws<InvalidOperationException>(() =>
            manager.BuildConnectionString("DiveMarketplaceDb"));
    }

    [Fact]
    public void ProductionManager_RejectsUnencryptedOrUnvalidatedSql()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new DatabaseManager(
                @"Server=sql.example;Database=master;Integrated Security=True;Encrypt=False;TrustServerCertificate=True",
                testing: false));
    }

    [Fact]
    public void TestingManager_AllowsOnlyExplicitLocalSqlTargets()
    {
        var containerManager = new DatabaseManager(
            "Server=127.0.0.1,1433;Database=master;User ID=sa;Password=Synthetic1!Only;Encrypt=True;TrustServerCertificate=True",
            testing: true);

        var connection = containerManager.BuildConnectionString(
            "DiveCenterManager_Test_CiGuard");

        Assert.Contains("DiveCenterManager_Test_CiGuard", connection);
        Assert.Throws<InvalidOperationException>(() =>
            new DatabaseManager(
                "Server=sql.example;Database=master;User ID=sa;Password=Synthetic1!Only;Encrypt=True;TrustServerCertificate=True",
                testing: true));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void TransactionInput_RejectsInvalidCategoryAndCurrency(
        int categoryId,
        int currencyId)
    {
        var model = new TransactionCreateViewModel
        {
            TransactionDate = DateTime.Today,
            CategoryId = categoryId,
            CurrencyId = currencyId,
            Amount = 1m
        };
        var context = new ValidationContext(model);
        List<ValidationResult> results = [];

        var valid = Validator.TryValidateObject(
            model,
            context,
            results,
            validateAllProperties: true);

        Assert.False(valid);
    }
}
