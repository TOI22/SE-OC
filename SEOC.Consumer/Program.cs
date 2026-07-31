using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using System;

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
                    services.AddHttpClient("Loki", client =>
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
