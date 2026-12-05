using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using DiveCenterManager.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace DiveCenterManager.Tests.Web;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed partial class WebSecurityTests
{
    private readonly TestDatabaseFixture _fixture;

    public WebSecurityTests(TestDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task TestingEnvironment_StartsWithoutProductionPfx()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("TestingStartup");

        using var factory = CreateFactory(databaseName);
        using var client = CreateClient(factory);

        var response = await client.GetAsync("/Account/Login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task HealthEndpoints_AreAnonymousAndReadinessChecksSqlServer()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("HealthChecks");

        using var factory = CreateFactory(databaseName);
        using var client = CreateClient(factory);

        using var liveResponse = await client.GetAsync("/health/live");
        using var readyResponse = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode);
        Assert.Contains(
            "Healthy",
            await liveResponse.Content.ReadAsStringAsync());
        Assert.Contains(
            "Healthy",
            await readyResponse.Content.ReadAsStringAsync());
    }

    [Fact]
    public void ProductionEnvironment_RejectsMissingSecurityConfiguration()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["AllowedHosts"] = "localhost",
                            ["ConnectionStrings:DefaultConnection"] =
                                "Server=localhost;Database=Unsafe;Integrated Security=True;Encrypt=False;TrustServerCertificate=True"
                        }));
            });

        var exception = Assert.ThrowsAny<Exception>(() =>
            factory.CreateClient());

        Assert.Contains(
            "Production requires persistent Data Protection keys",
            exception.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProductionEnvironment_AcceptsSecureConfigurationWithTemporaryPfx()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("ProductionStartup");
        var certificateDirectory =
            _fixture.CreateTemporaryDirectory("ProductionCertificate");
        var certificatePath =
            Path.Combine(certificateDirectory, "data-protection.pfx");
        var connectionStringPath =
            Path.Combine(certificateDirectory, "app-connection-string.txt");
        var certificatePasswordPath =
            Path.Combine(certificateDirectory, "data-protection-password.txt");
        const string certificatePassword = "Synthetic-Test-Pfx-Only";

        using (var rsa = RSA.Create(2048))
        {
            var request = new CertificateRequest(
                "CN=DiveCenterManager Integration Test",
                rsa,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(
                new X509KeyUsageExtension(
                    X509KeyUsageFlags.KeyEncipherment |
                    X509KeyUsageFlags.DigitalSignature,
                    critical: true));

            using var certificate = request.CreateSelfSigned(
                DateTimeOffset.UtcNow.AddMinutes(-5),
                DateTimeOffset.UtcNow.AddDays(1));
            File.WriteAllBytes(
                certificatePath,
                certificate.Export(
                    X509ContentType.Pfx,
                    certificatePassword));
        }

        var secureConnection =
            new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
                _fixture.ConnectionString(databaseName))
            {
                Encrypt = true,
                TrustServerCertificate = false
            }.ConnectionString;

        await File.WriteAllTextAsync(
            connectionStringPath,
            secureConnection);
        await File.WriteAllTextAsync(
            certificatePasswordPath,
            certificatePassword);

        var environmentSettings = new Dictionary<string, string?>
        {
            ["AllowedHosts"] = "localhost",
            ["ConnectionStrings__DefaultConnectionFile"] =
                connectionStringPath,
            ["DataProtection__KeysPath"] = certificateDirectory,
            ["DataProtection__CertificatePath"] = certificatePath,
            ["DataProtection__CertificatePasswordFile"] =
                certificatePasswordPath
        };
        var originalSettings = environmentSettings.Keys.ToDictionary(
            key => key,
            Environment.GetEnvironmentVariable);

        try
        {
            foreach (var setting in environmentSettings)
            {
                Environment.SetEnvironmentVariable(
                    setting.Key,
                    setting.Value);
            }

            using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                    builder.UseEnvironment("Production"));
            using var client = CreateClient(factory);
            using var response = await client.GetAsync("/health/live");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            foreach (var setting in originalSettings)
            {
                Environment.SetEnvironmentVariable(
                    setting.Key,
                    setting.Value);
            }
        }
    }

    [Fact]
    public async Task Login_RequiresAntiforgeryTokenAndIsRateLimited()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("LoginSecurity");
        var users = _fixture.AppUsers(databaseName);
        Assert.True(await users.TryCreateInitialAdminAsync(
            "admin", "Admin1!SecurePassword", "Admin"));

        using var factory = CreateFactory(databaseName);
        using var client = CreateClient(factory);

        var noTokenResponse = await client.PostAsync(
            "/Account/Login",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Username"] = "admin",
                ["Password"] = "wrong-password"
            }));

        Assert.Equal(HttpStatusCode.BadRequest, noTokenResponse.StatusCode);

        var token = await GetAntiforgeryTokenAsync(client, "/Account/Login");
        HttpResponseMessage? finalResponse = null;

        for (var attempt = 0; attempt < 6; attempt++)
        {
            finalResponse?.Dispose();
            finalResponse = await PostLoginAsync(
                client,
                "admin",
                "wrong-password",
                token);
        }

        using (finalResponse)
        {
            Assert.NotNull(finalResponse);
            Assert.Equal(
                HttpStatusCode.TooManyRequests,
                finalResponse.StatusCode);
        }
    }

    [Fact]
    public async Task AdminAndUserRoleBoundaries_AreEnforcedServerSide()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("RoleBoundaries");
        var users = _fixture.AppUsers(databaseName);
        Assert.True(await users.TryCreateInitialAdminAsync(
            "admin", "Admin1!SecurePassword", "Admin"));
        await users.CreateAsync(
            "ordinary-user",
            "User1!SecurePassword",
            "Ordinary User",
            "User");

        using var factory = CreateFactory(databaseName);

        using (var adminClient = CreateClient(factory))
        {
            await LoginAsync(
                adminClient,
                "admin",
                "Admin1!SecurePassword");
            using var response = await adminClient.GetAsync("/Users");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var userClient = CreateClient(factory))
        {
            await LoginAsync(
                userClient,
                "ordinary-user",
                "User1!SecurePassword");

            using var adminResponse = await userClient.GetAsync("/Users");
            Assert.Equal(HttpStatusCode.Redirect, adminResponse.StatusCode);
            Assert.Contains(
                "/Account/AccessDenied",
                adminResponse.Headers.Location?.OriginalString);

            using var reservationsResponse =
                await userClient.GetAsync("/Reservations");
            Assert.Equal(HttpStatusCode.OK, reservationsResponse.StatusCode);
        }
    }

    [Fact]
    public async Task DeactivatedUser_CannotContinueUsingExistingCookie()
    {
        var databaseName =
            await _fixture.CreateDatabaseAsync("CookieInvalidation");
        var users = _fixture.AppUsers(databaseName);
        Assert.True(await users.TryCreateInitialAdminAsync(
            "admin", "Admin1!SecurePassword", "Admin"));
        var userId = await users.CreateAsync(
            "ordinary-user",
            "User1!SecurePassword",
            "Ordinary User",
            "User");

        using var factory = CreateFactory(databaseName);
        using var client = CreateClient(factory);
        await LoginAsync(
            client,
            "ordinary-user",
            "User1!SecurePassword");

        Assert.True(await users.ToggleActiveStatusAsync(userId));

        using var response = await client.GetAsync("/Reservations");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(
            "/Account/Login",
            response.Headers.Location?.OriginalString);
    }

    private WebApplicationFactory<Program> CreateFactory(string databaseName) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:DefaultConnection"] =
                                _fixture.ConnectionString(databaseName),
                            ["AllowedHosts"] = "localhost"
                        }));
            });

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });
        client.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("text/html"));
        return client;
    }

    private static async Task LoginAsync(
        HttpClient client,
        string username,
        string password)
    {
        var token = await GetAntiforgeryTokenAsync(client, "/Account/Login");
        using var response = await PostLoginAsync(
            client,
            username,
            password,
            token);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private static async Task<string> GetAntiforgeryTokenAsync(
        HttpClient client,
        string path)
    {
        using var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();
        var match = AntiforgeryTokenPattern().Match(html);

        Assert.True(match.Success, "Antiforgery token was not rendered.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static Task<HttpResponseMessage> PostLoginAsync(
        HttpClient client,
        string username,
        string password,
        string token) =>
        client.PostAsync(
            "/Account/Login",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Username"] = username,
                ["Password"] = password,
                ["__RequestVerificationToken"] = token
            }));

    [GeneratedRegex(
        "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AntiforgeryTokenPattern();
}
