using System.Net;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using DiveCenterManager.Data;
using DiveCenterManager.Health;
using DiveCenterManager.Models;
using DiveCenterManager.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

AddSecretFileConfiguration(
    builder.Configuration,
    "ConnectionStrings:DefaultConnection",
    "ConnectionStrings:DefaultConnectionFile");
AddSecretFileConfiguration(
    builder.Configuration,
    "DataProtection:CertificatePassword",
    "DataProtection:CertificatePasswordFile");

// MVC
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;

    foreach (var value in builder.Configuration
                 .GetSection("ReverseProxy:KnownProxies")
                 .Get<string[]>() ?? [])
    {
        if (!IPAddress.TryParse(value, out var address))
        {
            throw new InvalidOperationException(
                "ReverseProxy:KnownProxies contains an invalid IP address.");
        }

        options.KnownProxies.Add(address);
    }

    foreach (var value in builder.Configuration
                 .GetSection("ReverseProxy:KnownNetworks")
                 .Get<string[]>() ?? [])
    {
        if (!System.Net.IPNetwork.TryParse(value, out var network))
        {
            throw new InvalidOperationException(
                "ReverseProxy:KnownNetworks contains an invalid CIDR network.");
        }

        options.KnownIPNetworks.Add(network);
    }
});

builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(180);
    options.IncludeSubDomains = false;
    options.Preload = false;
});

var dataProtection = builder.Services
    .AddDataProtection()
    .SetApplicationName("DiveCenterManager");

var dataProtectionKeysPath =
    builder.Configuration["DataProtection:KeysPath"];

if (!string.IsNullOrWhiteSpace(dataProtectionKeysPath))
{
    dataProtection.PersistKeysToFileSystem(
        new DirectoryInfo(dataProtectionKeysPath));
}

var dataProtectionCertificatePath =
    builder.Configuration["DataProtection:CertificatePath"];

if (!string.IsNullOrWhiteSpace(dataProtectionCertificatePath))
{
    var certificatePassword =
        builder.Configuration["DataProtection:CertificatePassword"];

    var certificate = X509CertificateLoader.LoadPkcs12FromFile(
        dataProtectionCertificatePath,
        certificatePassword);

    dataProtection.ProtectKeysWithCertificate(certificate);
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("authentication", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

builder.Services.AddHealthChecks()
    .AddCheck<SqlServerReadinessHealthCheck>(
        "sql-server",
        failureStatus: HealthStatus.Unhealthy,
        tags: ["ready"]);

// Database
builder.Services.AddSingleton<SqlConnectionFactory>();

// Application Services
builder.Services.AddScoped<DiveSiteService>();
builder.Services.AddScoped<BoatService>();
builder.Services.AddScoped<CurrencyService>();
builder.Services.AddScoped<ActivityService>();
builder.Services.AddScoped<OperationalRoleService>();
builder.Services.AddScoped<StaffService>();
builder.Services.AddScoped<EquipmentService>();
builder.Services.AddScoped<TransactionCategoryService>();
builder.Services.AddScoped<TransactionService>();
builder.Services.AddScoped<ReservationService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<ReportsService>();

// Authentication Services
builder.Services.AddScoped<
    IPasswordHasher<AppUser>,
    PasswordHasher<AppUser>>();

builder.Services.AddScoped<AppUserService>();

builder.Services
    .AddAuthentication(
        CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = builder.Environment.IsDevelopment()
            ? "DiveCenterManager.Auth"
            : "__Host-DiveCenterManager.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";

        options.ExpireTimeSpan =
            TimeSpan.FromHours(8);

        options.SlidingExpiration = true;

        options.Events.OnValidatePrincipal =
            async context =>
            {
                var userIdValue =
                    context.Principal?
                        .FindFirst(
                            ClaimTypes.NameIdentifier)?
                        .Value;

                if (!int.TryParse(
                        userIdValue,
                        out var userId))
                {
                    context.RejectPrincipal();

                    await context.HttpContext
                        .SignOutAsync(
                            CookieAuthenticationDefaults
                                .AuthenticationScheme);

                    return;
                }

                var appUserService =
                    context.HttpContext
                        .RequestServices
                        .GetRequiredService<AppUserService>();

                var user =
                    await appUserService
                        .GetAuthenticationUserByIdAsync(
                            userId);

                if (user is null ||
                    !user.IsActive)
                {
                    context.RejectPrincipal();

                    await context.HttpContext
                        .SignOutAsync(
                            CookieAuthenticationDefaults
                                .AuthenticationScheme);

                    return;
                }

                var cookieRole =
                    context.Principal?
                        .FindFirst(
                            ClaimTypes.Role)?
                        .Value;

                if (cookieRole != user.SystemRole)
                {
                    context.RejectPrincipal();

                    await context.HttpContext
                        .SignOutAsync(
                            CookieAuthenticationDefaults
                                .AuthenticationScheme);

                    return;
                }

                var securityVersionValue =
                    context.Principal?
                        .FindFirst(
                            "SecurityVersion")?
                        .Value;

                if (!int.TryParse(
                        securityVersionValue,
                        out var cookieSecurityVersion))
                {
                    context.RejectPrincipal();

                    await context.HttpContext
                        .SignOutAsync(
                            CookieAuthenticationDefaults
                                .AuthenticationScheme);

                    return;
                }

                if (cookieSecurityVersion !=
                    user.SecurityVersion)
                {
                    context.RejectPrincipal();

                    await context.HttpContext
                        .SignOutAsync(
                            CookieAuthenticationDefaults
                                .AuthenticationScheme);
                }
            };
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy =
        new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
});

var app = builder.Build();

if (app.Environment.IsProduction())
{
    var allowedHosts = builder.Configuration["AllowedHosts"];

    if (string.IsNullOrWhiteSpace(allowedHosts) ||
        allowedHosts.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Any(host => host.Trim() == "*"))
    {
        throw new InvalidOperationException(
            "Production requires an explicit AllowedHosts value.");
    }

    if (string.IsNullOrWhiteSpace(dataProtectionKeysPath) ||
        string.IsNullOrWhiteSpace(dataProtectionCertificatePath))
    {
        throw new InvalidOperationException(
            "Production requires persistent Data Protection keys and a key-protection certificate.");
    }

    var connectionString =
        builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException(
            "Production requires DefaultConnection configuration.");

    var connectionStringBuilder =
        new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            connectionString);

    if (connectionStringBuilder.TrustServerCertificate ||
        !connectionStringBuilder.Encrypt)
    {
        throw new InvalidOperationException(
            "Production SQL Server connections must use encryption with certificate validation.");
    }
}

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] =
        "strict-origin-when-cross-origin";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; " +
        "base-uri 'self'; " +
        "font-src 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'; " +
        "img-src 'self' data:; " +
        "object-src 'none'; " +
        "script-src 'self' 'unsafe-inline'; " +
        "style-src 'self' 'unsafe-inline'";

    await next();
});

app.UseStaticFiles();

app.UseRouting();

app.UseRateLimiter();

app.UseAuthentication();

app.UseAuthorization();

static Task WriteHealthResponse(
    HttpContext context,
    HealthReport report)
{
    context.Response.ContentType = "application/json; charset=utf-8";

    return context.Response.WriteAsJsonAsync(new
    {
        status = report.Status.ToString()
    });
}

static void AddSecretFileConfiguration(
    ConfigurationManager configuration,
    string destinationKey,
    string pathKey)
{
    var path = configuration[pathKey];

    if (string.IsNullOrWhiteSpace(path))
    {
        return;
    }

    if (!Path.IsPathFullyQualified(path))
    {
        throw new InvalidOperationException(
            $"{pathKey} must be an absolute path.");
    }

    var value = File.ReadAllText(path).TrimEnd('\r', '\n');

    if (string.IsNullOrWhiteSpace(value))
    {
        throw new InvalidOperationException(
            $"The secret file configured by {pathKey} is empty.");
    }

    configuration[destinationKey] = value;
}

app.MapHealthChecks(
        "/health/live",
        new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteHealthResponse
        })
    .AllowAnonymous();

app.MapHealthChecks(
        "/health/ready",
        new HealthCheckOptions
        {
            Predicate = registration =>
                registration.Tags.Contains("ready"),
            ResponseWriter = WriteHealthResponse
        })
    .AllowAnonymous();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Account}/{action=Index}/{id?}");

app.Run();

public partial class Program;
