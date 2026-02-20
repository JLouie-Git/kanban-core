using KanbanCore.Api.Auth;
using KanbanCore.Api.Seeding;
using KanbanCore.Application.Common.Abstractions;
using KanbanCore.Application.Features.Projects.Create;
using KanbanCore.Application.Features.Projects.GetMine;
using KanbanCore.Application.Persistence;
using KanbanCore.Infrastructure;
using KanbanCore.Infrastructure.Repositories;
using KanbanCore.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using System.Text;


public partial class Program
{
    private static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Check for JWT
        var jwtSection = builder.Configuration.GetSection("Jwt");
        var jwtKey = jwtSection["Key"];
        if (string.IsNullOrWhiteSpace(jwtKey))
        {
            throw new Exception("JWT Key is not configured.");
        }

        var jwtIssuer = jwtSection["Issuer"];
        if (string.IsNullOrWhiteSpace(jwtIssuer))
        {
            throw new Exception("JWT Issuer is not configured.");
        }

        var jwtAudience = jwtSection["Audience"];
        if (string.IsNullOrWhiteSpace(jwtAudience))
        {
            throw new Exception("JWT Audience is not configured.");
        }

        var keyBytes = Encoding.UTF8.GetBytes(jwtKey);

        // JWT Auth
        builder.Services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        }).AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = jwtIssuer,
                ValidAudience = jwtAudience,
                IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
                ClockSkew = TimeSpan.FromSeconds(30)
            };
        });

        builder.Services.AddAuthorization();
        builder.Services.AddControllers();
        builder.Services.AddHttpContextAccessor();

        // Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Name = "Authorization",
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header,
                Description = "Enter '{token}'"
            });

            options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", document)] = []
            });
        });

        // Infrastructure (Db + Identity)
        builder.Services.AddInfrastructure(builder.Configuration);

        // JWT service impl from Infrastructure, exposed via Application interface
        builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();

        // Composition Root - Dependency Registration
        builder.Services.AddScoped<ICurrentUser, CurrentUser>();
        builder.Services.AddScoped<IProjectRepository, ProjectRepository>();
        builder.Services.AddScoped<CreateProjectHandler>();
        builder.Services.AddScoped<GetMyProjectHandler>();

        var app = builder.Build();

        // Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseExceptionHandler(errorApp =>
        {
            errorApp.Run(async context =>
            {
                var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;

                context.Response.ContentType = "application/json";

                context.Response.StatusCode = exception switch
                {
                    ArgumentException => StatusCodes.Status400BadRequest,
                    InvalidOperationException => StatusCodes.Status400BadRequest,
                    UnauthorizedAccessException => StatusCodes.Status403Forbidden,
                    _ => StatusCodes.Status500InternalServerError
                };

                await context.Response.WriteAsJsonAsync(new
                {
                    error = exception?.Message ?? "An unexpected error occurred."
                });
            });
        });

        app.UseHttpsRedirection();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapControllers();

        await app.SeedIdentityAsync();

        app.Run();
    }
}