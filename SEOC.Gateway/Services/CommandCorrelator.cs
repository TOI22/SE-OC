using NATS.Client;
using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;

namespace SEOC.Gateway.Services;

public class CommandCorrelator : BackgroundService
{
    private readonly IConnection _nats;
    private readonly ILogger<CommandCorrelator> _logger;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JObject>> _pendingCommands = new();
    private IAsyncSubscription? _subscription;

    public CommandCorrelator(IConnection nats, ILogger<CommandCorrelator> logger)
    {
        _nats = nats;
        _logger = logger;
    }

    public Task<JObject> WaitForCommandAsync(string commandId, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<JObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_pendingCommands.TryAdd(commandId, tcs))
        {
            _ = tcs.Task.WaitAsync(timeout).ContinueWith(t =>
            {
                _pendingCommands.TryRemove(commandId, out _);
            });
            return tcs.Task.WaitAsync(timeout);
        }
        throw new InvalidOperationException($"Command {commandId} already exists");
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("CommandCorrelator started listening to se.events.grid.*");

        _subscription = _nats.SubscribeAsync("se.events.grid.*");
        _subscription.MessageHandler += (sender, args) =>
        {
            if (stoppingToken.IsCancellationRequested) return;

            try
            {
                var json = System.Text.Encoding.UTF8.GetString(args.Message.Data);
                var eventData = JObject.Parse(json);
                if (eventData.TryGetValue("command_id", StringComparison.OrdinalIgnoreCase, out var cmdIdToken))
                {
                    var commandId = cmdIdToken.ToString();
                    if (!string.IsNullOrEmpty(commandId) && _pendingCommands.TryRemove(commandId, out var tcs))
                    {
                        tcs.TrySetResult(eventData);
                        _logger.LogInformation("Resolved command {CommandId}", commandId);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing NATS event");
            }
        };
        _subscription.Start();

        return Task.CompletedTask;
    }

    public override void Dispose()
    {
        _subscription?.Unsubscribe();
        _subscription?.Dispose();
        _nats?.Dispose();
        base.Dispose();
    }
}
