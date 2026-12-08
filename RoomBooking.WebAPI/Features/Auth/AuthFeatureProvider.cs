using System.Text;
using RoomBooking.Data;
using RoomBooking.ServiceDefaults;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Roles;
using RoomBooking.WebAPI.Features.Auth.Options;
using RoomBooking.WebAPI.Features.Auth.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using RoomBooking.WebAPI.Features.Auth.Handlers.LoginUser;
using RoomBooking.WebAPI.Features.Auth.Handlers.RegisterUser;
using RoomBooking.WebAPI.Features.Auth.Handlers.GenerateTokens;
using RoomBooking.WebAPI.Features.Auth.Handlers.RefreshAccessToken;

namespace RoomBooking.WebAPI.Features.Auth;

public sealed class AuthFeatureProvider : FeatureProvider
{
    #region Base
    public override void AddServices(WebApplicationBuilder builder)
    {
        builder.Services.AddOptionsWithValidateOnStart<JwtOptions>().BindConfiguration(JwtOptions.SectionName);
        builder.Services.AddOptionsWithValidateOnStart<RefreshTokenOptions>().BindConfiguration(RefreshTokenOptions.SectionName);
        IConfigurationSection jwt = builder.Configuration.GetRequiredSection(JwtOptions.SectionName);

        builder.Services.AddRoomBookingIdentity().AddSignInManager().AddDefaultTokenProviders();
        builder.Services.AddOptions<AccountantAccountOptions>()
            .BindConfiguration(AccountantAccountOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddScoped<AccountantAccountSeeder>();
        builder.Services.AddOptions<AdminAccountOptions>()
            .BindConfiguration(AdminAccountOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddScoped<AdminAccountSeeder>();
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            string jwtKey = jwt[nameof(JwtOptions.Key)]!;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwt[nameof(JwtOptions.Issuer)],
                ValidateAudience = true,
                ValidAudience = jwt[nameof(JwtOptions.Audience)],
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            };
        });
        //Roles come from the access token (one role claim per role), so a user gets a new role with the next login or refresh.
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(AuthPolicies.Accountant, policy => policy.RequireAuthenticatedUser().RequireRole(RoleNames.Accountant))
            .AddPolicy(AuthPolicies.Admin, policy => policy.RequireAuthenticatedUser().RequireRole(RoleNames.Admin));

        builder.Services.AddScoped<IAccessTokenGenerator, AccessTokenGenerator>();
        builder.Services.AddScoped<IRefreshTokenGenerator, RefreshTokenGenerator>();
    }
    public override void UseMiddleware(WebApplication app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
    }
    public override void MapEndpoints(WebApplication app)
    {
        app.MapRegisterUserEndpoint();
        app.MapLoginUserEndpoint();
        app.MapRefreshAccessTokenEndpoint();
        if(app.Environment.IsEnvironment(Environments2.Testing))
        {
            app.MapGenerateTokensEndpoint();
        }
    }
    #endregion
}