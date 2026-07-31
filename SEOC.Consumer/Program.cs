using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Serilog;
using System;
using NATS.Client.Core;

namespace SEOC.Consumer
{
    public class Program
    {
        public static void Main(string[] args)
        {
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .WriteTo.Console()
                .CreateLogger();

            try
            {
                Log.Information("Starting SEOC.Consumer host");
                CreateHostBuilder(args).Build().Run();
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "Host terminated unexpectedly");
            }
            finally
            {
                Log.CloseAndFlush();
            }
        }

        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                .UseSerilog()
                .ConfigureServices((hostContext, services) =>
                {
                    var config = hostContext.Configuration;
                    
                    var natsUrl = config.GetConnectionString("Nats") ?? "nats://localhost:4222";
                    services.AddSingleton<NatsConnection>(sp =>
                    {
                        var opts = NatsOpts.Default with { Url = natsUrl };
                        var conn = new NatsConnection(opts);
                        // Under NATS.Client.Core v2, connection is established on demand or via ConnectAsync.
                        // We will return the connection and let the worker use it.
                        return conn;
                    });

                    services.AddHttpClient("LokiClient", client =>
                    {
                        client.BaseAddress = new Uri(config["LokiUrl"] ?? "http://localhost:3100/");
                    });
                    
                    services.AddSingleton<TimescaleWriter>();
                    services.AddSingleton<BatchBuffer>();
                    services.AddHostedService<TelemetryConsumerWorker>();
                    services.AddHostedService<LokiLogForwarderWorker>();
                });
    }
}
