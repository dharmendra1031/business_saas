using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BusinessSaas.Api.Data;
using BusinessSaas.Api.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class BusinessFlowTests
{
    [Fact]
    public async Task Accounts_are_isolated_and_business_creation_is_idempotent()
    {
        using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(database));
            });
        });

        using var owner = factory.CreateClient();
        using var stranger = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/ready")).StatusCode);

        var unauthenticated = await stranger.GetAsync("/api/businesses");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(
            unauthenticated.Headers.GetValues("X-Request-Id").Single()));

        await RegisterAndLogin(owner, "owner@example.test");
        await RegisterAndLogin(stranger, "stranger@example.test");

        var authOptions = await owner.GetFromJsonAsync<JsonElement>("/api/auth/options");
        Assert.True(authOptions.GetProperty("canRegister").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await stranger.GetAsync("/api/auth/me")).StatusCode);
        using var admin = factory.CreateClient();
        await SignInProvisioningAdmin(factory.Services, admin, "provisioning-admin@example.test",
            "owner@example.test", "stranger@example.test");

        // Unpublished templates must not appear in onboarding or be accepted by the API.
        long unsupportedTypeId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var unsupportedType = await db.BusinessTypes.SingleAsync(x => x.Code == "SALON");
            Assert.False(unsupportedType.IsSupported);
            Assert.Equal("Coming Soon", unsupportedType.ReleaseState);
            unsupportedTypeId = unsupportedType.Id;
        }

        var types = await owner.GetFromJsonAsync<JsonElement>("/api/business-types");
        Assert.Single(types.EnumerateArray());
        Assert.Equal("RETAIL", types[0].GetProperty("code").GetString());

        var unsupported = await Post(admin, "/api/platform/businesses", new
        {
            name = "Unreleased Salon",
            businessTypeId = unsupportedTypeId,
            countryCode = "IN",
            currencyCode = "INR",
            timeZoneId = "Asia/Kolkata",
            ownerEmail = "owner@example.test",
            locationName = "Main Shop",
            planCode = "STARTER",
            requestKey = "unsupported-salon-20261111"
        });
        Assert.Equal(HttpStatusCode.Conflict, unsupported.StatusCode);

        var markets = await owner.GetFromJsonAsync<JsonElement>("/api/business-markets");
        Assert.Equal(249, markets.GetArrayLength());
        Assert.Contains(markets.EnumerateArray(), item => item.GetProperty("code").GetString() == "IN");
        Assert.Contains(markets.EnumerateArray(), item => item.GetProperty("code").GetString() == "US");
        Assert.Contains(markets.EnumerateArray(), item => item.GetProperty("code").GetString() == "KW");

        var invalidMarket = await Post(admin, "/api/platform/businesses", new
        {
            name = "Invalid Country Shop",
            businessTypeId = 1,
            countryCode = "XX",
            currencyCode = "USD",
            timeZoneId = "Unknown/Zone",
            ownerEmail = "owner@example.test",
            locationName = "Main Shop",
            planCode = "STARTER",
            requestKey = "invalid-market-20261110"
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidMarket.StatusCode);

        var invalidCurrency = await Post(admin, "/api/platform/businesses", new
        {
            name = "Wrong Currency Shop",
            businessTypeId = 1,
            countryCode = "IN",
            currencyCode = "USD",
            timeZoneId = "Asia/Kolkata",
            ownerEmail = "owner@example.test",
            locationName = "Main Shop",
            planCode = "STARTER",
            requestKey = "invalid-currency-20261110"
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidCurrency.StatusCode);

        var usaMarket = await Post(admin, "/api/platform/businesses", new
        {
            name = "West Coast Retail",
            businessTypeId = 1,
            countryCode = "US",
            currencyCode = "USD",
            timeZoneId = "America/Los_Angeles",
            ownerEmail = "owner@example.test",
            locationName = "Main Shop",
            planCode = "STARTER",
            requestKey = "united-states-20261110"
        });
        Assert.Equal(HttpStatusCode.Created, usaMarket.StatusCode);

        var creation = new
        {
            name = "Main Retail Shop",
            businessTypeId = 1,
            countryCode = "IN",
            currencyCode = "INR",
            timeZoneId = "Asia/Kolkata",
            ownerEmail = "owner@example.test",
            locationName = "Main Shop",
            planCode = "STARTER",
            requestKey = "request-main-20261109"
        };

        var first = await Post(admin, "/api/platform/businesses", creation);
        Assert.True(first.StatusCode == HttpStatusCode.Created, await first.Content.ReadAsStringAsync());
        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.True(firstId > 0);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.RetailCategories.CountAsync(x =>
                x.BusinessId == firstId && x.NameKey == "GENERAL"));
            Assert.Equal(1, await db.RetailUnits.CountAsync(x =>
                x.BusinessId == firstId && x.Code == "ITEM"));
        }

        var retry = await Post(admin, "/api/platform/businesses", creation);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var sameId = (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(firstId, sameId);

        var owned = await owner.GetFromJsonAsync<JsonElement>("/api/businesses");
        Assert.Equal(2, owned.GetArrayLength());

        var anotherOwned = await Post(admin, "/api/platform/businesses", new
        {
            name = "Owner's Second Shop",
            businessTypeId = 1,
            countryCode = "KW",
            currencyCode = "KWD",
            timeZoneId = "Asia/Kuwait",
            ownerEmail = "owner@example.test",
            locationName = "Main Shop",
            planCode = "STARTER",
            requestKey = "request-second-owned-20261109"
        });
        Assert.Equal(HttpStatusCode.Created, anotherOwned.StatusCode);
        var otherOwnedId = (await anotherOwned.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        Assert.NotEqual(firstId, otherOwnedId);

        owned = await owner.GetFromJsonAsync<JsonElement>("/api/businesses");
        Assert.Equal(3, owned.GetArrayLength());
        Assert.Equal(HttpStatusCode.OK,
            (await owner.GetAsync($"/api/businesses/{otherOwnedId}/dashboard")).StatusCode);
        var ownerDashboardData = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{otherOwnedId}/dashboard");
        Assert.True(ownerDashboardData.GetProperty("canOperate").GetBoolean());
        Assert.Equal("Trial", ownerDashboardData.GetProperty("subscription").GetProperty("status").GetString());
        Assert.Equal("Trial", ownerDashboardData.GetProperty("accessStatus").GetString());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var subscription = await db.BusinessSubscriptions
                .SingleAsync(x => x.BusinessId == otherOwnedId);
            subscription.TrialEndsAtUtc = DateTime.UtcNow.AddDays(-1);
            await db.SaveChangesAsync();
        }
        ownerDashboardData = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{otherOwnedId}/dashboard");
        Assert.False(ownerDashboardData.GetProperty("canOperate").GetBoolean());
        Assert.Equal("TrialExpired", ownerDashboardData.GetProperty("accessStatus").GetString());

        foreach (var (status, expectedAccess, canOperate) in new[]
        {
            // Status alone never proves payment or grants paid access.
            ("Active", "Inactive", false),
            ("Suspended", "Suspended", false),
            ("PastDue", "Inactive", false),
            ("Grace", "Inactive", false),
            ("Cancelled", "Inactive", false),
            ("Trial", "TrialExpired", false)
        })
        {
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var subscription = await db.BusinessSubscriptions
                    .SingleAsync(x => x.BusinessId == otherOwnedId);
                subscription.Status = status;
                await db.SaveChangesAsync();
            }

            var current = await owner.GetFromJsonAsync<JsonElement>(
                $"/api/businesses/{otherOwnedId}/dashboard");
            Assert.Equal(expectedAccess, current.GetProperty("accessStatus").GetString());
            Assert.Equal(canOperate, current.GetProperty("canOperate").GetBoolean());
        }

        var second = await Post(admin, "/api/platform/businesses", new
        {
            name = "Another Shop",
            businessTypeId = 1,
            countryCode = "IN",
            currencyCode = "INR",
            timeZoneId = "Asia/Kolkata",
            ownerEmail = "stranger@example.test",
            locationName = "Main Shop",
            planCode = "STARTER",
            requestKey = "request-other-20261109"
        });
        Assert.True(second.StatusCode == HttpStatusCode.Created, await second.Content.ReadAsStringAsync());
        var secondId = (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.NotEqual(firstId, secondId);

        var ownerDashboard = await owner.GetAsync($"/api/businesses/{firstId}/dashboard");
        Assert.Equal(HttpStatusCode.OK, ownerDashboard.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound,
            (await stranger.GetAsync($"/api/businesses/{firstId}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.GetAsync($"/api/businesses/{secondId}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await stranger.GetAsync($"/api/businesses/{otherOwnedId}/dashboard")).StatusCode);

        var strangerList = await stranger.GetFromJsonAsync<JsonElement>("/api/businesses");
        Assert.Equal(1, strangerList.GetArrayLength());
        Assert.Equal(secondId, strangerList[0].GetProperty("id").GetInt64());

        // Membership removal must take effect without requiring the old cookie to expire.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var member = await db.BusinessUsers.SingleAsync(x => x.BusinessId == firstId);
            db.BusinessUsers.Remove(member);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.GetAsync($"/api/businesses/{firstId}/dashboard")).StatusCode);
        var remaining = await owner.GetFromJsonAsync<JsonElement>("/api/businesses");
        Assert.DoesNotContain(remaining.EnumerateArray(),
            item => item.GetProperty("id").GetInt64() == firstId);
    }

    [Fact]
    public async Task Business_staff_access_is_owner_managed_and_tenant_scoped()
    {
        using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(database));
            });
        });

        using var owner = factory.CreateClient();
        using var manager = factory.CreateClient();
        using var cashier = factory.CreateClient();
        using var outsider = factory.CreateClient();

        await RegisterAndLogin(owner, "team-owner@example.test");
        await RegisterAndLogin(manager, "team-manager@example.test");
        await RegisterAndLogin(cashier, "team-cashier@example.test");
        await RegisterAndLogin(outsider, "team-outsider@example.test");

        var businessId = await BusinessFixtures.SeedAsync(factory.Services, owner,
            "Team Retail", "team-owner-request-20261111");
        var staffPath = $"/api/businesses/{businessId}/staff";

        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(staffPath)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, staffPath,
                new { email = "team-manager@example.test", roleCode = "Owner" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, staffPath,
                new { email = "unknown@example.test", roleCode = "Manager" })).StatusCode);

        var managerAdded = await Post(owner, staffPath,
            new { email = "team-manager@example.test", roleCode = "Manager" });
        Assert.Equal(HttpStatusCode.OK, managerAdded.StatusCode);

        var cashierAdded = await Post(owner, staffPath,
            new { email = "team-cashier@example.test", roleCode = "Cashier" });
        Assert.Equal(HttpStatusCode.OK, cashierAdded.StatusCode);
        var cashierId = (await cashierAdded.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("userId").GetInt64();

        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(owner, staffPath,
                new { email = "team-manager@example.test", roleCode = "Cashier" })).StatusCode);
        var members = await owner.GetFromJsonAsync<JsonElement>(staffPath);
        Assert.Equal(3, members.GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(staffPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Post(manager, staffPath,
                new { email = "team-outsider@example.test", roleCode = "Cashier" })).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.BusinessLocations.Add(new BusinessLocation
            {
                BusinessId = businessId,
                Code = "SIDE",
                Name = "Other Location",
                IsPrimary = false
            });
            await db.SaveChangesAsync();
        }

        var ownerDashboard = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{businessId}/dashboard");
        Assert.Equal("Owner", ownerDashboard.GetProperty("roleCode").GetString());
        Assert.Equal(2, ownerDashboard.GetProperty("locations").GetArrayLength());

        var managerDashboard = await manager.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{businessId}/dashboard");
        Assert.Equal("Manager", managerDashboard.GetProperty("roleCode").GetString());
        Assert.Single(managerDashboard.GetProperty("locations").EnumerateArray());

        var cashierDashboard = await cashier.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{businessId}/dashboard");
        Assert.Equal("Cashier", cashierDashboard.GetProperty("roleCode").GetString());
        Assert.Single(cashierDashboard.GetProperty("locations").EnumerateArray());

        var csrf = await owner.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        var ownerDetails = await owner.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var ownerId = ownerDetails.GetProperty("id").GetInt64();
        using var revokeOwner = new HttpRequestMessage(HttpMethod.Delete,
            $"/api/businesses/{businessId}/staff/{ownerId}");
        revokeOwner.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.SendAsync(revokeOwner)).StatusCode);

        using var revokeCashier = new HttpRequestMessage(HttpMethod.Delete,
            $"/api/businesses/{businessId}/staff/{cashierId}");
        revokeCashier.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NoContent,
            (await owner.SendAsync(revokeCashier)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await cashier.GetAsync($"/api/businesses/{businessId}/dashboard")).StatusCode);

        // Bind the paid subscription to an immutable two-user plan. A newer
        // published version must not silently raise the assigned quota.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var assigned = new PublishedPlanVersion
            {
                PlanCode = "STARTER", Version = 1, SourceDraftRevision = 1,
                CurrencyCode = "INR", MonthlyPrice = 100, QuarterlyPrice = 300,
                YearlyPrice = 1200, MaxLocations = 1, MaxUsers = 2, MaxProducts = 100,
                PublishedByUserId = ownerId
            };
            db.PublishedPlanVersions.Add(assigned);
            db.PublishedPlanVersions.Add(new PublishedPlanVersion
            {
                PlanCode = "STARTER", Version = 2, SourceDraftRevision = 2,
                CurrencyCode = "INR", MonthlyPrice = 100, QuarterlyPrice = 300,
                YearlyPrice = 1200, MaxLocations = 1, MaxUsers = 10, MaxProducts = 100,
                PublishedByUserId = ownerId
            });
            await db.SaveChangesAsync();
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == businessId);
            subscription.Status = "Active";
            subscription.PaidPlanVersionId = assigned.Id;
            subscription.PaidStartsAtUtc = DateTime.UtcNow.AddDays(-1);
            subscription.PaidEndsAtUtc = DateTime.UtcNow.AddDays(20);
            await db.SaveChangesAsync();
        }
        var overLimit = await Post(owner, staffPath,
            new { email = "team-outsider@example.test", roleCode = "Cashier" });
        Assert.Equal(HttpStatusCode.Conflict, overLimit.StatusCode);
        Assert.Equal("PLAN_USER_LIMIT_REACHED", (await overLimit.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());
        var managerId = (await managerAdded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetInt64();
        async Task<HttpResponseMessage> ChangeManagerStatus(bool active, bool expected)
        {
            using var req = new HttpRequestMessage(HttpMethod.Put, staffPath + "/" + managerId + "/status");
            req.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
            req.Content = JsonContent.Create(new { isActive = active, expectedIsActive = expected });
            return await owner.SendAsync(req);
        }
        Assert.Equal(HttpStatusCode.NoContent, (await ChangeManagerStatus(false, true)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(owner, staffPath,
            new { email = "team-outsider@example.test", roleCode = "Cashier" })).StatusCode);
        var reactivate = await ChangeManagerStatus(true, false);
        Assert.Equal(HttpStatusCode.Conflict, reactivate.StatusCode);
        Assert.Equal("PLAN_USER_LIMIT_REACHED", (await reactivate.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());
    }

    [Fact]
    public async Task Failed_sign_ins_lock_the_account_after_five_attempts()
    {
        using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(database));
            });
        });

        using var client = factory.CreateClient();
        var registered = await Post(client, "/api/auth/register", new
        {
            email = "lockout@example.test",
            password = "SecurePassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var response = await Post(client, "/api/auth/login", new
            {
                email = "lockout@example.test",
                password = "WrongPassword123!"
            });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var locked = await Post(client, "/api/auth/login", new
        {
            email = "lockout@example.test",
            password = "WrongPassword123!"
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);

        var correctWhileLocked = await Post(client, "/api/auth/login", new
        {
            email = "lockout@example.test",
            password = "SecurePassword123!"
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, correctWhileLocked.StatusCode);
    }

    [Fact]
    public async Task Platform_directory_requires_configured_owner_and_respects_paging()
    {
        using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();

        const string webhookSecret = "unit-testing-webhook-secret-for-razorpay-2026";
        var gateway = new StubRazorpayGateway();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Payments:Enabled"] = "true",
                    ["Razorpay:Mode"] = "Test",
                    ["Razorpay:KeyId"] = "rzp_test_unit_fake_123",
                    ["Razorpay:KeySecret"] = "fake-unit-secret-never-live",
                    ["Razorpay:WebhookSecret"] = webhookSecret
                }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.RemoveAll<IRazorpayGateway>();
                services.AddSingleton<IRazorpayGateway>(gateway);
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(database));
            });
        });

        using var owner = factory.CreateClient();
        using var admin = factory.CreateClient();
        using var outsider = factory.CreateClient();
        using var anonymous = factory.CreateClient();

        await RegisterAndLogin(owner, "directory-owner@example.test");
        await RegisterAndLogin(admin, "directory-admin@example.test");
        await RegisterAndLogin(outsider, "directory-outsider@example.test");

        var firstId = await BusinessFixtures.SeedAsync(factory.Services, owner,
            "Alpha Retail", "directory-alpha-20261112");
        await BusinessFixtures.SeedAsync(factory.Services, outsider,
            "Beta Retail", "directory-beta-20261112");

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/platform/businesses")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/platform/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/platform/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/platform/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/platform/plans")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/platform/billing/drafts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync("/api/platform/billing/drafts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync($"/api/platform/billing/businesses/{firstId}/preview?cycle=Monthly"))
            .StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync("/api/platform/plans")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(owner, "/api/platform/businesses/1/extend-trial", new
            {
                additionalDays = 7, expectedTrialEndsAtUtc = DateTime.UtcNow,
                reason = "Not allowed for tenant owner"
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync("/api/platform/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync("/api/platform/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync("/api/platform/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync("/api/platform/businesses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/businesses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync($"/api/platform/businesses/{firstId}")).StatusCode);

        var access = await admin.GetFromJsonAsync<JsonElement>("/api/platform/access");
        Assert.False(access.GetProperty("canViewBusinesses").GetBoolean());
        Assert.False(access.GetProperty("canManageLicenses").GetBoolean());

        long platformOwnerId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            platformOwnerId = await db.Users
                .Where(x => x.Email == "directory-admin@example.test")
                .Select(x => x.Id).SingleAsync();

            // A legacy permission claim must not grant another customer platform access.
            var outsiderId = await db.Users
                .Where(x => x.Email == "directory-outsider@example.test")
                .Select(x => x.Id).SingleAsync();
            db.Set<Microsoft.AspNetCore.Identity.IdentityUserClaim<long>>().Add(new()
            {
                UserId = outsiderId,
                ClaimType = "platform.permission",
                ClaimValue = "businesses.view"
            });
            // Even an old tenant membership must not let the platform owner see shop data.
            db.BusinessUsers.Add(new BusinessUser
            {
                BusinessId = firstId,
                UserId = platformOwnerId,
                RoleCode = "Manager"
            });
            await db.SaveChangesAsync();
            scope.ServiceProvider.GetRequiredService<IConfiguration>()["Platform:OwnerUserId"]
                = platformOwnerId.ToString();
        }

        access = await admin.GetFromJsonAsync<JsonElement>("/api/platform/access");
        Assert.True(access.GetProperty("isPlatformOwner").GetBoolean());
        Assert.False(access.GetProperty("mfaVerified").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/businesses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/plans")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(admin, "/api/platform/plans/STARTER/draft",
                new { expectedRevision = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(admin, "/api/platform/plans/STARTER/publish",
                new { expectedDraftRevision = 1, expectedPublishedVersion = 0,
                      reason = "Not authorized without verified MFA" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/billing/drafts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(admin, "/api/platform/billing/drafts", new
            {
                businessId = firstId, expectedPlanVersionId = 1,
                billingCycle = "Monthly", requestKey = "mfa-not-verified-0001",
                reason = "MFA is required for drafting"
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(admin, $"/api/platform/businesses/{firstId}/subscription-status",
                new { action = "Suspend", expectedStatus = "Trial", reason = "No MFA access to suspend" }))
            .StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(admin, $"/api/platform/businesses/{firstId}/extend-trial", new
            {
                additionalDays = 7, expectedTrialEndsAtUtc = DateTime.UtcNow,
                reason = "MFA required before any change"
            })).StatusCode);

        var ownerMfa = await EnableOwnerMfaAndSignIn(admin, "directory-admin@example.test");
        access = await admin.GetFromJsonAsync<JsonElement>("/api/platform/access");
        Assert.True(access.GetProperty("mfaVerified").GetBoolean());
        Assert.Equal("SuperAdmin", access.GetProperty("roleCode").GetString());
        Assert.True(access.GetProperty("canViewBusinesses").GetBoolean());
        Assert.True(access.GetProperty("canManageLicenses").GetBoolean());
        Assert.Equal(HttpStatusCode.OK,
            (await admin.GetAsync("/api/platform/license-access")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.GetAsync("/api/platform/businesses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/businesses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync($"/api/businesses/{firstId}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(owner, $"/api/businesses/{firstId}/staff",
                new { email = "directory-admin@example.test", roleCode = "Cashier" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(admin, "/api/businesses", new
            {
                name = "Forbidden Super Admin Shop",
                businessTypeId = 1, countryCode = "IN", currencyCode = "INR",
                timeZoneId = "Asia/Kolkata", requestKey = "platform-owner-denied-create"
            })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.GetAsync("/api/platform/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.GetAsync("/api/platform/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.GetAsync("/api/platform/customers/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.GetAsync("/api/platform/audit")).StatusCode);

        // Only the verified MFA login grants platform access and produces a sign-in event.
        var audit = await admin.GetFromJsonAsync<JsonElement>("/api/platform/audit");
        Assert.Equal(2, audit.GetProperty("total").GetInt32());
        Assert.Equal(2, audit.GetProperty("items").GetArrayLength());
        foreach (var item in audit.GetProperty("items").EnumerateArray())
            Assert.Equal(DateTimeKind.Utc, item.GetProperty("createdAtUtc").GetDateTime().Kind);
        Assert.Equal("PlatformOwner.MfaEnabled", audit.GetProperty("items")[1]
            .GetProperty("action").GetString());
        Assert.Equal(8, ownerMfa.recoveryCodes.Length);
        Assert.True(audit.GetProperty("items")[0].GetProperty("id").GetInt64() > 0);
        Assert.Equal(platformOwnerId, audit.GetProperty("items")[0]
            .GetProperty("actorUserId").GetInt64());
        Assert.Equal("PlatformOwner.SignIn", audit.GetProperty("items")[0]
            .GetProperty("action").GetString());
        var eventId = audit.GetProperty("items")[1].GetProperty("id").GetInt64();
        var exactEvent = await admin.GetFromJsonAsync<JsonElement>($"/api/platform/audit?eventId={eventId}");
        Assert.Equal(1, exactEvent.GetProperty("total").GetInt32());
        Assert.Equal(eventId, exactEvent.GetProperty("items")[0].GetProperty("id").GetInt64());
        var actorEvents = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/platform/audit?actorUserId={platformOwnerId}&pageSize=1");
        Assert.Equal(2, actorEvents.GetProperty("total").GetInt32());
        Assert.Single(actorEvents.GetProperty("items").EnumerateArray());
        var otherActorEvents = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/audit?actorUserId=999999");
        Assert.Equal(0, otherActorEvents.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync($"/api/platform/audit?eventId={eventId}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync("/api/platform/audit?pageSize=100")).StatusCode);

        // Seed a real soon-to-expire trial; business creation defaults to a later expiry.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var firstTrial = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == firstId);
            firstTrial.TrialEndsAtUtc = DateTime.UtcNow.AddDays(2);
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync("/api/platform/overview?months=13")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.GetAsync("/api/platform/overview?months=12")).StatusCode);
        var annual = await admin.GetFromJsonAsync<JsonElement>("/api/platform/overview?months=12");
        Assert.Equal(12, annual.GetProperty("businessGrowth").GetArrayLength());

        var overview = await admin.GetFromJsonAsync<JsonElement>("/api/platform/overview");
        Assert.Equal(2, overview.GetProperty("totalCustomers").GetInt32());
        Assert.Equal(2, overview.GetProperty("totalBusinesses").GetInt32());
        Assert.Equal(0, overview.GetProperty("activeSubscriptions").GetInt32());
        Assert.Equal(2, overview.GetProperty("activeTrials").GetInt32());
        Assert.Equal(0, overview.GetProperty("expiredTrials").GetInt32());
        var growth = overview.GetProperty("businessGrowth");
        Assert.Equal(6, growth.GetArrayLength());
        Assert.Equal(2, growth.EnumerateArray().Sum(x =>
            x.GetProperty("businessesCreated").GetInt32()));
        Assert.Equal(1, overview.GetProperty("businessesByPlan").GetArrayLength());
        Assert.Equal("STARTER", overview.GetProperty("businessesByPlan")[0]
            .GetProperty("planCode").GetString());
        Assert.Equal(2, overview.GetProperty("businessesByPlan")[0]
            .GetProperty("businessCount").GetInt32());
        Assert.Equal(0, overview.GetProperty("unassignedBusinesses").GetInt32());
        Assert.Equal(1, overview.GetProperty("expiringTrialCount").GetInt32());
        Assert.Single(overview.GetProperty("expiringTrials").EnumerateArray());
        Assert.Equal(firstId, overview.GetProperty("expiringTrials")[0]
            .GetProperty("businessId").GetInt64());
        Assert.Equal("directory-owner@example.test", overview.GetProperty("expiringTrials")[0]
            .GetProperty("ownerEmail").GetString());
        Assert.EndsWith("Z", overview.GetProperty("expiringTrials")[0].GetProperty("trialEndsAtUtc").GetString()!);
        Assert.All(overview.GetProperty("recentActivity").EnumerateArray(), item =>
            Assert.EndsWith("Z", item.GetProperty("createdAtUtc").GetString()!));
        Assert.Equal(2, overview.GetProperty("recentActivity").GetArrayLength());
        Assert.Equal("PlatformOwner.SignIn", overview.GetProperty("recentActivity")[0]
            .GetProperty("action").GetString());

        // A suspended trial must not appear in active or expiring totals.
        // An expired trial still belongs to its assigned plan.
        DateTime dashboardOriginalTrialEnd;
        long dashboardSecondBusinessId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var first = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == firstId);
            var second = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId != firstId);
            dashboardOriginalTrialEnd = second.TrialEndsAtUtc;
            dashboardSecondBusinessId = second.BusinessId;
            first.Status = "Suspended";
            second.TrialEndsAtUtc = DateTime.UtcNow.AddDays(-1);
            await db.SaveChangesAsync();
        }
        var mixedDashboard = await admin.GetFromJsonAsync<JsonElement>("/api/platform/overview");
        Assert.Equal(2, mixedDashboard.GetProperty("totalBusinesses").GetInt32());
        Assert.Equal(0, mixedDashboard.GetProperty("activeTrials").GetInt32());
        Assert.Equal(1, mixedDashboard.GetProperty("expiredTrials").GetInt32());
        Assert.Equal(0, mixedDashboard.GetProperty("expiringTrialCount").GetInt32());
        Assert.Equal(2, mixedDashboard.GetProperty("businessesByPlan")[0].GetProperty("businessCount").GetInt32());
        var dashboardSuspended = await admin.GetFromJsonAsync<JsonElement>("/api/platform/businesses?status=Suspended");
        var dashboardExpired = await admin.GetFromJsonAsync<JsonElement>("/api/platform/businesses?status=TrialExpired");
        Assert.Equal(1, dashboardSuspended.GetProperty("total").GetInt32());
        Assert.Equal(1, dashboardExpired.GetProperty("total").GetInt32());
        Assert.Equal(dashboardSecondBusinessId, dashboardExpired.GetProperty("items")[0].GetProperty("id").GetInt64());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == firstId)).Status = "Trial";
            (await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == dashboardSecondBusinessId)).TrialEndsAtUtc = dashboardOriginalTrialEnd;
            await db.SaveChangesAsync();
        }

        // Dashboard drill-down counts must match the directory filters.
        foreach (var (metric, status) in new[] {
            ("activeSubscriptions", "Active"), ("activeTrials", "Trial"), ("expiredTrials", "TrialExpired") })
        {
            var dashboardDirectory = await admin.GetFromJsonAsync<JsonElement>("/api/platform/businesses?status=" + status);
            Assert.Equal(overview.GetProperty(metric).GetInt32(), dashboardDirectory.GetProperty("total").GetInt32());
        }

        var customers = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/customers?page=1&pageSize=1");
        Assert.Equal(2, customers.GetProperty("total").GetInt32());
        Assert.Single(customers.GetProperty("items").EnumerateArray());

        var filteredCustomers = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/customers?search=directory-owner");
        Assert.Equal(1, filteredCustomers.GetProperty("total").GetInt32());
        var customerId = filteredCustomers.GetProperty("items")[0].GetProperty("id").GetInt64();
        Assert.Equal("directory-owner@example.test",
            filteredCustomers.GetProperty("items")[0].GetProperty("email").GetString());
        Assert.Equal(1, filteredCustomers.GetProperty("items")[0]
            .GetProperty("ownedBusinessCount").GetInt32());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var customer = await db.Users.SingleAsync(x => x.Id == customerId);
            customer.EmailConfirmed = true;
            await db.SaveChangesAsync();
        }
        var verifiedCustomers = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/customers?search=directory&emailConfirmed=true&pageSize=1");
        Assert.Equal(1, verifiedCustomers.GetProperty("total").GetInt32());
        Assert.Equal(customerId, verifiedCustomers.GetProperty("items")[0].GetProperty("id").GetInt64());
        var unverifiedCustomers = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/customers?emailConfirmed=false");
        Assert.Equal(1, unverifiedCustomers.GetProperty("total").GetInt32());
        Assert.False(unverifiedCustomers.GetProperty("items")[0].GetProperty("emailConfirmed").GetBoolean());

        var customerDetail = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/platform/customers/{customerId}");
        Assert.Equal("directory-owner@example.test",
            customerDetail.GetProperty("email").GetString());
        Assert.Single(customerDetail.GetProperty("businesses").EnumerateArray());
        Assert.Equal(firstId, customerDetail.GetProperty("businesses")[0]
            .GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.GetAsync($"/api/platform/customers/{platformOwnerId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.GetAsync("/api/platform/customers/99999999")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync("/api/platform/customers?pageSize=100")).StatusCode);

        var page = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/businesses?page=1&pageSize=1");
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(1, page.GetProperty("page").GetInt32());

        var filtered = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/businesses?search=Alpha");
        Assert.Equal(1, filtered.GetProperty("total").GetInt32());
        Assert.Equal(firstId, filtered.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal("directory-owner@example.test",
            filtered.GetProperty("items")[0].GetProperty("ownerEmail").GetString());

        var starterTrials = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/businesses?planCode=starter&status=Trial&pageSize=1");
        Assert.Equal(2, starterTrials.GetProperty("total").GetInt32());
        Assert.Equal("Trial", starterTrials.GetProperty("items")[0].GetProperty("directoryStatus").GetString());
        var ownerAndType = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/businesses?ownerEmail=DIRECTORY-OWNER&businessTypeId=1&planCode=STARTER&status=Trial");
        Assert.Equal(1, ownerAndType.GetProperty("total").GetInt32());
        Assert.Equal(firstId, ownerAndType.GetProperty("items")[0].GetProperty("id").GetInt64());
        var mismatchedType = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/businesses?ownerEmail=directory-owner&businessTypeId=99999");
        Assert.Equal(0, mismatchedType.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync("/api/platform/businesses?businessTypeId=0")).StatusCode);
        var otherPlan = await admin.GetFromJsonAsync<JsonElement>("/api/platform/businesses?planCode=GROWTH");
        Assert.Equal(0, otherPlan.GetProperty("total").GetInt32());
        var expired = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/businesses?search=Alpha&planCode=STARTER&status=TrialExpired");
        Assert.Equal(0, expired.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync("/api/platform/businesses?status=unknown")).StatusCode);

        var details = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/platform/businesses/{firstId}");
        Assert.Equal("Alpha Retail", details.GetProperty("name").GetString());
        Assert.Equal(1, details.GetProperty("locationCount").GetInt32());
        Assert.Equal("Main Shop", details.GetProperty("primaryLocationName").GetString());
        Assert.Equal("Trial", details.GetProperty("subscriptionStatus").GetString());
        var directoryCreatedAt = filtered.GetProperty("items")[0].GetProperty("createdAtUtc").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, directoryCreatedAt.Kind);
        Assert.Equal(details.GetProperty("createdAtUtc").GetDateTime().Ticks, directoryCreatedAt.Ticks);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync("/api/platform/businesses?pageSize=100")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.GetAsync("/api/platform/businesses/9999999")).StatusCode);

        var plans = await admin.GetFromJsonAsync<JsonElement>("/api/platform/plans");
        Assert.Equal(5, plans.GetProperty("items").GetArrayLength());
        Assert.Equal("STARTER", plans.GetProperty("items")[0].GetProperty("code").GetString());
        Assert.Equal(2, plans.GetProperty("items")[0]
            .GetProperty("assignedBusinesses").GetInt32());
        Assert.False(plans.GetProperty("items")[0].GetProperty("pricingConfigured").GetBoolean());
        Assert.False(plans.GetProperty("items")[4].GetProperty("isPublic").GetBoolean());
        Assert.Equal(0, plans.GetProperty("unknownPlanAssignments").GetInt32());

        var originalEnd = overview.GetProperty("expiringTrials")[0]
            .GetProperty("trialEndsAtUtc").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, originalEnd.Kind);
        var request = new
        {
            additionalDays = 7,
            expectedTrialEndsAtUtc = originalEnd,
            reason = "Customer requested extra time for retail setup"
        };
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, $"/api/platform/businesses/{firstId}/extend-trial",
                new { additionalDays = 7, expectedTrialEndsAtUtc = originalEnd, reason = "short" }))
            .StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, $"/api/platform/businesses/{firstId}/extend-trial",
                new { additionalDays = 31, expectedTrialEndsAtUtc = originalEnd,
                    reason = "Exceeds approved extension limits" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Post(admin, "/api/platform/businesses/99999999/extend-trial", request))
            .StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(outsider, $"/api/platform/businesses/{firstId}/extend-trial", request))
            .StatusCode);

        var extension = await Post(admin, $"/api/platform/businesses/{firstId}/extend-trial", request);
        Assert.Equal(HttpStatusCode.OK, extension.StatusCode);
        var extended = await extension.Content.ReadFromJsonAsync<JsonElement>();
        var extendedEnd = extended.GetProperty("trialEndsAtUtc").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, extendedEnd.Kind);
        Assert.True(extendedEnd > originalEnd.AddDays(6));
        Assert.Equal(firstId, extended.GetProperty("businessId").GetInt64());
        Assert.True(extended.GetProperty("auditId").GetInt64() > 0);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, $"/api/platform/businesses/{firstId}/extend-trial", request))
            .StatusCode);

        var afterExtension = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{firstId}/dashboard");
        Assert.Equal(extendedEnd, afterExtension.GetProperty("subscription")
            .GetProperty("trialEndsAtUtc").GetDateTime());

        var trialAudit = await admin.GetFromJsonAsync<JsonElement>("/api/platform/audit");
        Assert.Equal(3, trialAudit.GetProperty("total").GetInt32());
        Assert.Equal("Business.TrialExtended", trialAudit.GetProperty("items")[0]
            .GetProperty("action").GetString());
        Assert.Equal(firstId, trialAudit.GetProperty("items")[0]
            .GetProperty("targetId").GetInt64());
        Assert.Equal(request.reason, trialAudit.GetProperty("items")[0]
            .GetProperty("reason").GetString());
        Assert.Equal(originalEnd.ToString("O"), trialAudit.GetProperty("items")[0]
            .GetProperty("previousValue").GetString());
        Assert.Equal(extendedEnd.ToString("O"), trialAudit.GetProperty("items")[0]
            .GetProperty("newValue").GetString());

        // Plan configuration is a revisioned draft only, never applied to current entitlements.
        var draftRequest = new
        {
            expectedRevision = 0,
            currencyCode = "INR",
            monthlyPrice = 799.50m,
            quarterlyPrice = 2099m,
            yearlyPrice = 7999m,
            maxLocations = 2,
            maxUsers = 5,
            maxProducts = 1000,
            reason = "Draft commercial terms for internal review"
        };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(outsider, "/api/platform/plans/STARTER/draft", draftRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Post(admin, "/api/platform/plans/UNKNOWN/draft", draftRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, "/api/platform/plans/STARTER/draft", new
            {
                expectedRevision = 0, currencyCode = "INR", monthlyPrice = 1.234m,
                reason = "Invalid precision must be rejected"
            })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, "/api/platform/plans/STARTER/draft", new
            {
                expectedRevision = 0, monthlyPrice = 199m,
                reason = "Currency missing from draft pricing"
            })).StatusCode);

        var draftSave = await Post(admin, "/api/platform/plans/STARTER/draft", draftRequest);
        Assert.Equal(HttpStatusCode.OK, draftSave.StatusCode);
        var savedDraft = await draftSave.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, savedDraft.GetProperty("revision").GetInt32());
        Assert.True(savedDraft.GetProperty("auditId").GetInt64() > 0);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/plans/STARTER/draft", draftRequest)).StatusCode);

        var configuredPlans = await admin.GetFromJsonAsync<JsonElement>("/api/platform/plans");
        Assert.Equal(1, configuredPlans.GetProperty("items")[0]
            .GetProperty("draft").GetProperty("revision").GetInt32());
        Assert.Equal(799.50m, configuredPlans.GetProperty("items")[0]
            .GetProperty("draft").GetProperty("monthlyPrice").GetDecimal());
        Assert.False(configuredPlans.GetProperty("items")[0]
            .GetProperty("pricingConfigured").GetBoolean());

        var revised = await Post(admin, "/api/platform/plans/STARTER/draft", new
        {
            expectedRevision = 1, currencyCode = "INR", monthlyPrice = 899.50m,
            quarterlyPrice = 2199m, yearlyPrice = 8399m,
            maxLocations = 3, maxUsers = 6, maxProducts = 1500,
            reason = "Revise unpublished plan after review"
        });
        Assert.Equal(HttpStatusCode.OK, revised.StatusCode);
        Assert.Equal(2, (await revised.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("revision").GetInt32());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.All(await db.BusinessSubscriptions.ToListAsync(),
                subscription => Assert.Equal("STARTER", subscription.PlanCode));
        }

        // Publishing snapshots a reviewed draft, but cannot activate paid subscribers.
        var publish = new
        {
            expectedDraftRevision = 2,
            expectedPublishedVersion = 0,
            reason = "Commercial owner approved the complete plan terms"
        };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(outsider, "/api/platform/plans/STARTER/publish", publish)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, "/api/platform/plans/ENTERPRISE/publish", publish)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/plans/STARTER/publish", new
            {
                expectedDraftRevision = 1,
                expectedPublishedVersion = 0,
                reason = "Trying to publish a stale draft revision"
            })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, "/api/platform/plans/STARTER/publish", new
            {
                expectedDraftRevision = 2, expectedPublishedVersion = 0,
                reason = "too short"
            })).StatusCode);

        var firstPublication = await Post(admin, "/api/platform/plans/STARTER/publish", publish);
        Assert.Equal(HttpStatusCode.OK, firstPublication.StatusCode);
        var published = await firstPublication.Content.ReadFromJsonAsync<JsonElement>();
        var publishedId = published.GetProperty("planVersionId").GetInt64();
        Assert.True(publishedId > 0);
        Assert.Equal(1, published.GetProperty("version").GetInt32());
        Assert.Equal(2, published.GetProperty("sourceDraftRevision").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/plans/STARTER/publish", publish)).StatusCode);

        var publishedPlans = await admin.GetFromJsonAsync<JsonElement>("/api/platform/plans");
        Assert.True(publishedPlans.GetProperty("items")[0]
            .GetProperty("pricingConfigured").GetBoolean());
        Assert.Equal(publishedId, publishedPlans.GetProperty("items")[0]
            .GetProperty("published").GetProperty("id").GetInt64());
        Assert.Equal(899.50m, publishedPlans.GetProperty("items")[0]
            .GetProperty("published").GetProperty("monthlyPrice").GetDecimal());

        var thirdDraft = await Post(admin, "/api/platform/plans/STARTER/draft", new
        {
            expectedRevision = 2, currencyCode = "INR", monthlyPrice = 1099m,
            quarterlyPrice = 3199m, yearlyPrice = 11999m,
            maxLocations = 4, maxUsers = 7, maxProducts = 2000,
            reason = "New commercial revision after first catalog publication"
        });
        Assert.Equal(HttpStatusCode.OK, thirdDraft.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/plans/STARTER/publish", publish)).StatusCode);
        var secondPublication = await Post(admin, "/api/platform/plans/STARTER/publish", new
        {
            expectedDraftRevision = 3, expectedPublishedVersion = 1,
            reason = "Reviewed the next catalog price and limits"
        });
        Assert.Equal(HttpStatusCode.OK, secondPublication.StatusCode);
        Assert.Equal(2, (await secondPublication.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("version").GetInt32());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var versions = await db.PublishedPlanVersions
                .Where(x => x.PlanCode == "STARTER").OrderBy(x => x.Version).ToListAsync();
            Assert.Equal(2, versions.Count);
            Assert.Equal(899.50m, versions[0].MonthlyPrice);
            Assert.Equal(1099m, versions[1].MonthlyPrice);
            Assert.All(await db.BusinessSubscriptions.ToListAsync(), item =>
            {
                Assert.Equal("STARTER", item.PlanCode);
                Assert.Equal("Trial", item.Status);
            });
        }

        // Drafts cover explicit periods, including anniversary-based start dates.
        var periodStart = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var periodEnd = periodStart.AddMonths(1);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync(
                $"/api/platform/billing/businesses/{firstId}/preview?cycle=Monthly"))
            .StatusCode);
        var anniversaryStart = periodStart.AddDays(5);
        var anniversaryPreview = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/platform/billing/businesses/{firstId}/preview?cycle=Monthly&periodStartDate={anniversaryStart:yyyy-MM-dd}");
        Assert.Equal(anniversaryStart.AddMonths(1), DateOnly.Parse(
            anniversaryPreview.GetProperty("periodEndDate").GetString()!));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync(
                $"/api/platform/billing/businesses/{firstId}/preview?cycle=Monthly&periodStartDate=1900-01-01"))
            .StatusCode);

        // Internal billing drafts use the immutable published price, never mark a payment.
        var draftListBefore = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/billing/drafts");
        Assert.Equal(0, draftListBefore.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.GetAsync(
                $"/api/platform/billing/businesses/{firstId}/preview?cycle=Monthly&periodStartDate={periodStart:yyyy-MM-dd}"))
            .StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync($"/api/platform/billing/businesses/{firstId}/preview?cycle=Weekly&periodStartDate={periodStart:yyyy-MM-dd}"))
            .StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.GetAsync($"/api/platform/billing/businesses/999999/preview?cycle=Monthly&periodStartDate={periodStart:yyyy-MM-dd}"))
            .StatusCode);
        var preview = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/platform/billing/businesses/{firstId}/preview?cycle=Monthly&periodStartDate={periodStart:yyyy-MM-dd}");
        Assert.Equal(periodStart, DateOnly.Parse(preview.GetProperty("periodStartDate").GetString()!));
        Assert.Equal(periodEnd, DateOnly.Parse(preview.GetProperty("periodEndDate").GetString()!));
        Assert.Equal("Alpha Retail", preview.GetProperty("businessName").GetString());
        Assert.Equal(1099m, preview.GetProperty("amount").GetDecimal());
        Assert.Equal("INR", preview.GetProperty("currencyCode").GetString());
        Assert.Equal(2, preview.GetProperty("version").GetInt32());
        var planVersionId = preview.GetProperty("publishedPlanVersionId").GetInt64();

        var billingRequest = new
        {
            businessId = firstId,
            expectedPlanVersionId = planVersionId,
            billingCycle = "Monthly",
            periodStartDate = periodStart,
            requestKey = "billing-first-request-20261118",
            reason = "Internal price record for a trial business"
        };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(outsider, "/api/platform/billing/drafts", billingRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, "/api/platform/billing/drafts", new
            {
                businessId = firstId, expectedPlanVersionId = planVersionId,
                billingCycle = "Monthly", periodStartDate = periodStart,
                requestKey = "bad", reason = "Too short"
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/billing/drafts", new
            {
                businessId = firstId, expectedPlanVersionId = publishedId,
                billingCycle = "Monthly", periodStartDate = periodStart,
                requestKey = "billing-old-plan-version-20261118",
                reason = "Old plan version must not be used for new drafts"
            })).StatusCode);

        var billingCreated = await Post(admin, "/api/platform/billing/drafts", billingRequest);
        Assert.Equal(HttpStatusCode.Created, billingCreated.StatusCode);
        var billingResult = await billingCreated.Content.ReadFromJsonAsync<JsonElement>();
        var billingId = billingResult.GetProperty("id").GetInt64();
        Assert.True(billingId > 0);
        Assert.False(billingResult.GetProperty("alreadyExists").GetBoolean());
        Assert.Equal(1099m, billingResult.GetProperty("amount").GetDecimal());
        Assert.Equal(periodStart, DateOnly.Parse(billingResult.GetProperty("periodStartDate").GetString()!));
        Assert.Equal(periodEnd, DateOnly.Parse(billingResult.GetProperty("periodEndDate").GetString()!));

        var billingAgain = await Post(admin, "/api/platform/billing/drafts", billingRequest);
        Assert.Equal(HttpStatusCode.OK, billingAgain.StatusCode);
        var existingBilling = await billingAgain.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(billingId, existingBilling.GetProperty("id").GetInt64());
        Assert.True(existingBilling.GetProperty("alreadyExists").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/billing/drafts", new
            {
                businessId = firstId, expectedPlanVersionId = planVersionId,
                billingCycle = "Yearly", periodStartDate = periodStart,
                requestKey = billingRequest.requestKey,
                reason = billingRequest.reason
            })).StatusCode);

        // Different keys and cycles cannot create overlapping charges.
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/billing/drafts", new
            {
                businessId = firstId, expectedPlanVersionId = planVersionId,
                billingCycle = "Quarterly", periodStartDate = periodStart,
                requestKey = "billing-overlap-quarter-20261118",
                reason = "Overlapping billing period should be rejected"
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/billing/drafts", new
            {
                businessId = firstId, expectedPlanVersionId = planVersionId,
                billingCycle = "Monthly", periodStartDate = periodStart,
                requestKey = "billing-duplicate-month-20261118",
                reason = "Second charge for same period should fail"
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.GetAsync(
                $"/api/platform/billing/businesses/{firstId}/preview?cycle=Monthly&periodStartDate={periodStart:yyyy-MM-dd}"))
            .StatusCode);
        var nextPeriodPreview = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/platform/billing/businesses/{firstId}/preview?cycle=Monthly&periodStartDate={periodEnd:yyyy-MM-dd}");
        Assert.Equal(periodEnd,
            DateOnly.Parse(nextPeriodPreview.GetProperty("periodStartDate").GetString()!));

        var billingHistory = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/billing/drafts?page=1&pageSize=10");
        Assert.Equal(1, billingHistory.GetProperty("total").GetInt32());
        Assert.Single(billingHistory.GetProperty("items").EnumerateArray());
        Assert.Equal(1099m, billingHistory.GetProperty("items")[0]
            .GetProperty("amount").GetDecimal());
        Assert.Equal(periodStart, DateOnly.Parse(billingHistory.GetProperty("items")[0]
            .GetProperty("periodStartDate").GetString()!));
        Assert.Equal("Draft", billingHistory.GetProperty("items")[0]
            .GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, billingHistory.GetProperty("items")[0]
            .GetProperty("paymentRequestId").ValueKind);
        Assert.Equal(JsonValueKind.Null, billingHistory.GetProperty("items")[0]
            .GetProperty("paymentStatus").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync("/api/platform/billing/drafts?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.GetAsync("/api/platform/billing/drafts/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await admin.GetAsync($"/api/platform/billing/drafts/{billingId}")).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.SubscriptionBillingDrafts.CountAsync());
            Assert.Equal("Trial", (await db.BusinessSubscriptions
                .SingleAsync(x => x.BusinessId == firstId)).Status);
            var billingDraft = await db.SubscriptionBillingDrafts.SingleAsync();
            Assert.Equal(1099m, billingDraft.Amount);
            Assert.Equal(periodStart, billingDraft.PeriodStartDate);
            Assert.Equal(periodEnd, billingDraft.PeriodEndDate);
        }

        // Suspending a subscription blocks operations, replay is rejected and reactivation
        // restores its prior state without extending its original trial.
        var statusRequest = new
        {
            action = "Suspend", expectedStatus = "Trial",
            reason = "Customer requested temporary platform access suspension"
        };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(outsider, $"/api/platform/businesses/{firstId}/subscription-status",
                statusRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, $"/api/platform/businesses/{firstId}/subscription-status", new
            {
                action = "Suspend", expectedStatus = "Trial", reason = "short"
            })).StatusCode);
        var suspended = await Post(admin,
            $"/api/platform/businesses/{firstId}/subscription-status", statusRequest);
        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);
        Assert.Equal("Suspended",
            (await suspended.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, $"/api/platform/businesses/{firstId}/subscription-status",
                statusRequest)).StatusCode);

        var blocked = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{firstId}/dashboard");
        Assert.False(blocked.GetProperty("canOperate").GetBoolean());
        Assert.Equal("Suspended", blocked.GetProperty("accessStatus").GetString());

        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(owner, $"/api/businesses/{firstId}/staff", new
            {
                email = "directory-outsider@example.test", roleCode = "Cashier"
            })).StatusCode);
        var staffCsrf = await owner.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var staffDelete = new HttpRequestMessage(HttpMethod.Delete,
            $"/api/businesses/{firstId}/staff/{platformOwnerId}");
        staffDelete.Headers.Add("X-CSRF-TOKEN", staffCsrf.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.SendAsync(staffDelete)).StatusCode);

        var reactivated = await Post(admin,
            $"/api/platform/businesses/{firstId}/subscription-status", new
            {
                action = "Reactivate", expectedStatus = "Suspended",
                reason = "Customer confirmed they are ready to resume their trial"
            });
        Assert.Equal(HttpStatusCode.OK, reactivated.StatusCode);
        Assert.Equal("Trial",
            (await reactivated.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("status").GetString());
        var resumed = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{firstId}/dashboard");
        Assert.True(resumed.GetProperty("canOperate").GetBoolean());
        Assert.Equal(extendedEnd,
            resumed.GetProperty("subscription").GetProperty("trialEndsAtUtc").GetDateTime());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, $"/api/platform/businesses/{firstId}/subscription-status", new
            {
                action = "Reactivate", expectedStatus = "Suspended",
                reason = "Replay attempt must not reactivate twice"
            })).StatusCode);

        var lastAudit = await admin.GetFromJsonAsync<JsonElement>("/api/platform/audit");
        Assert.Equal("Subscription.Reactivated", lastAudit.GetProperty("items")[0]
            .GetProperty("action").GetString());
        Assert.Equal("Suspended", lastAudit.GetProperty("items")[0]
            .GetProperty("previousValue").GetString());
        Assert.Equal("Trial", lastAudit.GetProperty("items")[0]
            .GetProperty("newValue").GetString());
        Assert.Equal("Subscription.Suspended", lastAudit.GetProperty("items")[1]
            .GetProperty("action").GetString());
        Assert.Equal("Billing.DraftCreated", lastAudit.GetProperty("items")[2]
            .GetProperty("action").GetString());
        Assert.Equal(billingId, lastAudit.GetProperty("items")[2]
            .GetProperty("targetId").GetInt64());
        Assert.Equal("Plan.Published", lastAudit.GetProperty("items")[3]
            .GetProperty("action").GetString());
        Assert.Equal("Plan.DraftSaved", lastAudit.GetProperty("items")[4]
            .GetProperty("action").GetString());

        // Payment preparation snapshots the draft without capturing money.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/platform/billing/payment-requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.GetAsync("/api/platform/billing/payment-requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(outsider, $"/api/platform/billing/drafts/{billingId}/payment-requests",
                new { requestKey = "outsider-payment-request-001", reason = "Not authorized" }))
            .StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, $"/api/platform/billing/drafts/{billingId}/payment-requests",
                new { requestKey = "bad", reason = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Post(admin, "/api/platform/billing/drafts/999999/payment-requests",
                new { requestKey = "payment-notfound-draft-001", reason = "Missing billing draft" }))
            .StatusCode);
        var preparePayment = new
        {
            requestKey = "prepare-billing-payment-20261118",
            reason = "Prepare payment request without collecting money"
        };
        var paymentPrepared = await Post(admin,
            $"/api/platform/billing/drafts/{billingId}/payment-requests", preparePayment);
        Assert.Equal(HttpStatusCode.Created, paymentPrepared.StatusCode);
        var paymentJson = await paymentPrepared.Content.ReadFromJsonAsync<JsonElement>();
        var paymentRequestId = paymentJson.GetProperty("id").GetInt64();
        Assert.True(paymentRequestId > 0);
        Assert.Equal("AwaitingGateway", paymentJson.GetProperty("status").GetString());
        Assert.Equal(1099m, paymentJson.GetProperty("amount").GetDecimal());
        Assert.Equal("INR", paymentJson.GetProperty("currencyCode").GetString());
        var preparedHistory = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/billing/drafts?page=1&pageSize=1");
        Assert.Equal(paymentRequestId, preparedHistory.GetProperty("items")[0]
            .GetProperty("paymentRequestId").GetInt64());
        Assert.Equal("AwaitingGateway", preparedHistory.GetProperty("items")[0]
            .GetProperty("paymentStatus").GetString());
        var preparedDetail = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/platform/billing/drafts/{billingId}");
        Assert.Equal(paymentRequestId, preparedDetail.GetProperty("paymentRequestId").GetInt64());
        Assert.Equal("AwaitingGateway", preparedDetail.GetProperty("paymentStatus").GetString());

        var replay = await Post(admin,
            $"/api/platform/billing/drafts/{billingId}/payment-requests", preparePayment);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var replayResult = await replay.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(replayResult.GetProperty("alreadyExists").GetBoolean());
        Assert.Equal(paymentRequestId, replayResult.GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, $"/api/platform/billing/drafts/{billingId}/payment-requests",
                new
                {
                    requestKey = "another-payment-request-20261118",
                    reason = "Duplicate payment request must be rejected"
                })).StatusCode);
        var paymentHistory = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/billing/payment-requests");
        Assert.Equal(1, paymentHistory.GetProperty("total").GetInt32());
        Assert.Equal(paymentRequestId,
            paymentHistory.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync("/api/platform/billing/payment-requests?pageSize=51")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.GetAsync("/api/platform/billing/payment-requests/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await admin.GetAsync($"/api/platform/billing/payment-requests/{paymentRequestId}"))
            .StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Single(await db.SubscriptionPaymentRequests.ToListAsync());
            Assert.Equal("Trial", (await db.BusinessSubscriptions
                .SingleAsync(x => x.BusinessId == firstId)).Status);
            Assert.Equal("Billing.PaymentPrepared", (await db.PlatformAuditEvents
                .OrderByDescending(x => x.Id).FirstAsync()).Action);
        }

        // The tenant Owner checks out a prepared request, never another tenant.
        Assert.Equal(HttpStatusCode.NotFound,
            (await outsider.GetAsync($"/api/businesses/{firstId}/billing/checkout")).StatusCode);
        var checkoutSummary = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{firstId}/billing/checkout");
        Assert.True(checkoutSummary.GetProperty("enabled").GetBoolean());
        Assert.True(checkoutSummary.GetProperty("available").GetBoolean());
        Assert.Equal(paymentRequestId,
            checkoutSummary.GetProperty("paymentRequestId").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound,
            (await Post(outsider, $"/api/businesses/{firstId}/billing/checkout",
                new { paymentRequestId })).StatusCode);
        var checkout = await Post(owner, $"/api/businesses/{firstId}/billing/checkout",
            new { paymentRequestId });
        Assert.Equal(HttpStatusCode.OK, checkout.StatusCode);
        var checkoutData = await checkout.Content.ReadFromJsonAsync<JsonElement>();
        var orderId = checkoutData.GetProperty("orderId").GetString()!;
        Assert.Equal(109900L, checkoutData.GetProperty("amount").GetInt64());
        Assert.Equal(1, gateway.OrderCalls);
        var retryOrder = await Post(owner, $"/api/businesses/{firstId}/billing/checkout",
            new { paymentRequestId });
        Assert.Equal(HttpStatusCode.OK, retryOrder.StatusCode);
        Assert.Equal(orderId, (await retryOrder.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("orderId").GetString());
        Assert.Equal(1, gateway.OrderCalls);

        // A timeout may leave the external order created but its local mapping uncertain.
        // Recovery must verify Razorpay receipt/amount before binding the existing order.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payment = await db.SubscriptionPaymentRequests.SingleAsync(x => x.Id == paymentRequestId);
            payment.Status = "OrderUncertain";
            payment.ProviderOrderId = null;
            await db.SaveChangesAsync();
        }
        var pending = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/billing/reconciliation");
        Assert.Equal(0, pending.GetProperty("total").GetInt32());
        Assert.Single(pending.GetProperty("unresolvedOrders").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.GetAsync("/api/platform/billing/reconciliation")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(outsider,
                $"/api/platform/billing/payment-requests/{paymentRequestId}/reconcile-order",
                new { orderId, reason = "Unauthorised attempted gateway mapping" })).StatusCode);
        gateway.OrderReceiptOverride = "bs_invalid";
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin,
                $"/api/platform/billing/payment-requests/{paymentRequestId}/reconcile-order",
                new { orderId, reason = "The provider receipt must match this request" })).StatusCode);
        gateway.OrderReceiptOverride = null;
        var recovered = await Post(admin,
            $"/api/platform/billing/payment-requests/{paymentRequestId}/reconcile-order",
            new { orderId, reason = "Verified external order after an uncertain response" });
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        Assert.False((await recovered.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("alreadyReconciled").GetBoolean());
        var recoveredAgain = await Post(admin,
            $"/api/platform/billing/payment-requests/{paymentRequestId}/reconcile-order",
            new { orderId, reason = "Verified external order after an uncertain response" });
        Assert.Equal(HttpStatusCode.OK, recoveredAgain.StatusCode);
        Assert.True((await recoveredAgain.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("alreadyReconciled").GetBoolean());
        Assert.Equal(1, gateway.OrderCalls);

        const string providerPaymentId = "pay_test_capture_0123";
        var webhookBody = JsonSerializer.Serialize(new
        {
            @event = "payment.captured",
            payload = new
            {
                payment = new
                {
                    entity = new
                    {
                        id = providerPaymentId, order_id = orderId,
                        amount = 109900, currency = "INR", status = "captured"
                    }
                }
            }
        });

        async Task<HttpResponseMessage> Webhook(string eventId, string body, bool correctSignature = true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                "/api/payments/razorpay/webhook")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            var bytes = HMACSHA256.HashData(Encoding.UTF8.GetBytes(webhookSecret),
                Encoding.UTF8.GetBytes(body));
            request.Headers.Add("X-Razorpay-Event-Id", eventId);
            request.Headers.Add("X-Razorpay-Signature", correctSignature
                ? Convert.ToHexStringLower(bytes) : new string('0', 64));
            return await anonymous.SendAsync(request);
        }

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Webhook("evt_invalid_signature_1", webhookBody, false)).StatusCode);
        gateway.FetchAmountOverride = 1L;
        Assert.Equal(HttpStatusCode.Conflict,
            (await Webhook("evt_wrong_amount_001", webhookBody)).StatusCode);
        gateway.FetchAmountOverride = null;

        // A signed authorization notification never activates a subscription.
        var authorizedBody = webhookBody.Replace("payment.captured", "payment.authorized");
        var authorized = await Webhook("evt_authorized_only_001", authorizedBody);
        Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
        Assert.True((await authorized.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("ignored").GetBoolean());

        // Captured money while suspended must not override the administrator's suspension.
        var suspension = await Post(admin,
            $"/api/platform/businesses/{firstId}/subscription-status", new
            {
                action = "Suspend", expectedStatus = "Trial",
                reason = "Payment is under review while access stays suspended"
            });
        Assert.Equal(HttpStatusCode.OK, suspension.StatusCode);

        var captured = await Webhook("evt_capture_valid_001", webhookBody);
        Assert.Equal(HttpStatusCode.OK, captured.StatusCode);
        Assert.True((await captured.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("activated").GetBoolean());
        var duplicate = await Webhook("evt_capture_valid_001", webhookBody);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.True((await duplicate.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("alreadyProcessed").GetBoolean());
        Assert.Equal(HttpStatusCode.OK,
            (await Webhook("evt_capture_second_event_001", webhookBody)).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.SubscriptionPayments.CountAsync());
            Assert.Equal(2, await db.RazorpayWebhookEvents.CountAsync());
            var verified = await db.SubscriptionPayments.SingleAsync();
            Assert.Equal(providerPaymentId, verified.ProviderPaymentId);
            Assert.Equal("HeldSuspended", verified.ActivationStatus);
            var sub = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == firstId);
            Assert.Equal("Suspended", sub.Status);
            Assert.Equal("Active", sub.StatusBeforeSuspension);
            Assert.Equal(planVersionId, sub.PaidPlanVersionId);
            Assert.True(sub.PaidStartsAtUtc < DateTime.UtcNow);
            Assert.True(sub.PaidEndsAtUtc > DateTime.UtcNow);
        }
        var replayAfterCapture = await Post(admin,
            $"/api/platform/billing/payment-requests/{paymentRequestId}/reconcile-order",
            new { orderId, reason = "Recover lost reconciliation response after capture" });
        Assert.Equal(HttpStatusCode.OK, replayAfterCapture.StatusCode);
        var reconciledCapture = await replayAfterCapture.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(reconciledCapture.GetProperty("alreadyReconciled").GetBoolean());
        Assert.Equal("Captured", reconciledCapture.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin,
            $"/api/platform/billing/payment-requests/{paymentRequestId}/reconcile-order",
            new { orderId = "order_wrong_mapping_001", reason = "Reject changing a captured order mapping" })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.PlatformAuditEvents.CountAsync(x =>
                x.Action == "Billing.OrderReconciled" && x.TargetId == paymentRequestId));
            Assert.Equal(1, await db.SubscriptionPayments.CountAsync());
        }
        var paidHistory = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/billing/drafts");
        Assert.Equal("Captured", paidHistory.GetProperty("items")[0]
            .GetProperty("paymentStatus").GetString());
        Assert.Equal(paymentRequestId, paidHistory.GetProperty("items")[0]
            .GetProperty("paymentRequestId").GetInt64());
        var heldDashboard = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{firstId}/dashboard");
        var heldDetails = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/platform/businesses/{firstId}");
        Assert.Equal(planVersionId, heldDetails.GetProperty("paidPlanVersionId").GetInt64());
        Assert.Equal(preview.GetProperty("version").GetInt32(), heldDetails.GetProperty("paidPlanVersion").GetInt32());
        var paidStart = heldDetails.GetProperty("paidStartsAtUtc").GetDateTime();
        var paidEnd = heldDetails.GetProperty("paidEndsAtUtc").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, paidStart.Kind);
        Assert.Equal(DateTimeKind.Utc, paidEnd.Kind);
        Assert.True(paidEnd > paidStart);
        Assert.Equal("Suspended", heldDashboard.GetProperty("accessStatus").GetString());
        Assert.False(heldDashboard.GetProperty("canOperate").GetBoolean());
        var resumePaid = await Post(admin,
            $"/api/platform/businesses/{firstId}/subscription-status", new
            {
                action = "Reactivate", expectedStatus = "Suspended",
                reason = "Confirmed payment and approved access restoration"
            });
        Assert.Equal(HttpStatusCode.OK, resumePaid.StatusCode);
        var paidOverview = await admin.GetFromJsonAsync<JsonElement>("/api/platform/overview");
        Assert.Equal(1, paidOverview.GetProperty("activeSubscriptions").GetInt32());
        var dashboardPaidDirectory = await admin.GetFromJsonAsync<JsonElement>("/api/platform/businesses?status=Active");
        Assert.Equal(1, dashboardPaidDirectory.GetProperty("total").GetInt32());
        Assert.Equal(firstId, dashboardPaidDirectory.GetProperty("items")[0].GetProperty("id").GetInt64());

        var paidDashboard = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{firstId}/dashboard");
        Assert.Equal("Active", paidDashboard.GetProperty("accessStatus").GetString());
        Assert.True(paidDashboard.GetProperty("canOperate").GetBoolean());

        // Refunds are observed, verified and deduplicated. This API never issues refunds.
        const string providerRefundId = "rfnd_test_partial_001";
        var refundBody = JsonSerializer.Serialize(new
        {
            @event = "refund.processed",
            payload = new
            {
                refund = new
                {
                    entity = new
                    {
                        id = providerRefundId, payment_id = providerPaymentId,
                        amount = 50000, currency = "INR", status = "processed"
                    }
                }
            }
        });
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Webhook("evt_refund_unsigned_001", refundBody, false)).StatusCode);
        gateway.RefundAmountOverride = 20000;
        Assert.Equal(HttpStatusCode.Conflict,
            (await Webhook("evt_refund_wrong_amount_001", refundBody)).StatusCode);
        gateway.RefundAmountOverride = null;
        var refund = await Webhook("evt_refund_processed_001", refundBody);
        Assert.Equal(HttpStatusCode.OK, refund.StatusCode);
        Assert.True((await refund.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("refundRecorded").GetBoolean());
        var refundReplay = await Webhook("evt_refund_processed_001", refundBody);
        Assert.Equal(HttpStatusCode.OK, refundReplay.StatusCode);
        Assert.True((await refundReplay.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("alreadyProcessed").GetBoolean());
        var refundOtherEvent = await Webhook("evt_refund_duplicate_002", refundBody);
        Assert.Equal(HttpStatusCode.OK, refundOtherEvent.StatusCode);
        Assert.True((await refundOtherEvent.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("alreadyRecorded").GetBoolean());

        // A second provider-confirmed refund cannot exceed the remaining payment.
        var excessRefundBody = refundBody.Replace("rfnd_test_partial_001", "rfnd_test_excess_002")
            .Replace("50000", "70000");
        gateway.RefundAmountOverride = 70000;
        Assert.Equal(HttpStatusCode.Conflict,
            (await Webhook("evt_refund_excess_003", excessRefundBody)).StatusCode);
        gateway.RefundAmountOverride = null;
        var failedRefundBody = refundBody.Replace("refund.processed", "refund.failed");
        Assert.Equal(HttpStatusCode.OK,
            (await Webhook("evt_refund_failed_004", failedRefundBody)).StatusCode);
        var stillActive = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{firstId}/dashboard");
        Assert.Equal("Active", stillActive.GetProperty("accessStatus").GetString());
        // Refunds are flagged for manual business-policy review, not silently revoked.

        var reconciliation = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/billing/reconciliation");
        Assert.Equal(1, reconciliation.GetProperty("total").GetInt32());
        var row = reconciliation.GetProperty("items")[0];
        Assert.Equal(1099m, row.GetProperty("amount").GetDecimal());
        Assert.Equal(500m, row.GetProperty("refundedAmount").GetDecimal());
        Assert.Equal(599m, row.GetProperty("netAmount").GetDecimal());
        Assert.Equal("RefundReview", row.GetProperty("activationStatus").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync("/api/platform/billing/reconciliation?pageSize=51")).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.SubscriptionRefunds.CountAsync());
            Assert.Equal(4, await db.RazorpayWebhookEvents.CountAsync());
            Assert.True((await db.SubscriptionRefunds.SingleAsync()).Id > 0);
        }

        // GST document drafts must be based on a verified captured payment/refund.
        var taxProfile = new
        {
            expectedRevision = 0,
            issuerName = "Test Platform Software",
            issuerAddress = "Registered test address, Lucknow, Uttar Pradesh, India",
            issuerGstin = "09ABCDE1234F1Z5",
            issuerStateCode = "09",
            recipientName = "Test Retail Business",
            recipientAddress = "Buyer test address, Kanpur, Uttar Pradesh, India",
            recipientGstin = (string?)null,
            recipientStateCode = "09",
            serviceCode = "998314",
            serviceDescription = "Software subscription service",
            invoiceSeries = "BSA",
            gstRate = 18m,
            pricesIncludeTax = true,
            reason = "Reviewing the billing tax profile for integration tests"
        };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(outsider,
                "/api/platform/billing/tax-profiles/" + firstId, taxProfile)).StatusCode);
        var savedTax = await Post(admin,
            "/api/platform/billing/tax-profiles/" + firstId, taxProfile);
        Assert.Equal(HttpStatusCode.OK, savedTax.StatusCode);
        Assert.Equal(1, (await savedTax.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("revision").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/billing/tax-profiles/" + firstId,
                taxProfile)).StatusCode);

        var createInvoice = new
        {
            id = (long)0,
            reason = "Verified captured payment invoice draft for review"
        };
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, "/api/platform/billing/invoice-drafts", createInvoice)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var capturedPayment = await db.SubscriptionPayments.SingleAsync();
            createInvoice = new
            {
                id = capturedPayment.Id,
                reason = "Verified captured payment invoice draft for review"
            };
        }
        var createdInvoice = await Post(admin, "/api/platform/billing/invoice-drafts", createInvoice);
        Assert.Equal(HttpStatusCode.Created, createdInvoice.StatusCode);
        var invoiceId = (await createdInvoice.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        var invoice = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/billing/document-drafts/" + invoiceId);
        Assert.Equal("Invoice", invoice.GetProperty("documentType").GetString());
        Assert.Equal("Draft", invoice.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, invoice.GetProperty("documentNumber").ValueKind);
        Assert.Equal(1099m, invoice.GetProperty("grossAmount").GetDecimal());
        Assert.Equal(1099m, invoice.GetProperty("taxableAmount").GetDecimal() +
            invoice.GetProperty("cgstAmount").GetDecimal() +
            invoice.GetProperty("sgstAmount").GetDecimal() +
            invoice.GetProperty("igstAmount").GetDecimal());
        var invoiceAgain = await Post(admin, "/api/platform/billing/invoice-drafts", createInvoice);
        Assert.Equal(HttpStatusCode.OK, invoiceAgain.StatusCode);
        Assert.Equal(invoiceId, (await invoiceAgain.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64());

        long verifiedRefundId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            verifiedRefundId = (await db.SubscriptionRefunds.SingleAsync()).Id;
        }
        var creditInput = new
        {
            id = verifiedRefundId,
            reason = "Processed partial refund pending credit note review"
        };
        var createdCredit = await Post(admin, "/api/platform/billing/credit-note-drafts", creditInput);
        Assert.Equal(HttpStatusCode.Created, createdCredit.StatusCode);
        var creditId = (await createdCredit.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        var credit = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/billing/document-drafts/" + creditId);
        Assert.Equal("CreditNote", credit.GetProperty("documentType").GetString());
        Assert.Equal("Draft", credit.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, credit.GetProperty("documentNumber").ValueKind);
        Assert.Equal(500m, credit.GetProperty("grossAmount").GetDecimal());
        Assert.Equal(invoiceId, credit.GetProperty("originalDocumentId").GetInt64());
        var creditAgain = await Post(admin, "/api/platform/billing/credit-note-drafts", creditInput);
        Assert.Equal(HttpStatusCode.OK, creditAgain.StatusCode);
        Assert.Equal(creditId, (await creditAgain.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.GetAsync("/api/platform/billing/document-drafts/" + invoiceId))
            .StatusCode);

        // A cached Active status must not outlive its paid period.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sub = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == firstId);
            sub.PaidStartsAtUtc = DateTime.UtcNow.AddDays(-10);
            sub.PaidEndsAtUtc = DateTime.UtcNow.AddDays(3);
            await db.SaveChangesAsync();
        }
        var renewalOverview = await admin.GetFromJsonAsync<JsonElement>("/api/platform/overview");
        Assert.Equal(1, renewalOverview.GetProperty("expiringPaidCount").GetInt32());
        Assert.Equal(0, renewalOverview.GetProperty("expiredPaidCount").GetInt32());
        var renewalRow = renewalOverview.GetProperty("expiringPaid")[0];
        Assert.Equal(firstId, renewalRow.GetProperty("businessId").GetInt64());
        Assert.Equal(DateTimeKind.Utc, renewalRow.GetProperty("endsAtUtc").GetDateTime().Kind);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sub = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == firstId);
            sub.PaidEndsAtUtc = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        var expiredPaid = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{firstId}/dashboard");
        Assert.Equal("Inactive", expiredPaid.GetProperty("accessStatus").GetString());
        var expiredPlatformDetails = await admin.GetFromJsonAsync<JsonElement>(
            $"/api/platform/businesses/{firstId}");
        Assert.Equal("Active", expiredPlatformDetails.GetProperty("subscriptionStatus").GetString());
        Assert.Equal("Inactive", expiredPlatformDetails.GetProperty("accessStatus").GetString());
        var expiredCustomer = await admin.GetFromJsonAsync<JsonElement>($"/api/platform/customers/{customerId}");
        Assert.Equal("Inactive", expiredCustomer.GetProperty("businesses")[0].GetProperty("accessStatus").GetString());
        var expiredOverview = await admin.GetFromJsonAsync<JsonElement>("/api/platform/overview");
        Assert.Equal(0, expiredOverview.GetProperty("activeSubscriptions").GetInt32());
        Assert.Equal(1, expiredOverview.GetProperty("expiredPaidCount").GetInt32());
        Assert.Equal(0, expiredOverview.GetProperty("expiringPaidCount").GetInt32());
        var activeDirectory = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/businesses?search=Alpha&status=Active");
        Assert.Equal(0, activeDirectory.GetProperty("total").GetInt32());
        var inactiveDirectory = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/businesses?search=Alpha&status=Inactive&pageSize=1");
        Assert.Equal(1, inactiveDirectory.GetProperty("total").GetInt32());
        Assert.Equal("Inactive", inactiveDirectory.GetProperty("items")[0].GetProperty("directoryStatus").GetString());
        Assert.False(expiredPaid.GetProperty("canOperate").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(owner, $"/api/businesses/{firstId}/staff",
                new { email = "directory-outsider@example.test", roleCode = "Cashier" }))
            .StatusCode);

        // A verified late payment for a contiguous but fully expired period must
        // be recorded for review without extending paid validity.
        var lateStart = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(-3);
        var lateEnd = lateStart.AddMonths(1);
        DateTime latePreviousEnd;
        string lateOrderId;
        long lateRequestId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var business = await db.Businesses.SingleAsync(x => x.Id == firstId);
            var zone = TimeZoneInfo.FindSystemTimeZoneById(business.TimeZoneId);
            latePreviousEnd = TimeZoneInfo.ConvertTimeToUtc(lateStart.ToDateTime(TimeOnly.MinValue), zone);
            var sub = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == firstId);
            sub.PaidStartsAtUtc = latePreviousEnd.AddMonths(-1);
            sub.PaidEndsAtUtc = latePreviousEnd;
            var lateDraft = new SubscriptionBillingDraft
            {
                BusinessId = firstId, PublishedPlanVersionId = planVersionId,
                PlanCode = sub.PlanCode, BillingCycle = "Monthly", CurrencyCode = "INR",
                Amount = 1099m, RequestKey = "late-renewal-fixture-draft",
                PeriodStartDate = lateStart, PeriodEndDate = lateEnd, CreatedByUserId = platformOwnerId
            };
            db.SubscriptionBillingDrafts.Add(lateDraft);
            await db.SaveChangesAsync();
            var lateRequest = new SubscriptionPaymentRequest
            {
                BusinessId = firstId, BillingDraftId = lateDraft.Id, CurrencyCode = "INR",
                Amount = 1099m, RequestKey = "late-renewal-fixture-payment",
                CreatedByUserId = platformOwnerId, Status = "OrderCreated"
            };
            db.SubscriptionPaymentRequests.Add(lateRequest);
            await db.SaveChangesAsync();
            lateRequestId = lateRequest.Id;
            lateOrderId = (await gateway.CreateOrder(lateRequestId, 109900, CancellationToken.None)).Id;
            lateRequest.ProviderOrderId = lateOrderId;
            lateRequest.OrderCreatedAtUtc = DateTime.UtcNow.AddMonths(-2);
            await db.SaveChangesAsync();
        }
        var lateBody = webhookBody.Replace(orderId, lateOrderId)
            .Replace(providerPaymentId, "pay_test_expired_renewal_01");
        var lateCapture = await Webhook("evt_expired_renewal_001", lateBody);
        Assert.Equal(HttpStatusCode.OK, lateCapture.StatusCode);
        Assert.False((await lateCapture.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("activated").GetBoolean());
        Assert.Equal(HttpStatusCode.OK,
            (await Webhook("evt_expired_renewal_001", lateBody)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sub = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == firstId);
            Assert.Equal(latePreviousEnd, sub.PaidEndsAtUtc);
            Assert.Equal(planVersionId, sub.PaidPlanVersionId);
            Assert.Equal("CapturedReview", (await db.SubscriptionPaymentRequests
                .SingleAsync(x => x.Id == lateRequestId)).Status);
            Assert.Equal("NeedsReview", (await db.SubscriptionPayments
                .SingleAsync(x => x.PaymentRequestId == lateRequestId)).ActivationStatus);
        }
        Assert.False((await owner.GetFromJsonAsync<JsonElement>(
            $"/api/businesses/{firstId}/dashboard")).GetProperty("canOperate").GetBoolean());

        // An active paid subscription must never accept a trial extension.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var secondTrial = await db.BusinessSubscriptions
                .SingleAsync(x => x.BusinessId != firstId);
            secondTrial.Status = "Active";
            await db.SaveChangesAsync();
        }
        long activeBusinessId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            activeBusinessId = await db.BusinessSubscriptions
                .Where(x => x.BusinessId != firstId).Select(x => x.BusinessId).SingleAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, $"/api/platform/businesses/{activeBusinessId}/extend-trial",
                request)).StatusCode);

        // Cash collection uses the same request exclusivity and activation rules as online checkout.
        long cashRequestId;
        long blockedCashRequestId;
        DateTime cashExpiry;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var business = await db.Businesses.SingleAsync(x => x.Id == activeBusinessId);
            var zone = TimeZoneInfo.FindSystemTimeZoneById(business.TimeZoneId);
            var cashStart = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
            cashExpiry = TimeZoneInfo.ConvertTimeToUtc(cashStart.AddMonths(1).ToDateTime(TimeOnly.MinValue), zone);
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == activeBusinessId);
            subscription.Status = "Trial";
            subscription.PaidStartsAtUtc = null;
            subscription.PaidEndsAtUtc = null;
            subscription.PaidPlanVersionId = null;
            async Task<long> SeedCashRequest(DateOnly start, string key, bool online)
            {
                var draft = new SubscriptionBillingDraft
                {
                    BusinessId = activeBusinessId, PublishedPlanVersionId = planVersionId,
                    PlanCode = "STARTER", BillingCycle = "Monthly", CurrencyCode = business.CurrencyCode,
                    Amount = 1099m, RequestKey = key + "-draft", PeriodStartDate = start,
                    PeriodEndDate = start.AddMonths(1), CreatedByUserId = platformOwnerId
                };
                db.SubscriptionBillingDrafts.Add(draft);
                await db.SaveChangesAsync();
                var paymentRequest = new SubscriptionPaymentRequest
                {
                    BusinessId = activeBusinessId, BillingDraftId = draft.Id, CurrencyCode = business.CurrencyCode,
                    Amount = draft.Amount, RequestKey = key + "-payment", CreatedByUserId = platformOwnerId,
                    Status = online ? "OrderCreated" : "AwaitingGateway",
                    ProviderOrderId = online ? "order_cash_block_test" : null
                };
                db.SubscriptionPaymentRequests.Add(paymentRequest);
                await db.SaveChangesAsync();
                return paymentRequest.Id;
            }
            cashRequestId = await SeedCashRequest(cashStart, "cash-current-fixture", false);
            blockedCashRequestId = await SeedCashRequest(cashStart.AddMonths(1), "cash-online-fixture", true);
        }
        var cashPath = $"/api/platform/billing/payment-requests/{cashRequestId}/record-cash";
        var cashInput = new { amount = 1099m, receiptReference = "CASH-TEST-001",
            reason = "Full physical cash received for subscription" };
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(outsider, cashPath, cashInput)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, cashPath, new {
            amount = 100m, cashInput.receiptReference, cashInput.reason
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin,
            $"/api/platform/billing/payment-requests/{blockedCashRequestId}/record-cash", cashInput)).StatusCode);
        var cash = await Post(admin, cashPath, cashInput);
        Assert.True(cash.StatusCode == HttpStatusCode.OK, await cash.Content.ReadAsStringAsync());
        var cashResult = await cash.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("CashCaptured", cashResult.GetProperty("status").GetString());
        Assert.False(cashResult.GetProperty("alreadyExists").GetBoolean());
        var cashReplay = await Post(admin, cashPath, cashInput);
        Assert.Equal(HttpStatusCode.OK, cashReplay.StatusCode);
        Assert.True((await cashReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("alreadyExists").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, cashPath, new {
            cashInput.amount, receiptReference = "CASH-TEST-002", cashInput.reason
        })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payment = await db.SubscriptionPayments.SingleAsync(x => x.PaymentRequestId == cashRequestId);
            Assert.Equal("Cash", payment.PaymentMethod);
            Assert.Equal("CASH-TEST-001", payment.CashReceiptReference);
            Assert.Null(payment.ProviderOrderId);
            Assert.Null(payment.ProviderPaymentId);
            Assert.Equal("Activated", payment.ActivationStatus);
            var subscription = await db.BusinessSubscriptions.SingleAsync(x => x.BusinessId == activeBusinessId);
            Assert.Equal("Active", subscription.Status);
            Assert.Equal(cashExpiry, subscription.PaidEndsAtUtc);
            Assert.Equal(1, await db.PlatformAuditEvents.CountAsync(x =>
                x.Action == "Billing.CashRecorded" && x.TargetId == cashRequestId));
        }
        var cashLedger = await admin.GetFromJsonAsync<JsonElement>("/api/platform/billing/reconciliation");
        var cashRow = cashLedger.GetProperty("items").EnumerateArray().Single(x =>
            x.GetProperty("paymentRequestId").GetInt64() == cashRequestId);
        Assert.Equal("Cash", cashRow.GetProperty("paymentMethod").GetString());
        Assert.Equal("CASH-TEST-001", cashRow.GetProperty("cashReceiptReference").GetString());

        // Deactivation between password and MFA must reject the pending challenge.
        Assert.Equal(HttpStatusCode.NoContent,
            (await Post(admin, "/api/auth/logout", new { })).StatusCode);
        var pendingMfa = await Post(admin, "/api/auth/login", new
        {
            email = "directory-admin@example.test", password = "SecurePassword123!"
        });
        Assert.True((await pendingMfa.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("requiresTwoFactor").GetBoolean());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var account = await db.Users.SingleAsync(x => x.Email == "directory-admin@example.test");
            account.IsActive = false;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Post(admin, "/api/auth/mfa/verify", new
            {
                code = AuthenticatorCode(ownerMfa.secret)
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Post(admin, "/api/auth/mfa/verify", new
            {
                recoveryCode = ownerMfa.recoveryCodes[0]
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await admin.GetAsync("/api/platform/overview")).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var account = await db.Users.SingleAsync(x => x.Email == "directory-admin@example.test");
            account.IsActive = true;
            await db.SaveChangesAsync();
        }
        // Start a new password challenge; the rejected recovery code must remain unused.
        await Post(admin, "/api/auth/login", new
        {
            email = "directory-admin@example.test", password = "SecurePassword123!"
        });
        Assert.Equal(HttpStatusCode.NoContent,
            (await Post(admin, "/api/auth/mfa/verify", new
            {
                code = AuthenticatorCode(ownerMfa.secret)
            })).StatusCode);

        // A recovery code signs in once, but cannot be reused.
        Assert.Equal(HttpStatusCode.NoContent,
            (await Post(admin, "/api/auth/logout", new { })).StatusCode);
        var loginWithRecovery = await Post(admin, "/api/auth/login", new
        {
            email = "directory-admin@example.test", password = "SecurePassword123!"
        });
        Assert.True((await loginWithRecovery.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("requiresTwoFactor").GetBoolean());
        var verifiedRecovery = await Post(admin, "/api/auth/mfa/verify", new
        {
            recoveryCode = ownerMfa.recoveryCodes[0]
        });
        Assert.Equal(HttpStatusCode.NoContent, verifiedRecovery.StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await admin.GetAsync("/api/platform/overview")).StatusCode);

        // The real platform ticket has a fixed one-hour lifetime, and a copy
        // must no longer authenticate after logout.
        var cookie = verifiedRecovery.Headers.GetValues("Set-Cookie")
            .Single(x => x.StartsWith("BusinessSaas.Auth=", StringComparison.Ordinal))
            .Split(';')[0];
        var cookieOptions = factory.Services.GetRequiredService<
            Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
            .Get(Microsoft.AspNetCore.Identity.IdentityConstants.ApplicationScheme);
        var ticket = cookieOptions.TicketDataFormat.Unprotect(
            Uri.UnescapeDataString(cookie["BusinessSaas.Auth=".Length..]));
        Assert.NotNull(ticket);
        Assert.Equal(false, ticket!.Properties.AllowRefresh);
        Assert.Equal(TimeSpan.FromHours(1),
            ticket.Properties.ExpiresUtc!.Value - ticket.Properties.IssuedUtc!.Value);

        using var platformSessionReplay = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        platformSessionReplay.DefaultRequestHeaders.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.OK,
            (await platformSessionReplay.GetAsync("/api/platform/overview")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await Post(admin, "/api/auth/logout", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await platformSessionReplay.GetAsync("/api/platform/overview")).StatusCode);
        await Post(admin, "/api/auth/login", new
        {
            email = "directory-admin@example.test", password = "SecurePassword123!"
        });
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Post(admin, "/api/auth/mfa/verify", new
            {
                recoveryCode = ownerMfa.recoveryCodes[0]
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await admin.GetAsync("/api/platform/businesses")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await Post(admin, "/api/auth/mfa/verify", new
            {
                code = AuthenticatorCode(ownerMfa.secret)
            })).StatusCode);

        // Removing the configured owner revokes platform access without a new login.
        factory.Services.GetRequiredService<IConfiguration>()["Platform:OwnerUserId"] = "0";
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/businesses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/plans")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync("/api/platform/billing/payment-requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(admin, $"/api/platform/businesses/{firstId}/extend-trial", request))
            .StatusCode);
        Assert.False((await admin.GetFromJsonAsync<JsonElement>("/api/platform/access"))
            .GetProperty("isPlatformOwner").GetBoolean());
    }

    [Fact]
    public async Task All_five_plan_drafts_can_be_created_and_edited_by_platform_owner()
    {
        using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(database));
            });
        });
        using var admin = factory.CreateClient();
        await SignInProvisioningAdmin(factory.Services, admin, "all-plans-admin@example.test");
        foreach (var code in new[] { "STARTER", "GROWTH", "PROFESSIONAL", "BUSINESS", "ENTERPRISE" })
        {
            for (var revision = 0; revision < 2; revision++)
            {
                var draft = await Post(admin, $"/api/platform/plans/{code}/draft", new
                {
                    expectedRevision = revision, currencyCode = "INR", monthlyPrice = 123m + revision,
                    quarterlyPrice = 350m, yearlyPrice = 1200m,
                    maxLocations = 2, maxUsers = 5, maxProducts = 1000,
                    reason = "Verify editable existing subscription plan"
                });
                Assert.True(draft.StatusCode == HttpStatusCode.OK, await draft.Content.ReadAsStringAsync());
                Assert.Equal(revision + 1, (await draft.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("revision").GetInt32());
                var catalog = await admin.GetFromJsonAsync<JsonElement>("/api/platform/plans");
                var saved = catalog.GetProperty("items").EnumerateArray()
                    .Single(x => x.GetProperty("code").GetString() == code);
                Assert.Equal(123m + revision, saved.GetProperty("draft").GetProperty("monthlyPrice").GetDecimal());
                Assert.Equal(revision + 1, saved.GetProperty("draft").GetProperty("revision").GetInt32());
                Assert.False(saved.GetProperty("pricingConfigured").GetBoolean());
            }
        }
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(admin, "/api/platform/plans/ENTERPRISE/publish", new
            {
                expectedDraftRevision = 2, expectedPublishedVersion = 0,
                reason = "Custom publication must remain restricted"
            })).StatusCode);
    }

    [Fact]
    public async Task Platform_license_access_requires_configured_owner()
    {
        using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(database));
            });
        });

        using var owner = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await owner.GetAsync("/api/platform/license-access")).StatusCode);

        await RegisterAndLogin(owner, "license-admin@example.test");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync("/api/platform/license-access")).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userId = await db.Users.Where(x => x.Email == "license-admin@example.test")
                .Select(x => x.Id).SingleAsync();
            scope.ServiceProvider.GetRequiredService<IConfiguration>()["Platform:OwnerUserId"]
                = userId.ToString();
        }

        await EnableOwnerMfaAndSignIn(owner, "license-admin@example.test");
        var granted = await owner.GetFromJsonAsync<JsonElement>("/api/platform/license-access");
        Assert.True(granted.GetProperty("canManageLicenses").GetBoolean());

        factory.Services.GetRequiredService<IConfiguration>()["Platform:OwnerUserId"] = "0";
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync("/api/platform/license-access")).StatusCode);
    }

    [Theory]
    [InlineData("Production", false, false)]
    [InlineData("Staging", false, false)]
    [InlineData("RetailAcceptance", false, true)]
    [InlineData("Production", true, true)]
    [InlineData("Staging", true, true)]
    [InlineData("Unreleased", true, false)]
    public async Task Retail_acceptance_routes_are_explicit_and_registration_remains_disabled(string environment, bool release, bool pilot)
    {
        using var keys = new TemporaryProductionKeyRing();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            if (environment is "Production" or "Staging")
                keys.Configure(builder);
            builder.UseSetting("RetailRelease:Enabled", release ? "true" : "false");
            builder.UseSetting("RetailCashRegister:OpeningEnabled", "true");
            builder.UseSetting("RetailCashRegister:LinkingEnabled", "true");
            builder.UseSetting("RetailCashRegister:ClosingEnabled", "true");
            builder.UseSetting("RetailAcceptance:Enabled", "true");
            builder.UseSetting("Payments:AllowLive", "false");
            builder.UseSetting("Razorpay:Mode", "Test");
            builder.UseSetting("ConnectionStrings:Default",
                "Server=localhost;Database=BusinessSaasUnused;Trusted_Connection=True;Encrypt=False;Connect Timeout=1");
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>().Select(x => x.RoutePattern.RawText ?? "").ToArray();
        Assert.Equal(pilot, routes.Any(x => x.Contains("/cash-sales", StringComparison.Ordinal)));
        Assert.Equal(pilot, routes.Any(x => x.Contains("/credit-sales", StringComparison.Ordinal)));
        Assert.Equal(pilot, routes.Any(x => x.Contains("/cash-register", StringComparison.Ordinal)));
        Assert.Equal(pilot, routes.Any(x => x.Contains("/global-products", StringComparison.Ordinal)));
        Assert.Equal(pilot, routes.Any(x => x.Contains("/held-bills", StringComparison.Ordinal)));
        Assert.Equal(pilot, routes.Any(x => x.Contains("/global-masters", StringComparison.Ordinal)));
        Assert.Equal(pilot, routes.Any(x => x.Contains("/starter-templates", StringComparison.Ordinal)));
        if (environment is "Production" or "Staging")
            Assert.NotEmpty(Directory.EnumerateFiles(keys.KeyDirectory, "key-*.xml"));
        var options = await client.GetFromJsonAsync<JsonElement>("/api/auth/options");
        Assert.False(options.GetProperty("canRegister").GetBoolean());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/ready")).StatusCode);
    }

    [Theory]
    [InlineData("Production", "RetailCashRegister:OpeningEnabled", "OpeningEnabled")]
    [InlineData("Production", "RetailCashRegister:LinkingEnabled", "LinkingEnabled")]
    [InlineData("Staging", "RetailCashRegister:ClosingEnabled", "ClosingEnabled")]
    [InlineData("Production", "RetailCredit:CollectionsEnabled", "RetailCredit:CollectionsEnabled")]
    [InlineData("Staging", "RetailReturns:PostingEnabled", "RetailReturns:PostingEnabled")]
    public void Released_retail_host_rejects_inconsistent_financial_configuration(
        string environment, string disabledSetting, string expectedMessage)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("RetailRelease:Enabled", "true");
            foreach (var setting in new[] {
                "RetailCashRegister:OpeningEnabled", "RetailCashRegister:LinkingEnabled",
                "RetailCashRegister:ClosingEnabled", "RetailCredit:PostingEnabled",
                "RetailCredit:CollectionsEnabled", "RetailReturns:PostingEnabled",
                "RetailExchanges:PostingEnabled", "RetailCredit:ReturnsEnabled"
            })
                builder.UseSetting(setting, setting == disabledSetting ? "false" : "true");
            builder.UseSetting("ConnectionStrings:Default",
                "Server=localhost;Database=BusinessSaasUnused;Trusted_Connection=True;Encrypt=False;Connect Timeout=1");
        });

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient(
            new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") }));
        Assert.Contains(expectedMessage, error.Message);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Nondevelopment_http_host_rejects_missing_persistent_keys(string environment)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("RetailRelease:Enabled", "false");
            builder.UseSetting("DataProtection:KeyDirectory", "");
            builder.UseSetting("ConnectionStrings:Default",
                "Server=localhost;Database=BusinessSaasUnused;Trusted_Connection=True;Encrypt=False;Connect Timeout=1");
        });

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("DataProtection:KeyDirectory", error.Message);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Nondevelopment_http_host_rejects_unavailable_key_directory(string environment)
    {
        using var keys = new TemporaryProductionKeyRing();
        Directory.Delete(keys.KeyDirectory);
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("RetailRelease:Enabled", "false");
            builder.UseSetting("ConnectionStrings:Default",
                "Server=localhost;Database=BusinessSaasUnused;Trusted_Connection=True;Encrypt=False;Connect Timeout=1");
            keys.Configure(builder);
        });

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("usable persistent encrypted Data Protection key ring", error.Message);
    }

    [Theory]
    [InlineData("Production", true, false, true, true, true, true)]
    [InlineData("Staging", true, false, true, true, true, true)]
    [InlineData("Production", false, false, true, true, true, false)]
    [InlineData("Production", true, true, true, true, true, false)]
    [InlineData("Production", true, false, false, true, true, false)]
    [InlineData("Staging", true, false, true, false, true, false)]
    [InlineData("Production", true, false, true, true, false, false)]
    [InlineData("Development", true, false, true, true, true, false)]
    public void Untracked_production_release_requires_complete_explicit_configuration(
        string environment, bool retailRelease, bool testSwitch, bool returns, bool exchanges,
        bool creditReturns, bool allowed)
    {
        using var keys = new TemporaryProductionKeyRing();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            keys.Configure(builder);
            builder.UseSetting("RetailRelease:Enabled", retailRelease ? "true" : "false");
            builder.UseSetting(InventoryPolicy.ReleaseSetting, "true");
            builder.UseSetting(InventoryPolicy.CheckoutTestSetting, testSwitch ? "true" : "false");
            foreach (var setting in new[] {
                "RetailCashRegister:OpeningEnabled", "RetailCashRegister:LinkingEnabled",
                "RetailCashRegister:ClosingEnabled", "RetailCredit:PostingEnabled", "RetailCredit:CollectionsEnabled"
            })
                builder.UseSetting(setting, "true");
            builder.UseSetting("RetailReturns:PostingEnabled", returns ? "true" : "false");
            builder.UseSetting("RetailExchanges:PostingEnabled", exchanges ? "true" : "false");
            builder.UseSetting("RetailCredit:ReturnsEnabled", creditReturns ? "true" : "false");
            builder.UseSetting("ConnectionStrings:Default",
                "Server=localhost;Database=BusinessSaasUnused;Trusted_Connection=True;Encrypt=False;Connect Timeout=1");
        });
        if (!allowed)
        {
            Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
            return;
        }
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        Assert.True(InventoryPolicy.UntrackedEnabled(factory.Services.GetRequiredService<IConfiguration>()));
    }

    [Fact]
    public void Untracked_is_disabled_by_default()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        Assert.False(InventoryPolicy.UntrackedEnabled(config));
        Assert.NotNull(InventoryPolicy.ValidateReleasedMode("Untracked"));
        Assert.Null(InventoryPolicy.ValidateReleasedMode("StockManaged"));
    }

    private sealed class TemporaryProductionKeyRing : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("business-saas-dp-").FullName;
        private readonly string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        public string KeyDirectory { get; }

        public TemporaryProductionKeyRing()
        {
            KeyDirectory = Directory.CreateDirectory(Path.Combine(root, "keys")).FullName;
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=BusinessSaas Test", rsa,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),
                DateTimeOffset.UtcNow.AddDays(1));
            File.WriteAllBytes(Path.Combine(root, "test.pfx"), certificate.Export(X509ContentType.Pfx, password));
        }

        public void Configure(IWebHostBuilder builder)
        {
            builder.UseSetting("DataProtection:KeyDirectory", KeyDirectory);
            builder.UseSetting("DataProtection:CertificatePath", Path.Combine(root, "test.pfx"));
            builder.UseSetting("DataProtection:CertificatePassword", password);
        }

        public void Dispose() => Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task Production_registration_stays_disabled_without_email_verification()
    {
        using var keys = new TemporaryProductionKeyRing();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            keys.Configure(builder);
            builder.UseSetting("ConnectionStrings:Default",
                "Server=localhost;Database=BusinessSaasUnused;Trusted_Connection=True;Encrypt=False;Connect Timeout=1");
        });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        var response = await Post(client, "/api/auth/register", new
        {
            email = "unverified@example.test",
            password = "SecurePassword123!"
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var options = await client.GetFromJsonAsync<JsonElement>("/api/auth/options");
        Assert.False(options.GetProperty("canRegister").GetBoolean());
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.GetAsync("/api/ready")).StatusCode);
    }

    [Fact]
    public async Task Authentication_endpoints_are_rate_limited_per_remote_address()
    {
        using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(database));
            });
        });

        using var client = factory.CreateClient();
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var response = await Post(client, "/api/auth/login",
                new { email = "unknown@example.test", password = "invalid" });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login"))
        {
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.99");
            var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
            request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
            request.Content = JsonContent.Create(new
            {
                email = "another-unknown@example.test", password = "invalid"
            });
            var blocked = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        }

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var response = await Post(client, "/api/auth/register",
                new { email = "not-an-email", password = "invalid" });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await Post(client, "/api/auth/register",
                new { email = "not-an-email", password = "invalid" })).StatusCode);

        var health = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("no-store", health.Headers.CacheControl?.ToString());
        Assert.Equal("nosniff", health.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", health.Headers.GetValues("Referrer-Policy").Single());
    }

    [Fact]
    public async Task Writes_require_an_antiforgery_token()
    {
        using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(database));
            });
        });

        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "test@example.test",
            password = "SecurePassword123!"
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Platform_provisioning_requires_mfa_verified_owner_and_is_idempotent()
    {
        using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();
        var modulePolicyReads = 0;
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(database)
                    .LogTo(message =>
                    {
                        if (message.Contains("FROM \"PlatformModulePolicies\"", StringComparison.Ordinal))
                            Interlocked.Increment(ref modulePolicyReads);
                    }, new[] { Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.CommandExecuted }));
            });
        });
        using var admin = factory.CreateClient();
        using var owner = factory.CreateClient();
        using var outsider = factory.CreateClient();

        await RegisterAndLogin(admin, "platform-creation-admin@example.test");
        await RegisterAndLogin(owner, "platform-creation-owner@example.test");
        await RegisterAndLogin(outsider, "platform-creation-outsider@example.test");

        long ownerId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var platformId = await db.Users.Where(x => x.Email == "platform-creation-admin@example.test")
                .Select(x => x.Id).SingleAsync();
            var account = await db.Users.SingleAsync(x => x.Email == "platform-creation-owner@example.test");
            account.EmailConfirmed = true; // Fixture: verified by an external email-verification flow.
            ownerId = account.Id;
            await db.SaveChangesAsync();
            scope.ServiceProvider.GetRequiredService<IConfiguration>()["Platform:OwnerUserId"] =
                platformId.ToString();
        }

        var body = new
        {
            name = "Assigned Retail Shop",
            businessTypeId = 1,
            countryCode = "IN",
            currencyCode = "INR",
            timeZoneId = "Asia/Kolkata",
            ownerEmail = "platform-creation-owner@example.test",
            locationName = "Kanpur Main",
            planCode = "STARTER",
            requestKey = "platform-provision-verified-0001"
        };

        // The historical owner-create endpoint is disabled in Development too.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(owner, "/api/businesses", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(outsider, "/api/platform/businesses", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(owner, "/api/platform/businesses", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(admin, "/api/platform/businesses", body)).StatusCode);

        await EnableOwnerMfaAndSignIn(admin, "platform-creation-admin@example.test");
        const string eligibilityPath = "/api/platform/provisioning-eligibility";
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(eligibilityPath)).StatusCode);
        var eligibility = await admin.GetFromJsonAsync<JsonElement>(eligibilityPath);
        Assert.Single(eligibility.GetProperty("types").EnumerateArray());
        Assert.Equal(14, eligibility.GetProperty("trialDays").GetInt32());
        var controlsPath = "/api/platform/business-type-controls";
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(controlsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(owner, controlsPath + "/RETAIL/release", new {
                state = "Paused", expectedRevision = 0, reason = "Unauthorized test"
            })).StatusCode);
        var controls = await admin.GetFromJsonAsync<JsonElement>(controlsPath);
        Assert.Equal(15, controls.GetArrayLength());
        Assert.Equal(15, controls.EnumerateArray().Select(x => x.GetProperty("code").GetString()).Distinct().Count());
        Assert.Equal("RETAIL", controls[0].GetProperty("code").GetString());
        Assert.True(controls[0].GetProperty("canProvision").GetBoolean());
        foreach (var futureType in controls.EnumerateArray().Where(x => x.GetProperty("code").GetString() != "RETAIL"))
        {
            Assert.False(futureType.GetProperty("isSupported").GetBoolean());
            Assert.False(futureType.GetProperty("canProvision").GetBoolean());
            Assert.Equal("Coming Soon", futureType.GetProperty("releaseState").GetString());
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin,
                controlsPath + "/" + futureType.GetProperty("code").GetString() + "/release", new {
                    state = "Available", expectedRevision = 0, reason = "Unsupported activation regression"
                })).StatusCode);
        }
        var pause = await Post(admin, controlsPath + "/RETAIL/release", new {
            state = "Paused", expectedRevision = 0, reason = "Scheduled pause for setup tests"
        });
        Assert.Equal(HttpStatusCode.OK, pause.StatusCode);
        var pausedTypeReadback = (await admin.GetFromJsonAsync<JsonElement>(controlsPath)).EnumerateArray()
            .Single(x => x.GetProperty("code").GetString() == "RETAIL");
        Assert.Equal("Paused", pausedTypeReadback.GetProperty("releaseState").GetString());
        Assert.Equal(1, pausedTypeReadback.GetProperty("releaseRevision").GetInt32());
        Assert.False(pausedTypeReadback.GetProperty("canProvision").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, controlsPath + "/RETAIL/release", new {
            state = "Coming Soon", expectedRevision = 0, reason = "Stale update must be rejected"
        })).StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>("/api/business-types")).EnumerateArray());
        var blockedType = await admin.GetFromJsonAsync<JsonElement>(eligibilityPath);
        Assert.Empty(blockedType.GetProperty("types").EnumerateArray());
        var pausedCreate = await Post(admin, "/api/platform/businesses", body);
        Assert.Equal(HttpStatusCode.Conflict, pausedCreate.StatusCode);
        Assert.Equal(blockedType.GetProperty("block").GetProperty("code").GetString(),
            (await pausedCreate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var resumed = await Post(admin, controlsPath + "/RETAIL/release", new {
            state = "Available", expectedRevision = 1, reason = "Release testing completed successfully"
        });
        Assert.Equal(HttpStatusCode.OK, resumed.StatusCode);
        Assert.Single((await admin.GetFromJsonAsync<JsonElement>("/api/business-types")).EnumerateArray());
        var modulePath = "/api/platform/module-controls";
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(modulePath)).StatusCode);
        var modulePolicies = await admin.GetFromJsonAsync<JsonElement>(modulePath);
        Assert.Contains(modulePolicies.EnumerateArray(), item =>
            item.GetProperty("code").GetString() == "CATALOG" &&
            item.GetProperty("canOperate").GetBoolean());

        Assert.Equal(HttpStatusCode.NotFound,
            (await Post(admin, modulePath + "/UNKNOWN/release",
                new { state = "Paused", expectedRevision = 0,
                    reason = "Unknown modules must not be released" })).StatusCode);
        var pauseCatalog = await Post(admin, modulePath + "/CATALOG/release", new {
            state = "Paused", expectedRevision = 0,
            reason = "Pause catalog during planned test maintenance"
        });
        Assert.Equal(HttpStatusCode.OK, pauseCatalog.StatusCode);
        var pausedModuleReadback = (await admin.GetFromJsonAsync<JsonElement>(modulePath)).EnumerateArray()
            .Single(x => x.GetProperty("code").GetString() == "CATALOG");
        Assert.Equal("Paused", pausedModuleReadback.GetProperty("releaseState").GetString());
        Assert.Equal(1, pausedModuleReadback.GetProperty("revision").GetInt32());
        Assert.False(pausedModuleReadback.GetProperty("canOperate").GetBoolean());
        var blockedModule = await admin.GetFromJsonAsync<JsonElement>(eligibilityPath);
        Assert.Empty(blockedModule.GetProperty("types").EnumerateArray());
        Assert.Equal("MODULE_NOT_AVAILABLE", blockedModule.GetProperty("block").GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, modulePath + "/CATALOG/release", new {
            state = "Available", expectedRevision = 0,
            reason = "Stale write should be rejected by revision"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/businesses", body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Post(admin, modulePath + "/CATALOG/release", new {
                state = "Available", expectedRevision = 1,
                reason = "Restore installed catalog after test pause"
            })).StatusCode);

        var verified = await admin.GetFromJsonAsync<JsonElement>(
            "/api/platform/owner-lookup?email=platform-creation-owner%40example.test");
        Assert.Equal(ownerId, verified.GetProperty("id").GetInt64());
        Assert.True(verified.GetProperty("verified").GetBoolean());

        var staleReview = await Post(admin, "/api/platform/businesses", new
        {
            body.name, body.businessTypeId, body.countryCode, body.currencyCode,
            body.timeZoneId, body.ownerEmail, body.locationName, body.planCode,
            body.requestKey, expectedTrialDays = 7
        });
        Assert.Equal(HttpStatusCode.Conflict, staleReview.StatusCode);
        Assert.Equal("TRIAL_DURATION_CHANGED", (await staleReview.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());

        var first = await Post(admin, "/api/platform/businesses", body);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var created = await first.Content.ReadFromJsonAsync<JsonElement>();
        var businessId = created.GetProperty("id").GetInt64();
        var trialEnd = created.GetProperty("trialEndsAtUtc").GetDateTime();
        Assert.InRange(trialEnd, DateTime.UtcNow.AddDays(14).AddMinutes(-1), DateTime.UtcNow.AddDays(14));
        Assert.True(businessId > 0);

        var retry = await Post(admin, "/api/platform/businesses", body);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var replay = await retry.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(businessId, replay.GetProperty("id").GetInt64());
        Assert.Equal(trialEnd, replay.GetProperty("trialEndsAtUtc").GetDateTime());

        var trialConfig = factory.Services.GetRequiredService<IConfiguration>();
        var originalTrialDays = trialConfig["Saas:TrialDays"];
        try
        {
            trialConfig["Saas:TrialDays"] = "invalid";
            var unavailableTrial = await admin.GetFromJsonAsync<JsonElement>(eligibilityPath);
            Assert.Equal(JsonValueKind.Null, unavailableTrial.GetProperty("trialDays").ValueKind);
            Assert.Empty(unavailableTrial.GetProperty("types").EnumerateArray());
            Assert.Equal("TRIAL_CONFIGURATION_UNAVAILABLE",
                unavailableTrial.GetProperty("block").GetProperty("code").GetString());
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, "/api/platform/businesses", body)).StatusCode);
        }
        finally
        {
            trialConfig["Saas:TrialDays"] = originalTrialDays;
        }

        var changed = await Post(admin, "/api/platform/businesses", new
        {
            name = "Changed Shop Name",
            body.businessTypeId, body.countryCode, body.currencyCode,
            body.timeZoneId, body.ownerEmail, body.locationName, body.planCode, body.requestKey
        });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.Businesses.CountAsync(x => x.Id == businessId));
            Assert.Equal(ownerId, await db.Businesses.Where(x => x.Id == businessId)
                .Select(x => x.CreatedByUserId).SingleAsync());
            Assert.Equal(1, await db.BusinessUsers.CountAsync(x => x.BusinessId == businessId &&
                x.UserId == ownerId && x.RoleCode == "Owner"));
            Assert.Equal(1, await db.BusinessLocations.CountAsync(x => x.BusinessId == businessId &&
                x.Name == "Kanpur Main"));
            Assert.Equal(1, await db.PlatformAuditEvents.CountAsync(x =>
                x.TargetId == businessId && x.Action == "Business.Provisioned"));
        }

        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(owner, "/api/platform/announcements", new {
                level = "Information", title = "Unauthorized notice", message = "Cannot publish this notice",
                reason = "Must be Super Admin", startUtc = DateTime.UtcNow, endUtc = DateTime.UtcNow.AddMinutes(15)
            })).StatusCode);

        var announcement = await Post(admin, "/api/platform/announcements", new {
            level = "Warning", title = "Scheduled update", message = "A verified platform update will be applied.",
            reason = "Approved status banner integration test",
            startUtc = DateTime.UtcNow.AddSeconds(-25), endUtc = DateTime.UtcNow.AddMinutes(20)
        });
        Assert.Equal(HttpStatusCode.Created, announcement.StatusCode);
        var noticeId = (await announcement.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        var publicStatus = await outsider.GetFromJsonAsync<JsonElement>("/api/public/platform-availability");
        Assert.Single(publicStatus.GetProperty("announcements").EnumerateArray());
        Assert.Equal("Scheduled update", publicStatus.GetProperty("announcements")[0]
            .GetProperty("title").GetString());
        Assert.Equal(DateTimeKind.Utc, publicStatus.GetProperty("serverTimeUtc").GetDateTime().Kind);
        Assert.Equal(DateTimeKind.Utc, publicStatus.GetProperty("announcements")[0]
            .GetProperty("endUtc").GetDateTime().Kind);
        var noticeHistory = await admin.GetFromJsonAsync<JsonElement>("/api/platform/announcements");
        var noticeRow = noticeHistory.EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == noticeId);
        foreach (var field in new[] { "startUtc", "endUtc", "createdAtUtc" })
            Assert.Equal(DateTimeKind.Utc, noticeRow.GetProperty(field).GetDateTime().Kind);
        Assert.Equal(HttpStatusCode.OK, (await Post(admin,
            $"/api/platform/announcements/{noticeId}/archive",
            new { reason = "Confirmed public notice lifecycle works" })).StatusCode);
        Assert.Empty((await outsider.GetFromJsonAsync<JsonElement>("/api/public/platform-availability"))
            .GetProperty("announcements").EnumerateArray());

        var start = DateTime.UtcNow.AddSeconds(-25);
        var end = DateTime.UtcNow.AddMinutes(20);
        var maintenance = await Post(admin, "/api/platform/maintenance", new {
            mode = "ReadOnly", title = "Read-only update",
            message = "Store changes are temporarily unavailable during maintenance.",
            reason = "Verified platform read-only integration test",
            startUtc = start, endUtc = end
        });
        Assert.Equal(HttpStatusCode.Created, maintenance.StatusCode);
        var maintenanceFeed = await outsider.GetFromJsonAsync<JsonElement>("/api/public/platform-availability");
        var feedEnd = maintenanceFeed.GetProperty("maintenance").GetProperty("endUtc").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, feedEnd.Kind);
        Assert.Equal(end, feedEnd);
        var maintenanceHistory = await admin.GetFromJsonAsync<JsonElement>("/api/platform/maintenance");
        var savedMaintenance = maintenanceHistory.EnumerateArray().First();
        foreach (var field in new[] { "startUtc", "endUtc", "createdAtUtc" })
            Assert.Equal(DateTimeKind.Utc, savedMaintenance.GetProperty(field).GetDateTime().Kind);
        Assert.Equal(start, savedMaintenance.GetProperty("startUtc").GetDateTime());
        Assert.Equal(end, savedMaintenance.GetProperty("endUtc").GetDateTime());
        var blockedMaintenance = await admin.GetFromJsonAsync<JsonElement>(eligibilityPath);
        Assert.Empty(blockedMaintenance.GetProperty("types").EnumerateArray());
        Assert.Equal("PLATFORM_MAINTENANCE",
            blockedMaintenance.GetProperty("block").GetProperty("code").GetString());
        var newCreateDuringMaintenance = await Post(admin, "/api/platform/businesses", new
        {
            body.name, body.businessTypeId, body.countryCode, body.currencyCode,
            body.timeZoneId, body.ownerEmail, body.locationName, body.planCode,
            requestKey = "platform-provision-blocked-0002"
        });
        Assert.Equal(HttpStatusCode.Conflict, newCreateDuringMaintenance.StatusCode);
        Assert.Equal("PLATFORM_MAINTENANCE",
            (await newCreateDuringMaintenance.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, "/api/platform/businesses", body)).StatusCode);
        var windowId = (await maintenance.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(admin, "/api/platform/maintenance", new {
                mode = "Unavailable", title = "Overlap", message = "This window overlaps.",
                reason = "Overlapping window must be rejected",
                startUtc = start.AddMinutes(1), endUtc = end.AddMinutes(1)
            })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await owner.GetAsync($"/api/businesses/{businessId}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await Post(owner, $"/api/businesses/{businessId}/categories",
                new { name = "Maintenance blocked" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await outsider.GetAsync($"/api/businesses/{businessId}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Post(admin, $"/api/platform/maintenance/{windowId}/cancel",
                new { reason = "Read-only enforcement verified" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await Post(owner, $"/api/businesses/{businessId}/categories",
                new { name = "Maintenance ended" })).StatusCode);

        var unavailable = await Post(admin, "/api/platform/maintenance", new {
            mode = "Unavailable", title = "Temporary outage",
            message = "Store operations will return after maintenance.",
            reason = "Verified unavailable maintenance access",
            startUtc = DateTime.UtcNow.AddSeconds(-20), endUtc = DateTime.UtcNow.AddMinutes(20)
        });
        Assert.Equal(HttpStatusCode.Created, unavailable.StatusCode);
        var outageId = (await unavailable.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await owner.GetAsync($"/api/businesses/{businessId}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await outsider.GetAsync("/api/public/platform-availability")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await outsider.GetAsync("/api/ready")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, $"/api/platform/maintenance/{outageId}/cancel",
            new { reason = "Emergency recovery route stays operational" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await owner.GetAsync($"/api/businesses/{businessId}/dashboard")).StatusCode);

        var pauseInventory = await Post(admin, modulePath + "/INVENTORY/release", new {
            state = "Paused", expectedRevision = 0,
            reason = "Verify inventory operational write gate"
        });
        Assert.Equal(HttpStatusCode.OK, pauseInventory.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Post(owner, $"/api/businesses/{businessId}/stock/locations/1/opening",
                new { productId = 1, quantity = 1m })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(
            $"/api/businesses/{businessId}/dashboard")).StatusCode);
        async Task AssertBlocked(string path, string code = "MODULE_NOT_AVAILABLE")
        {
            var response = await Post(owner, $"/api/businesses/{businessId}/" + path, new { });
            Assert.Equal(code == "MODULE_NOT_AVAILABLE" ? HttpStatusCode.Conflict : HttpStatusCode.ServiceUnavailable,
                response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
        // Valid endpoint routes; request bodies intentionally empty because middleware must deny
        // before endpoint binding, posting or any financial mutations.
        await AssertBlocked("purchase-orders/1/receivings/1/returns");
        await AssertBlocked("PURCHASE-ORDERS/1/RECEIVINGS/1/POST/");
        // POS is available and Inventory is paused: both decisions must come
        // from a single executed policy SELECT, not one round trip per dependency.
        var readsBefore = Volatile.Read(ref modulePolicyReads);
        await AssertBlocked("credit-sales");
        Assert.Equal(1, Volatile.Read(ref modulePolicyReads) - readsBefore);
        await AssertBlocked("credit-sales/business-invoices/1/returns");
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, modulePath + "/INVENTORY/release", new {
            state = "Available", expectedRevision = 1,
            reason = "Inventory release restored after gate verification"
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Post(admin, modulePath + "/POS/release", new {
            state = "Paused", expectedRevision = 0, reason = "Pause all point of sale financial posting"
        })).StatusCode);
        await AssertBlocked("credit-sales");
        // With both dependencies paused the existing POS-first denial stays stable.
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, modulePath + "/INVENTORY/release", new {
            state = "Paused", expectedRevision = 2, reason = "Verify combined module denial precedence"
        })).StatusCode);
        var bothBlocked = await Post(owner, $"/api/businesses/{businessId}/credit-sales", new { });
        Assert.Equal(HttpStatusCode.Conflict, bothBlocked.StatusCode);
        Assert.Contains("Module POS ", (await bothBlocked.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("message").GetString()!);
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, modulePath + "/INVENTORY/release", new {
            state = "Available", expectedRevision = 3, reason = "Restore inventory after combined policy test"
        })).StatusCode);
        await AssertBlocked("CASH-REGISTER/open/");
        await AssertBlocked("held-bills");
        await AssertBlocked("HELD-BILLS/1/RESUME/");
        await AssertBlocked("held-bills/1/cancel");
        await AssertBlocked("cash-register/1/close");
        await AssertBlocked("cash-register/1/movements");
        await AssertBlocked("customers/1/credit-invoices/1/payments");
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(
            $"/api/businesses/{businessId}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, modulePath + "/POS/release", new {
            state = "Available", expectedRevision = 1, reason = "Restore verified development POS release"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, modulePath + "/CATALOG/release", new {
            state = "Paused", expectedRevision = 2, reason = "Verify global catalogue adoption gate"
        })).StatusCode);
        await AssertBlocked("GLOBAL-PRODUCTS/1/ADOPT/");
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, modulePath + "/CATALOG/release", new {
            state = "Available", expectedRevision = 3, reason = "Restore catalogue after adoption gate test"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, modulePath + "/PURCHASE/release", new {
            state = "Paused", expectedRevision = 0, reason = "Verify supplier financial document gate"
        })).StatusCode);
        await AssertBlocked("purchase-orders/1/receivings/1/supplier-account");
        await AssertBlocked("purchase-orders/1/receivings/1/returns");
        Assert.Equal(HttpStatusCode.OK, (await Post(admin, modulePath + "/PURCHASE/release", new {
            state = "Available", expectedRevision = 1, reason = "Restore purchase financial operations"
        })).StatusCode);

        // No subscription must fail closed while authorized historical reads remain possible.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.BusinessSubscriptions.Where(x => x.BusinessId == businessId).ExecuteDeleteAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(owner, $"/api/businesses/{businessId}/categories", new { name = "Missing subscription blocked" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Post(outsider, $"/api/businesses/{businessId}/categories", new { name = "Missing subscription hidden" })).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await owner.GetAsync($"/api/businesses/{businessId}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await outsider.GetAsync($"/api/businesses/{businessId}/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.GetAsync($"/api/businesses/{businessId}/dashboard")).StatusCode);
    }

    private sealed class StubRazorpayGateway : IRazorpayGateway
    {
        public int OrderCalls { get; private set; }
        public long? FetchAmountOverride { get; set; }
        public long? RefundAmountOverride { get; set; }
        public string? OrderReceiptOverride { get; set; }
        private string orderId = "";
        private long amount;

        public Task<GatewayOrder> CreateOrder(long requestId, long orderAmount,
            CancellationToken cancellationToken)
        {
            OrderCalls++;
            orderId = $"order_test_request_{requestId}";
            amount = orderAmount;
            return Task.FromResult(new GatewayOrder(orderId, amount, "INR", "created"));
        }

        public Task<GatewayPayment> FetchPayment(string paymentId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new GatewayPayment(paymentId, orderId,
                FetchAmountOverride ?? amount, "INR", "captured"));

        public Task<GatewayOrder> FetchOrder(string id, CancellationToken cancellationToken) =>
            Task.FromResult(new GatewayOrder(id, amount, "INR", "created",
                OrderReceiptOverride ?? $"bs_{id.Replace("order_test_request_", "")}"));

        public Task<GatewayRefund> FetchRefund(string id, CancellationToken cancellationToken) =>
            Task.FromResult(new GatewayRefund(id, "pay_test_capture_0123",
                RefundAmountOverride ?? 50000, "INR", "processed"));
    }

    internal static async Task SignInProvisioningAdmin(IServiceProvider services, HttpClient admin,
        string adminEmail, params string[] ownerEmails)
    {
        await RegisterAndLogin(admin, adminEmail);
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var platform = await db.Users.SingleAsync(x => x.Email == adminEmail);
            foreach (var email in ownerEmails)
            {
                var owner = await db.Users.SingleAsync(x => x.Email == email);
                owner.EmailConfirmed = true;
            }
            await db.SaveChangesAsync();
            scope.ServiceProvider.GetRequiredService<IConfiguration>()["Platform:OwnerUserId"] =
                platform.Id.ToString();
        }
        await EnableOwnerMfaAndSignIn(admin, adminEmail);
    }

    [Fact]
    public async Task Platform_mfa_enrollment_rolls_back_when_audit_write_fails()
    {
        using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseSqlite(database));
            });
        });
        using var admin = factory.CreateClient();
        const string email = "mfa-rollback@example.test";
        const string password = "SecurePassword123!";
        await RegisterAndLogin(admin, email);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var account = await db.Users.SingleAsync(x => x.Email == email);
            scope.ServiceProvider.GetRequiredService<IConfiguration>()["Platform:OwnerUserId"] = account.Id.ToString();
        }
        var setup = await Post(admin, "/api/auth/mfa/setup", new { password });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var secret = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("secret").GetString()!;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER reject_mfa_audit BEFORE INSERT ON PlatformAuditEvents " +
                "WHEN NEW.Action = 'PlatformOwner.MfaEnabled' BEGIN SELECT RAISE(ABORT, 'test audit failure'); END;");
        }

        // The development exception middleware converts the database failure
        // into an HTTP 500. Assert the response and independently inspect the
        // rolled-back Identity and audit records below.
        var failedEnrollment = await Post(admin, "/api/auth/mfa/enable",
            new { password, code = AuthenticatorCode(secret) });
        Assert.Equal(HttpStatusCode.InternalServerError, failedEnrollment.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
            var account = await db.Users.SingleAsync(x => x.Email == email);
            Assert.False(await users.GetTwoFactorEnabledAsync(account));
            Assert.Equal(0, await users.CountRecoveryCodesAsync(account));
            Assert.False(await db.PlatformAuditEvents.AnyAsync(x => x.Action == "PlatformOwner.MfaEnabled"));
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_mfa_audit;");
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/platform/overview")).StatusCode);
        var retry = await Post(admin, "/api/auth/mfa/enable", new { password, code = AuthenticatorCode(secret) });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(8, (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recoveryCodes").GetArrayLength());
    }

    private static async Task<(string secret, string[] recoveryCodes)> EnableOwnerMfaAndSignIn(
        HttpClient client, string email)
    {
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Post(client, "/api/auth/mfa/setup", new { password = "wrong" })).StatusCode);

        var start = await Post(client, "/api/auth/mfa/setup", new
        {
            password = "SecurePassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var secret = (await start.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("secret").GetString()!;

        Assert.Equal(HttpStatusCode.BadRequest,
            (await Post(client, "/api/auth/mfa/enable", new
            {
                password = "SecurePassword123!", code = "0000000"
            })).StatusCode);

        var enabled = await Post(client, "/api/auth/mfa/enable", new
        {
            password = "SecurePassword123!", code = AuthenticatorCode(secret)
        });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        var codes = (await enabled.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("recoveryCodes").EnumerateArray()
            .Select(x => x.GetString()!).ToArray();
        Assert.Equal(8, codes.Length);

        var passwordLogin = await Post(client, "/api/auth/login", new
        {
            email, password = "SecurePassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, passwordLogin.StatusCode);
        Assert.True((await passwordLogin.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("requiresTwoFactor").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/platform/businesses")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Post(client, "/api/auth/mfa/verify", new { code = "0000000" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await Post(client, "/api/auth/mfa/verify", new
            {
                code = AuthenticatorCode(secret)
            })).StatusCode);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.True(me.GetProperty("mfaVerified").GetBoolean());
        return (secret, codes);
    }

    // Compute a real RFC 6238 code so the integration test verifies the Identity token provider.
    private static string AuthenticatorCode(string secret)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        var buffer = 0;
        var bits = 0;
        foreach (var character in secret.ToUpperInvariant())
        {
            var value = alphabet.IndexOf(character);
            if (value < 0) continue;
            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits < 8) continue;
            bits -= 8;
            bytes.Add((byte)(buffer >> bits));
            buffer &= (1 << bits) - 1;
        }

        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var digest = HMACSHA1.HashData(bytes.ToArray(), counter);
        var offset = digest[^1] & 0x0f;
        var otpValue = ((digest[offset] & 0x7f) << 24) |
                    (digest[offset + 1] << 16) |
                    (digest[offset + 2] << 8) |
                    digest[offset + 3];
        return (otpValue % 1000000).ToString("D6");
    }

    private static async Task RegisterAndLogin(HttpClient client, string email)
    {
        var register = await Post(client, "/api/auth/register", new
        {
            email,
            password = "SecurePassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);

        var login = await Post(client, "/api/auth/login", new
        {
            email,
            password = "SecurePassword123!"
        });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string url, object body)
    {
        var csrfResponse = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        var token = csrfResponse.GetProperty("token").GetString()!;

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-CSRF-TOKEN", token);
        return await client.SendAsync(request);
    }
}
