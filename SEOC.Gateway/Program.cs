using System.Text.Json;
using NATS.Client.Core;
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
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// NATS connection
var natsUrl = builder.Configuration["NATS:Url"] ?? "nats://localhost:4222";
builder.Services.AddSingleton<INatsConnection>(sp => 
{
    var nats = new NatsConnection(new NatsOpts { Url = natsUrl });
    nats.ConnectAsync().GetAwaiter().GetResult();
    return nats;
});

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
