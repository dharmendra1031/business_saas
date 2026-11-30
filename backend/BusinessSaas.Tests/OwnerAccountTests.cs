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
        foreach (var old in new[] { "/api/platform/owner-invitations", "/api/auth/owner-invitations/inspect", "/api/auth/owner-invitations/accept" })
            Assert.Equal(HttpStatusCode.NotFound, (await Send(admin, old, new { token = "obsolete" })).StatusCode);
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, string path, object input)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(input) };
        request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString()!);
        return await client.SendAsync(request);
    }
}
