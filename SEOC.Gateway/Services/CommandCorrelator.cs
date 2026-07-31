using NATS.Client.Core;
using NATS.Client.Core;
using System.Collections.Concurrent;
using System.Text.Json;

namespace SEOC.Gateway.Services;

public class CommandCorrelator : BackgroundService
{
    private readonly INatsConnection _nats;
    private readonly ILogger<CommandCorrelator> _logger;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _pendingCommands = new();

    public CommandCorrelator(INatsConnection nats, ILogger<CommandCorrelator> logger)
    {
        _nats = nats;
        _logger = logger;
    }

    public Task<JsonElement> WaitForCommandAsync(string commandId, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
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

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("CommandCorrelator started listening to se.events.grid.*");
        
        await foreach (var msg in _nats.SubscribeAsync<string>("se.events.grid.*", cancellationToken: stoppingToken))
        {
            try
            {
                var eventData = JsonDocument.Parse(msg.Data).RootElement;
                if (eventData.TryGetProperty("command_id", out var cmdIdElement))
                {
                    var commandId = cmdIdElement.GetString();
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
        }
    }

    public override void Dispose()
    {
        _nats.DisposeAsync().AsTask().GetAwaiter().GetResult();
        base.Dispose();
    }
}
