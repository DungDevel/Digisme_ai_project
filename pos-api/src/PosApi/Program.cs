using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using PosApi.Data;
using PosApi.Domain;
using PosApi.Services;
using PosApi.Hubs;
using PosApi.Authorization;
using PosApi;
using System.Text;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);

// ── DB ──
var conn = builder.Configuration.GetConnectionString("PosDb")
    ?? throw new InvalidOperationException("ConnectionStrings:PosDb missing");
builder.Services.AddDbContext<AppDbContext>(o =>
{
    o.UseNpgsql(conn, npgsql => npgsql.EnableRetryOnFailure(3));
});

// ── JWT ──
var jwtCfg = builder.Configuration.GetSection("Jwt").Get<JwtOptions>()
    ?? throw new InvalidOperationException("Section Jwt missing");
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection("Jwt"));
builder.Services.AddSingleton<ITicketService, TicketService>();
builder.Services.AddScoped<IStockInService, StockInService>();
builder.Services.AddScoped<ICrossSellService, CrossSellService>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<DebtService>();
builder.Services.AddScoped<ICartService, CartService>();
builder.Services.AddScoped<IReturnService, ReturnService>();
builder.Services.AddScoped<IInventoryService, InventoryService>();
builder.Services.AddScoped<IShiftService, ShiftService>();
builder.Services.AddScoped<ICounterService, CounterService>();
builder.Services.AddScoped<IPosDeviceService, PosDeviceService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<ISupplierService, SupplierService>();
builder.Services.AddScoped<ICustomerGroupService, CustomerGroupService>();
builder.Services.AddScoped<IAreaService, AreaService>();
builder.Services.AddScoped<ITableService, TableService>();
builder.Services.AddScoped<IRoomService, RoomService>();
builder.Services.AddScoped<IProductRecipeService, ProductRecipeService>();
builder.Services.AddScoped<IWarehouseService, WarehouseService>();
builder.Services.AddScoped<IWarehouseStockService, WarehouseStockService>();
builder.Services.AddScoped<IWarehouseTransferService, WarehouseTransferService>();
builder.Services.AddScoped<IStockTakeService, StockTakeService>();
builder.Services.AddScoped<ISupplierReturnService, SupplierReturnService>();
builder.Services.AddScoped<ICashVoucherService, CashVoucherService>();
builder.Services.AddScoped<ICashFundBookService, CashFundBookService>();
builder.Services.AddScoped<IGeneralJournalService, GeneralJournalService>();
builder.Services.AddScoped<ISupplierDebtService, SupplierDebtService>();
builder.Services.AddScoped<IFileStorageService, FileStorageService>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IBankTransactionProvider, SepayProvider>();
builder.Services.AddScoped<BankReconciliationService>();
builder.Services.AddScoped<IAuthorizationHandler, OwnerRequirementHandler>();
builder.Services.AddHostedService<SepayPollingService>();
builder.Services.AddSignalR();

// ── HTTP Client cho Health Check ──
builder.Services.AddHttpClient("AiServiceClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(2);
});

builder.Services.AddHttpClient("AiForecastClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(8);
});
builder.Services.AddScoped<IDemandForecastClient, DemandForecastClient>();

builder.Services.AddHttpClient("AiCopilotClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddScoped<ICopilotClient, CopilotClient>();

builder.Services.AddHttpClient("SePay", client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});

builder.Services.AddHttpClient("OpenMeteo", client =>
{
    client.Timeout = TimeSpan.FromSeconds(3);
});

builder.Services.AddScoped<IWeatherProvider>(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>();
    string providerName = cfg["Weather:Provider"] ?? "OpenMeteo";
    if (providerName.Equals("Mock", StringComparison.OrdinalIgnoreCase))
    {
        return ActivatorUtilities.CreateInstance<MockWeatherProvider>(sp);
    }
    return ActivatorUtilities.CreateInstance<OpenMeteoWeatherProvider>(sp);
});
builder.Services.AddScoped<IWeatherRestockService, WeatherRestockService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwtCfg.Issuer,
            ValidAudience = jwtCfg.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtCfg.SecretKey)),
            ClockSkew = TimeSpan.FromSeconds(30)
        };
        o.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/pos"))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var userIdStr = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var username = context.Principal?.FindFirst(ClaimTypes.Name)?.Value;
                if (!int.TryParse(userIdStr, out int userId))
                {
                    context.Fail("Invalid token user id");
                    return;
                }
                var user = await db.Users.FindAsync(userId);
                if (user != null && !string.IsNullOrEmpty(username) && user.Username.Equals(username, StringComparison.OrdinalIgnoreCase))
                {
                    if (!user.IsActive)
                    {
                        context.Fail("User is inactive or deleted");
                        return;
                    }
                    var roleClaim = context.Principal?.FindFirst(ClaimTypes.Role)?.Value;
                    if (roleClaim != user.Role.ToString())
                    {
                        context.Fail("Role has changed");
                        return;
                    }
                }
            }
        };
    });
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy("ManagerOnly", p => p.RequireRole("Manager"));
    o.AddPolicy("AnyRole", p => p.RequireRole("Cashier", "Manager"));
    o.AddPolicy("ManagerOrAccountant", p => p.RequireRole("Manager", "Accountant"));
    o.AddPolicy("AllRoles", p => p.RequireRole("Cashier", "Manager", "Accountant"));
    o.AddPolicy("AdminOnly", p => p.RequireRole("Admin"));
    o.AddPolicy("OwnerOnly", p => p.RequireRole("Manager").AddRequirements(new OwnerRequirement()));
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

// ── Swagger ──
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "DigiSME POS API",
        Version = "v1",
        Description = "Backend POS Bán Lẻ SME — Phase 0 (Auth, Health, Product lookup mẫu)."
    });
    o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "Nhập access token (không cần 'Bearer ') — lấy từ POST /api/v1/auth/login",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });
    o.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddSingleton<PosApi.Services.ICurrentWeatherService, PosApi.Services.CurrentWeatherService>();
var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(o =>
    {
        o.SwaggerEndpoint("/swagger/v1/swagger.json", "DigiSME POS API v1");
    });
}

app.UseMiddleware<GlobalExceptionHandler>();

app.UseStaticFiles(); // Cho phép phục vụ file tĩnh trong wwwroot (uploads)
app.UseCors(o => o.SetIsOriginAllowed(_ => true).AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("x-ratelimit-remaining"));
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<PosHub>("/hubs/pos");

// ── Migrate + Seed ──
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    try
    {
        db.Database.Migrate();
        await DbInitializer.SeedAsync(scope.ServiceProvider);
        app.Logger.LogInformation("Database migrated & seeded.");
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "DB migration/seed failed — API sẽ chạy nhưng các endpoint phụ thuộc DB sẽ lỗi.");
    }
}

app.Run();

public partial class Program { }

