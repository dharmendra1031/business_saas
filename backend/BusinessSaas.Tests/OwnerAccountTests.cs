using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BusinessSaas.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BusinessSaas.Tests;

public sealed class OwnerAccountTests
{
    [Fact]
    public async Task Admin_creates_owner_without_email_and_duplicate_does_not_reset_password()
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
        using var owner = factory.CreateClient();
        using var outsider = factory.CreateClient();
        await BusinessFlowTests.SignInProvisioningAdmin(factory.Services, admin, "manual-owner-admin@example.test");
        const string email = "manual-retail-owner@example.test";
        const string password = "OwnerPassword123!";
        var body = new { email, password, reason = "Approved owner account setup", confirmed = true };
        const string path = "/api/platform/owner-accounts";
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(outsider, path, body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, path, new { email, password, body.reason, confirmed = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, path, new { email, password = "short", body.reason, body.confirmed })).StatusCode);
        var created = await Send(admin, path, body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.DoesNotContain(password, await created.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(admin, path, new { email, password = "DifferentPassword123!", body.reason, body.confirmed })).StatusCode);
        long id;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var account = await users.FindByEmailAsync(email);
            Assert.NotNull(account);
            id = account.Id;
            Assert.True(account.EmailConfirmed);
            Assert.True(await users.CheckPasswordAsync(account, password));
            Assert.False(await users.CheckPasswordAsync(account, "DifferentPassword123!"));
            Assert.Single(await db.PlatformAuditEvents.Where(x => x.Action == "OwnerAccount.CreatedByAdmin" && x.TargetId == id).ToListAsync());
        }
        // A manually approved Owner counts before provisioning; the platform admin does not.
        var initialOverview = await admin.GetFromJsonAsync<JsonElement>("/api/platform/overview");
        var initialCustomers = await admin.GetFromJsonAsync<JsonElement>("/api/platform/customers");
        Assert.Equal(1, initialOverview.GetProperty("totalCustomers").GetInt32());
        Assert.Equal(1, initialCustomers.GetProperty("total").GetInt32());
        Assert.Equal(id, initialCustomers.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal(0, initialCustomers.GetProperty("items")[0].GetProperty("ownedBusinessCount").GetInt32());
        var lookup = await admin.GetFromJsonAsync<JsonElement>("/api/platform/owner-lookup?email=" + Uri.EscapeDataString(email));
        Assert.Equal(id, lookup.GetProperty("id").GetInt64());
        var request = new { name = "Manual Owner Shop", businessTypeId = 1,
            countryCode = "IN", currencyCode = "INR", timeZoneId = "Asia/Kolkata",
            ownerEmail = email, locationName = "Main Shop", planCode = "STARTER",
            requestKey = "manual-owner-provision-20261130" };
        Assert.Equal(HttpStatusCode.Created, (await Send(admin, "/api/platform/businesses", request)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(admin, "/api/platform/businesses", request)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(owner, "/api/auth/login", new { email, password })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(owner, path, new { email = "unauthorized@example.test", password, body.reason, body.confirmed })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Single(await db.BusinessUsers.Where(x => x.UserId == id && x.RoleCode == "Owner").ToListAsync());
        }
        using var manager = factory.CreateClient();
        const string managerEmail = "manual-manager@example.test";
        const string staffPassword = "StaffPassword123!";
        var businessId = (await owner.GetFromJsonAsync<JsonElement>("/api/businesses"))[0].GetProperty("id").GetInt64();
        var staffPath = $"/api/businesses/{businessId}/staff";
        var staff = await Send(owner, staffPath, new { email = managerEmail, password = staffPassword, roleCode = "Manager" });
        Assert.Equal(HttpStatusCode.OK, staff.StatusCode);
        var staffId = (await staff.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetInt64();
        Assert.Equal(HttpStatusCode.NoContent, (await Send(manager, "/api/auth/login", new { email = managerEmail, password = staffPassword })).StatusCode);
        var reset = new { password = "ChangedPassword123!", reason = "Owner requested password reset" };
        Assert.Equal(HttpStatusCode.NotFound, (await Send(admin, $"/api/platform/owner-accounts/{staffId}/reset-password", reset)).StatusCode);
        var cashier = await Send(owner, staffPath, new { email = "manual-cashier@example.test", password = staffPassword, roleCode = "Cashier" });
        Assert.Equal(HttpStatusCode.OK, cashier.StatusCode);
        var cashierId = (await cashier.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetInt64();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/platform/customers/{staffId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/platform/customers/{cashierId}")).StatusCode);
        var staffLookup = await admin.GetAsync("/api/platform/owner-lookup?email=" + Uri.EscapeDataString(managerEmail));
        Assert.Equal(HttpStatusCode.Conflict, staffLookup.StatusCode);
        Assert.Equal("OWNER_ACCOUNT_UNAVAILABLE", (await staffLookup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/platform/owner-lookup?email=missing-owner%40example.test")).StatusCode);
        var afterStaff = await admin.GetFromJsonAsync<JsonElement>("/api/platform/overview");
        var ownerDirectory = await admin.GetFromJsonAsync<JsonElement>("/api/platform/customers");
        Assert.Equal(1, afterStaff.GetProperty("totalCustomers").GetInt32());
        Assert.Equal(1, ownerDirectory.GetProperty("total").GetInt32());
        Assert.Equal(id, ownerDirectory.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal(1, ownerDirectory.GetProperty("items")[0].GetProperty("ownedBusinessCount").GetInt32());
        var staffSearch = await admin.GetFromJsonAsync<JsonElement>("/api/platform/customers?search=manual-manager");
        Assert.Equal(0, staffSearch.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await Send(manager, staffPath + $"/{id}/reset-password", reset)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(owner, staffPath + $"/{id}/reset-password", reset)).StatusCode);
        // A real second business owner cannot mutate credentials from the first tenant.
        using var otherOwner = factory.CreateClient();
        const string otherEmail = "other-manual-owner@example.test";
        Assert.Equal(HttpStatusCode.Created, (await Send(admin, path, new { email = otherEmail, password, body.reason, body.confirmed })).StatusCode);
        var otherBusiness = new { request.name, request.businessTypeId, request.countryCode, request.currencyCode,
            request.timeZoneId, ownerEmail = otherEmail, request.locationName, request.planCode,
            requestKey = "manual-owner-other-business-20261130" };
        Assert.Equal(HttpStatusCode.Created, (await Send(admin, "/api/platform/businesses", otherBusiness)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(otherOwner, "/api/auth/login", new { email = otherEmail, password })).StatusCode);
        var otherId = (await otherOwner.GetFromJsonAsync<JsonElement>("/api/businesses"))[0].GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NotFound, (await Send(otherOwner, $"/api/businesses/{otherId}/staff/{staffId}/reset-password", reset)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(otherOwner, $"/api/businesses/{otherId}/staff/{staffId}/status", new { isActive = false, expectedIsActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(otherOwner, $"/api/businesses/{otherId}/staff", new { email = managerEmail, password = staffPassword, roleCode = "Manager" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(owner, staffPath + $"/{staffId}/reset-password", reset)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(manager, "/api/auth/login", new { email = managerEmail, password = staffPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(manager, "/api/auth/login", new { email = managerEmail, reset.password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(owner, staffPath + $"/{staffId}/status", new { isActive = false, expectedIsActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(manager, "/api/auth/login", new { email = managerEmail, reset.password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(owner, staffPath + $"/{staffId}/status", new { isActive = true, expectedIsActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(manager, "/api/auth/login", new { email = managerEmail, reset.password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, $"/api/platform/owner-accounts/{id}/reset-password", reset)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(owner, "/api/auth/login", new { email, password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(owner, "/api/auth/login", new { email, reset.password })).StatusCode);
        // Two businesses owned by one account must not increase the customer count.
        var secondOwnedBusiness = new { name = "Second Manual Owner Shop", request.businessTypeId,
            request.countryCode, request.currencyCode, request.timeZoneId, ownerEmail = email,
            request.locationName, request.planCode, requestKey = "manual-owner-second-shop-20261201" };
        Assert.Equal(HttpStatusCode.Created, (await Send(admin, "/api/platform/businesses", secondOwnedBusiness)).StatusCode);
        var finalOverview = await admin.GetFromJsonAsync<JsonElement>("/api/platform/overview");
        var finalDirectory = await admin.GetFromJsonAsync<JsonElement>("/api/platform/customers");
        Assert.Equal(2, finalOverview.GetProperty("totalCustomers").GetInt32());
        Assert.Equal(3, finalOverview.GetProperty("totalBusinesses").GetInt32());
        Assert.Equal(2, finalDirectory.GetProperty("total").GetInt32());
        var ownerRow = finalDirectory.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == id);
        Assert.Equal(2, ownerRow.GetProperty("ownedBusinessCount").GetInt32());
        foreach (var old in new[] { "/api/platform/owner-invitations", "/api/auth/owner-invitations/inspect", "/api/auth/owner-invitations/accept" })
            Assert.Equal(HttpStatusCode.NotFound, (await Send(admin, old, new { token = "obsolete" })).StatusCode);
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, string path, object input) => Send(client, path, input, HttpMethod.Put);

    private static async Task<HttpResponseMessage> Send(HttpClient client, string path, object input, HttpMethod? method = null)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, path) { Content = JsonContent.Create(input) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString()!);
        return await client.SendAsync(request);
    }
}
