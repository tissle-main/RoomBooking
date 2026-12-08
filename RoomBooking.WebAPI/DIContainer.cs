using FluentValidation;
using RoomBooking.Data;
using System.Collections.Frozen;
using RoomBooking.WebAPI.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Auth;
using RoomBooking.WebAPI.Features.Auth.Services;
using RoomBooking.WebAPI.Features.Rooms;
using RoomBooking.WebAPI.Features.Serilog;
using RoomBooking.WebAPI.Features.Bookings;
using RoomBooking.WebAPI.Features.Payment;
using RoomBooking.WebAPI.Features.Email;
using RoomBooking.WebAPI.Behaviors.Validation;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Features.EndpointExplorer;
using RoomBooking.WebAPI.Features.ExchangeRates;
using RoomBooking.WebAPI.Features.Maintenance;

namespace RoomBooking.WebAPI;

public static class DIContainer
{
    public static FrozenSet<FeatureProvider> Features { get; } = [
        new SerilogFeatureProvider(),
        new AuthFeatureProvider(),
        new EndpointExplorerFeatureProvider(),
        new RoomFeatureProvider(),
        new BookingFeatureProvider(),
        new PaymentFeatureProvider(),
        new ExchangeRateFeatureProvider(),
        new EmailFeatureProvider(),
        new MaintenanceFeatureProvider()
    ];

    public static void AddCQRS(this IServiceCollection services)
    {
        services.AddMediator(options =>
        {
            options.ServiceLifetime = ServiceLifetime.Scoped;
            options.PipelineBehaviors = [
                typeof(ValidationBehavior<,>),
                typeof(AuthorizedBehavior<,>)
            ];
        });
        services.AddValidatorsFromAssemblyContaining(typeof(DIContainer), ServiceLifetime.Singleton);
        ValidatorOptions.Global.LanguageManager.Enabled = false;
    }
    public static void AddFeatureServices(this WebApplicationBuilder builder)
    {
        //Every feature reads the current time from TimeProvider, so tests can replace the clock.
        builder.Services.TryAddSingleton(TimeProvider.System);
        foreach(FeatureProvider feature in Features)
        {
            feature.AddServices(builder);
        }
    }
    public static void UseFeatureMiddlewares(this WebApplication app)
    {
        foreach(FeatureProvider feature in Features)
        {
            feature.UseMiddleware(app);
        }
    }
    public static void MapFeatureEndpoints(this WebApplication app)
    {
        foreach(FeatureProvider feature in Features)
        {
            feature.MapEndpoints(app);
        }
    }
    public static async ValueTask MigrateDatabaseAsync(this WebApplication app)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await dbContext.Database.MigrateAsync();
    }
    public static async ValueTask SeedDatabaseAsync(this WebApplication app)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        
        if(!await dbContext.Rooms.AnyAsync())
        {
            await dbContext.Rooms.AddRangeAsync(
                new RoomEntity()
                {
                    Name = "Room 1",
                    IsFree = true
                },
                new RoomEntity()
                {
                    Name = "Room 2"
                },
                new RoomEntity()
                {
                    Name = "Room 3"
                }
            );
        }
        await dbContext.SaveChangesAsync();

        await scope.ServiceProvider.GetRequiredService<AccountantAccountSeeder>().SeedAsync();
    }
}