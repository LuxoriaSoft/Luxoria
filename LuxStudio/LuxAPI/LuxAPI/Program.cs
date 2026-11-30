using LuxAPI.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using Microsoft.OpenApi.Models;
using LuxAPI.Hubs;
using System.Security.Claims;
using LuxAPI.Services;
using LuxAPI.Services.Interfaces;
using LuxAPI.Services.Messaging;

var builder = WebApplication.CreateBuilder(args);

// Add necessary services
builder.Services.AddHttpClient("DefaultClient"); // Named client

/**
 * ENVIRONMENT VARIABLES
*/
// Database connection string
string DB_DEFAULT_CONNECTION = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new Exception("Database connection string is not set.");
// Frontend URL
string FRONT_URI = builder.Configuration["URI:FrontEnd"]
    ?? throw new Exception("Frontend URL is not set.");

// Backend URL
string BACKEND_URI = builder.Configuration["URI:Backend"]
    ?? throw new Exception("Backend URL is not set.");

// JWT settings
// JWT Key
string JWT_KEY = builder.Configuration["Jwt:Key"]
    ?? throw new Exception("JWT Key is not set.");
// JWT Issuer
string JWT_ISSUER = builder.Configuration["Jwt:Issuer"]
    ?? throw new Exception("JWT Issuer is not set.");
// JWT Audience
string JWT_AUDIENCE = builder.Configuration["Jwt:Audience"]
    ?? throw new Exception("JWT Audience is not set.");

// MinIO settings
string MINIO_ENDPOINT = builder.Configuration["Minio:Endpoint"]
    ?? throw new Exception("MinIO Endpoint is not set.");

string MINIO_ACCESSKEY = builder.Configuration["Minio:AccessKey"]
    ?? throw new Exception("MinIO AccessKey is not set.");

string MINIO_SECRETKEY = builder.Configuration["Minio:SecretKey"]
    ?? throw new Exception("MinIO SecretKey is not set.");

// Check SMTP settings
if (string.IsNullOrEmpty(builder.Configuration["Smtp:Host"]) ||
    string.IsNullOrEmpty(builder.Configuration["Smtp:Port"]) ||
    string.IsNullOrEmpty(builder.Configuration["Smtp:Username"]) ||
    string.IsNullOrEmpty(builder.Configuration["Smtp:Password"]))
{
    throw new Exception("SMTP settings are not properly configured.");
}

// RabbitMQ settings
if (string.IsNullOrEmpty(builder.Configuration["RabbitMQ:Host"]) ||
    string.IsNullOrEmpty(builder.Configuration["RabbitMQ:Username"]) ||
    string.IsNullOrEmpty(builder.Configuration["RabbitMQ:Password"]))
{
    throw new Exception("RabbitMQ settings are not properly configured.");
}
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.Section));

// Add services
builder.Services.AddSingleton<IConfiguration>(builder.Configuration);
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(DB_DEFAULT_CONNECTION));

builder.Services.AddSingleton<IJwtService, JwtService>();
builder.Services.AddSingleton<MinioService>();
builder.Services.AddTransient<EmailService>();

// Messaging (RabbitMQ)
builder.Services.AddSingleton<RabbitMqConnection>();
builder.Services.AddSingleton<IMessagePublisher, RabbitMqPublisher>();
builder.Services.AddScoped<IEmailQueue, EmailQueue>();
builder.Services.AddHostedService<EmailConsumer>();
builder.Services.AddHostedService<NotificationConsumer>();
builder.Services.AddHostedService<PhotoProcessingConsumer>();
builder.Services.AddHostedService<MaintenanceConsumer>();
builder.Services.AddHostedService<CleanupScheduler>();
builder.Services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq");
builder.Services.AddScoped<ActivityLogService>();
builder.Services.AddScoped<AdminOnlyFilter>();
builder.Services.AddHttpContextAccessor();


// Configure JWT Authentication
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JWT_KEY)),
        ValidateIssuer = true,
        ValidIssuer = JWT_ISSUER,
        ValidateAudience = true,
        ValidAudience = JWT_AUDIENCE,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero,
        NameClaimType = ClaimTypes.Email
    };

    options.Events = new JwtBearerEvents
    {
        OnAuthenticationFailed = context =>
        {
            if (context.Exception.GetType() == typeof(SecurityTokenExpiredException))
            {
                context.Response.Headers.Add("Token-Expired", "true");
            }
            return Task.CompletedTask;
        }
    };
});

// Add controllers
builder.Services.AddControllers();

// Add SignalR
builder.Services.AddSignalR();

// Configure CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins(
            // "http://localhost:3000",
            // "http://localhost:5173",
            FRONT_URI
        )
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials();
    });
});

builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "LuxAPI", Version = "v1" });

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Authorization header using the Bearer scheme",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer"
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new string[] { }
        }
    });
});

// Enable OpenAPI
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Run migrations using Microsoft EF
using (var scope = builder.Services.BuildServiceProvider().CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    // Run pending migrations
    dbContext.Database.Migrate();

    // Seed default Client if empty
    if (!dbContext.Clients.Any())
    {
        dbContext.Clients.Add(new LuxAPI.Models.Client
        {
            Id = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            ClientSecret = Guid.NewGuid().ToString("N"),
            RedirectUri = "http://localhost:5001/callback",
            IsDefault = true
        });

        dbContext.SaveChanges();
    }
}


// Configure the HTTP request pipeline
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Disabled for Kubernetes usage ONLY
//app.UseHttpsRedirection();

// Enable CORS
app.UseCors("AllowFrontend");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

// Hub mapping to "/hubs/chat"
// This is where the SignalR hub is registered in the application pipeline
app.MapHub<ChatHub>("/hubs/chat");

app.Run();
