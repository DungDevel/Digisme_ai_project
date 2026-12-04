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
    public async Task SeedDevUsers_EmptyDb_CreatesAllFourUsersWithCorrectRolesAndOwners()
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
            Assert.Equal(4, users.Count);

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
            Assert.Equal(5, allUsers.Count);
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

            var usernames = new[] { "admin", "cau1", "accountant", "owner" };
            foreach (var un in usernames)
            {
                int count = await context.Users.CountAsync(u => u.Username == un);
                Assert.Equal(1, count);
            }
        }
    }

    [Fact]
    public async Task SeedDevUsers_AccountantExistsWithDifferentRoleOrPassword_DoesNotOverwriteExistingValues()
    {
        _fixture.ClearData();
        var (context, tx) = _fixture.CreateContextWithTransaction();
        using (context)
        using (tx)
        {
            string customHash = Hashing.Hash("customPass123");
            var existingAccountant = new User
            {
                Username = "accountant",
                FullName = "Custom Accountant",
                Email = "accountant@digisme.local",
                PasswordHash = customHash,
                Role = UserRole.Manager,
                IsOwner = true,
                IsActive = true
            };
            context.Users.Add(existingAccountant);
            await context.SaveChangesAsync();

            var services = new ServiceCollection();
            services.AddSingleton<AppDbContext>(context);
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = Environments.Development });
            services.AddLogging();
            var sp = services.BuildServiceProvider();

            await DbInitializer.SeedAsync(sp);

            var reloaded = await context.Users.FirstAsync(u => u.Username == "accountant");
            Assert.Equal(customHash, reloaded.PasswordHash);
            Assert.Equal(UserRole.Manager, reloaded.Role);
            Assert.True(reloaded.IsOwner);
            Assert.Equal("Custom Accountant", reloaded.FullName);
        }
    }

    [Fact]
    public async Task SeedDevUsers_NonDevelopmentEnvironment_DoesNotCreateDevUsers()
    {
        _fixture.ClearData();
        var (context, tx) = _fixture.CreateContextWithTransaction();
        using (context)
        using (tx)
        {
            var services = new ServiceCollection();
            services.AddSingleton<AppDbContext>(context);
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = Environments.Production });
            services.AddLogging();
            var sp = services.BuildServiceProvider();

            await DbInitializer.SeedAsync(sp);

            Assert.Null(await context.Users.FirstOrDefaultAsync(u => u.Username == "accountant"));
            Assert.Null(await context.Users.FirstOrDefaultAsync(u => u.Username == "owner"));
            int count = await context.Users.CountAsync();
            Assert.Equal(2, count); // Only admin and cau1 from base seed
        }
    }

    [Fact]
    public async Task SeedDevUsers_ValidPasswords_VerifyWithHashingHashMatch()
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

            var accountant = await context.Users.FirstAsync(u => u.Username == "accountant");
            var owner = await context.Users.FirstAsync(u => u.Username == "owner");

            Assert.Equal(Hashing.Hash("accountant123"), accountant.PasswordHash);
            Assert.Equal(Hashing.Hash("owner123"), owner.PasswordHash);
            Assert.NotEqual(Hashing.Hash("wrongpassword"), accountant.PasswordHash);
        }
    }

    [Fact]
    public async Task SeedDevUsers_EmailConflict_SkipsConflictingUserAndCreatesRemainingUsersWithoutException()
    {
        _fixture.ClearData();
        var (context, tx) = _fixture.CreateContextWithTransaction();
        using (context)
        using (tx)
        {
            var conflictingUser = new User
            {
                Username = "other_user_email",
                FullName = "Other",
                Email = "accountant@digisme.local",
                PasswordHash = Hashing.Hash("pass12345"),
                Role = UserRole.Cashier
            };
            context.Users.Add(conflictingUser);
            await context.SaveChangesAsync();

            var services = new ServiceCollection();
            services.AddSingleton<AppDbContext>(context);
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment { EnvironmentName = Environments.Development });
            services.AddLogging();
            var sp = services.BuildServiceProvider();

            await DbInitializer.SeedAsync(sp);

            var accountant = await context.Users.FirstOrDefaultAsync(u => u.Username == "accountant");
            Assert.Null(accountant);

            Assert.NotNull(await context.Users.FirstOrDefaultAsync(u => u.Username == "admin"));
            Assert.NotNull(await context.Users.FirstOrDefaultAsync(u => u.Username == "cau1"));
            Assert.NotNull(await context.Users.FirstOrDefaultAsync(u => u.Username == "owner"));
        }
    }
}
