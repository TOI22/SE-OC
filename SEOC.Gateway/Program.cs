using NATS.Client;
using Serilog;
using SEOC.Gateway.Middleware;
using SEOC.Gateway.Services;

var builder = WebApplication.CreateBuilder(args);

// Serilog configuration
Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/seoc-gateway-.log", rollingInterval: RollingInterval.Day)
    .CreateLogger();

builder.Host.UseSerilog();

// Add services
builder.Services.AddControllers().AddNewtonsoftJson();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo { Title = "SEOC Gateway API", Version = "v2" });
    
    c.AddSecurityDefinition("ApiKey", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Description = "API Key authorization using the X-API-KEY header",
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.ApiKey,
        Name = "X-API-KEY",
        In = Microsoft.OpenApi.Models.ParameterLocation.Header,
        Scheme = "ApiKeyScheme"
    });

    c.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
    {
        {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference
                {
                    Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                    Id = "ApiKey"
                },
                In = Microsoft.OpenApi.Models.ParameterLocation.Header
            },
            new List<string>()
        }
    });
});

// NATS connection (sync client, same as plugin uses)
var natsUrl = builder.Configuration["NATS:Url"] ?? "nats://localhost:4222";
var natsOpts = ConnectionFactory.GetDefaultOptions();
natsOpts.Url = natsUrl;
natsOpts.MaxReconnect = -1;
natsOpts.ReconnectWait = 2000;
var natsConnection = new ConnectionFactory().CreateConnection(natsOpts);
builder.Services.AddSingleton<IConnection>(natsConnection);

// Command Correlator service
builder.Services.AddSingleton<CommandCorrelator>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<CommandCorrelator>());

var app = builder.Build();

// Middleware
app.UseMiddleware<ApiKeyMiddleware>();

// Swagger
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();
