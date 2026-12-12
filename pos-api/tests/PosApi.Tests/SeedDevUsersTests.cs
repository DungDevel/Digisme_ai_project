using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using Xunit;

namespace PosApi.Tests;

public class SeedDevUsersTests
{
    [Fact]
    public async Task SeedProducts_AssignsSemanticCategories()
    {
        _fixture.ClearData();
        var (context, tx) = _fixture.CreateContextWithTransaction();
        using (context)
        using (tx)
        {
            var services = new ServiceCollection();
            services.AddSingleton<AppDbContext>(context);
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = Environments.Development });
            services.AddLogging();
            var sp = services.BuildServiceProvider();

            await DbInitializer.SeedAsync(sp);

            var cats = await context.Categories.ToDictionaryAsync(c => c.Id, c => c.Name);
            var products = await context.Products.ToListAsync();
            Assert.Equal(200, products.Count);
            string CatOf(string name) => cats[products.First(p => p.Name == name).CategoryId];

            Assert.Equal("Nước giải khát", CatOf("Red Bull 250ml"));
            Assert.Equal("Nước giải khát", CatOf("Pepsi 330ml"));
            Assert.Equal("Hóa mỹ phẩm", CatOf("Kem đánh răng P/S"));
            Assert.Equal("Gia vị", CatOf("Muối hạt 250g"));
        }
    }
    private readonly DatabaseFixture _fixture = new();

    private class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "PosApi";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    [Fact]
    public async Task SeedDevUsers_EmptyDb_CreatesAllFiveUsersWithCorrectRolesAndOwners()
    {
        _fixture.ClearData();
        var (context, tx) = _fixture.CreateContextWithTransaction();
        using (context)
        using (tx)
        {
            var services = new ServiceCollection();
            services.AddSingleton<AppDbContext>(context);
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = Environments.Development });
            services.AddLogging();
            var sp = services.BuildServiceProvider();

            await DbInitializer.SeedAsync(sp);

            var users = await context.Users.OrderBy(u => u.Username).ToListAsync();
            Assert.Equal(5, users.Count);

            var admin = users.First(u => u.Username == "admin");
            Assert.Equal(UserRole.Manager, admin.Role);
            Assert.True(admin.IsOwner);
            Assert.Equal("admin@digisme.local", admin.Email);

            var cau1 = users.First(u => u.Username == "cau1");
            Assert.Equal(UserRole.Cashier, cau1.Role);
            Assert.False(cau1.IsOwner);
            Assert.Equal("cau1@digisme.local", cau1.Email);

            var accountant = users.First(u => u.Username == "accountant");
            Assert.Equal(UserRole.Accountant, accountant.Role);
            Assert.False(accountant.IsOwner);
            Assert.Equal("accountant@digisme.local", accountant.Email);

            var owner = users.First(u => u.Username == "owner");
            Assert.Equal(UserRole.Manager, owner.Role);
            Assert.True(owner.IsOwner);
            Assert.Equal("owner@digisme.local", owner.Email);

            var sysadmin = users.First(u => u.Username == "sysadmin");
            Assert.Equal(UserRole.Admin, sysadmin.Role);
            Assert.False(sysadmin.IsOwner);
            Assert.Equal("sysadmin@digisme.local", sysadmin.Email);
        }
    }

    [Fact]
    public async Task SeedDevUsers_WithExistingOtherUser_AddsMissingDevUsersAndKeepsOtherUserUnchanged()
    {
        _fixture.ClearData();
        var (context, tx) = _fixture.CreateContextWithTransaction();
        using (context)
        using (tx)
        {
            var otherUser = new User
            {
                Username = "someone",
                FullName = "Someone Else",
                Email = "someone@test.com",
                PasswordHash = Hashing.Hash("password999"),
                Role = UserRole.Cashier,
                IsOwner = false,
                IsActive = true
            };
            context.Users.Add(otherUser);
            await context.SaveChangesAsync();
            int otherId = otherUser.Id;
            string otherHash = otherUser.PasswordHash;

            var services = new ServiceCollection();
            services.AddSingleton<AppDbContext>(context);
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = Environments.Development });
            services.AddLogging();
            var sp = services.BuildServiceProvider();

            await DbInitializer.SeedAsync(sp);

            var reloadedOther = await context.Users.FindAsync(otherId);
            Assert.NotNull(reloadedOther);
            Assert.Equal("someone", reloadedOther.Username);
            Assert.Equal(otherHash, reloadedOther.PasswordHash);
            Assert.Equal(UserRole.Cashier, reloadedOther.Role);

            var allUsers = await context.Users.ToListAsync();
            Assert.Equal(6, allUsers.Count);
        }
    }

    [Fact]
    public async Task SeedDevUsers_CalledTwice_KeepsUserCountPerUsernameEqualToOne()
    {
        _fixture.ClearData();
        var (context, tx) = _fixture.CreateContextWithTransaction();
        using (context)
        using (tx)
        {
            var services = new ServiceCollection();
            services.AddSingleton<AppDbContext>(context);
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = Environments.Development });
            services.AddLogging();
            var sp = services.BuildServiceProvider();

            await DbInitializer.SeedAsync(sp);
            await DbInitializer.SeedAsync(sp);

            var usernames = await context.Users.Select(u => u.Username).ToListAsync();
            var distinctUsernames = usernames.Distinct().ToList();
            Assert.Equal(usernames.Count, distinctUsernames.Count);
        }
    }
}
