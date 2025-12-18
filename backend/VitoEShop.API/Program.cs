using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Driver;
using Scalar.AspNetCore;            // ? Scalar UI
using Microsoft.AspNetCore.OpenApi; // ? Built-in OpenAPI (.NET 9/10)
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using VitoEShop.API.Data;
using VitoEShop.API.Options;
using System.Security.Authentication;
using MongoDB.Driver.Core.Configuration;
using VitoEShop.API.Services;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

// 1?? Options
builder.Services.Configure<JwtOptions>(configuration.GetSection("Jwt"));
builder.Services.Configure<MongoOptions>(configuration.GetSection("Mongo"));

// 2?? CORS
var origins = configuration.GetSection("Cors:Origins").Get<string[]>() ??
    new[] { "http://localhost:3000", "http://localhost:4000",
            "https://localhost:3000", "https://localhost:4000" };

builder.Services.AddCors(options =>
{
    options.AddPolicy("AppCors", policy =>
    {
        policy.WithOrigins(origins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials()
              .WithExposedHeaders("Location", "X-Total-Count");
    });
});

// 3?? Database
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(configuration.GetConnectionString("SqlServer")));

// 3.5? Email
builder.Services.AddSingleton<IEmailSender, ConsoleEmailSender>();

// 4?? Authentication (JWT d?c t? cookie 'vito_access_token')
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        var jwt = configuration.GetSection("Jwt").Get<JwtOptions>()
                  ?? throw new InvalidOperationException("JWT settings are missing.");

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(
                                          Encoding.UTF8.GetBytes(jwt.SigningKey))
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var token = context.Request.Cookies["vito_access_token"];
                if (!string.IsNullOrWhiteSpace(token))
                    context.Token = token;
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();

// 5?? Mongo
builder.Services.AddSingleton<IMongoClient>(sp =>
{
    var opt = sp.GetRequiredService<IOptions<MongoOptions>>().Value;
    var settings = MongoClientSettings.FromConnectionString(opt.ConnectionString);
    settings.SslSettings = new SslSettings
    {
        EnabledSslProtocols = SslProtocols.Tls12
        // For troubleshooting only: log the cert and validation result.
        // RemoteCertificateValidationCallback = (sender, cert, chain, errors) => {
        //     // log cert.Subject, cert.Issuer and 'errors'
        //     return errors == System.Net.Security.SslPolicyErrors.None;
        // }
    };
    return new MongoClient(settings);
});
builder.Services.AddSingleton<IMongoDatabase>(sp =>
{
    var opt = sp.GetRequiredService<IOptions<MongoOptions>>().Value;
    var client = sp.GetRequiredService<IMongoClient>();
    return client.GetDatabase(opt.Database);
});
builder.Services.AddSingleton<BlogService>();

// 6?? Controllers + JSON camelCase + enum string
builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

// 7?? Built-in OpenAPI (native)
builder.Services.AddOpenApi();  // ? sinh /openapi/v1.json

var app = builder.Build();

// 8?? API reference (exposed according to config)
var scalarUiEnabled = configuration.GetValue("Scalar:Enabled", app.Environment.IsDevelopment());
var redirectRootToScalar = configuration.GetValue("Scalar:RedirectRoot", true);

if (scalarUiEnabled)
{
    app.MapOpenApi(); // JSON spec -> /openapi/v1.json

    app.MapScalarApiReference(options =>
    {
        options.WithTitle("Vito E-Shop API");
        options.WithTheme(ScalarTheme.DeepSpace);
    });

    if (redirectRootToScalar)
    {
        app.MapGet("/", () => Results.LocalRedirect("/scalar"));
    }
}

// 9?? Pipeline
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseCors("AppCors");
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

