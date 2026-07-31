$basePath = "d:\repos\SE.Plugins\TOI22\SE-OC\SEOC.Plugin"

# Create directories if they don't exist
$commandsDir = Join-Path $basePath "Commands"
$handlersDir = Join-Path $basePath "Commands\Handlers"

if (-not (Test-Path $commandsDir)) {
    New-Item -ItemType Directory -Path $commandsDir -Force | Out-Null
}

if (-not (Test-Path $handlersDir)) {
    New-Item -ItemType Directory -Path $handlersDir -Force | Out-Null
}

# 1. Commands/MainThreadCommand.cs
$mainThreadCommand = @"
using System;

namespace SEOC.Plugin.Commands
{
    /// <summary>
    /// Abstract base class for commands that need to be executed on the main thread.
    /// </summary>
    public abstract class MainThreadCommand
    {
        /// <summary>
        /// Executes this command on the main game thread.
        /// </summary>
        public abstract void Execute();
    }
}
"@
$mainThreadCommand | Out-File -FilePath (Join-Path $commandsDir "MainThreadCommand.cs") -Encoding UTF8

# 2. Commands/ICommandHandler.cs
$iCommandHandler = @"
using NATS.Client;

namespace SEOC.Plugin.Commands
{
    /// <summary>
    /// Interface for NATS command handlers.
    /// </summary>
    public interface ICommandHandler
    {
        /// <summary>
        /// The NATS subject pattern this handler subscribes to.
        /// Supports wildcards: * (single token) and > (multi token).
        /// </summary>
        string SubjectPattern { get; }

        /// <summary>
        /// Deserializes the NATS message payload into a MainThreadCommand.
        /// </summary>
        /// <param name="natsMsg">The NATS message containing serialized data.</param>
        /// <returns>A MainThreadCommand to be queued for main thread execution.</returns>
        MainThreadCommand Deserialize(Msg natsMsg);
    }
}
"@
$iCommandHandler | Out-File -FilePath (Join-Path $commandsDir "ICommandHandler.cs") -Encoding UTF8

# 3. Nats/NatsCommandSubscriber.cs
$natsCommandSubscriber = @"
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NATS.Client;
using SEOC.Plugin.Commands;

namespace SEOC.Plugin.Nats
{
    /// <summary>
    /// Subscribes to NATS subjects, maps incoming messages to handlers,
    /// and queues MainThreadCommands for execution on the game main thread.
    /// </summary>
    public class NatsCommandSubscriber : IDisposable
    {
        private readonly IConnection _natsConnection;
        private readonly IEnumerable<ICommandHandler> _handlers;
        private readonly ConcurrentQueue<MainThreadCommand> _mainThreadQueue;
        private readonly List<IAsyncSubscription> _subscriptions = new List<IAsyncSubscription>();

        public NatsCommandSubscriber(
            IConnection natsConnection,
            IEnumerable<ICommandHandler> handlers,
            ConcurrentQueue<MainThreadCommand> mainThreadQueue)
        {
            _natsConnection = natsConnection ?? throw new ArgumentNullException(nameof(natsConnection));
            _handlers = handlers ?? throw new ArgumentNullException(nameof(handlers));
            _mainThreadQueue = mainThreadQueue ?? throw new ArgumentNullException(nameof(mainThreadQueue));
        }

        /// <summary>
        /// Starts subscribing to all handler subject patterns.
        /// </summary>
        public void Start()
        {
            foreach (var handler in _handlers)
            {
                if (string.IsNullOrWhiteSpace(handler.SubjectPattern))
                {
                    continue;
                }

                var subscription = _natsConnection.SubscribeAsync(
                    handler.SubjectPattern,
                    (sender, args) => HandleMessage(handler, args.Message));

                _subscriptions.Add(subscription);
            }
        }

        private void HandleMessage(ICommandHandler handler, Msg msg)
        {
            try
            {
                var command = handler.Deserialize(msg);
                if (command != null)
                {
                    _mainThreadQueue.Enqueue(command);
                }
            }
            catch (Exception ex)
            {
                // Log or handle deserialization errors appropriately
                System.Diagnostics.Debug.WriteLine($"Error handling NATS message: {ex.Message}");
            }
        }

        public void Dispose()
        {
            foreach (var subscription in _subscriptions)
            {
                subscription?.Unsubscribe();
            }
            _subscriptions.Clear();
        }
    }
}
"@
$natsDir = Join-Path $basePath "Nats"
if (-not (Test-Path $natsDir)) {
    New-Item -ItemType Directory -Path $natsDir -Force | Out-Null
}
$natsCommandSubscriber | Out-File -FilePath (Join-Path $natsDir "NatsCommandSubscriber.cs") -Encoding UTF8

# 4. Commands/Handlers/SpawnCommandHandler.cs
$spawnCommandHandler = @"
using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.DTOs;

namespace SEOC.Plugin.Commands.Handlers
{
    /// <summary>
    /// Handles spawn commands from NATS.
    /// </summary>
    public class SpawnCommandHandler : ICommandHandler
    {
        public string SubjectPattern => "seoc.command.spawn";

        public MainThreadCommand Deserialize(Msg natsMsg)
        {
            var json = System.Text.Encoding.UTF8.GetString(natsMsg.Data);
            var spawnDto = JsonSerializer.Deserialize<SpawnCommandDto>(json);

            return new SpawnMainThreadCommand(spawnDto);
        }

        /// <summary>
        /// Main thread command for spawning a grid.
        /// </summary>
        private class SpawnMainThreadCommand : MainThreadCommand
        {
            private readonly SpawnCommandDto _dto;

            public SpawnMainThreadCommand(SpawnCommandDto dto)
            {
                _dto = dto;
            }

            public override void Execute()
            {
                // TODO: Implement grid spawning logic using MyAPIGateway
                // Example: MyAPIGateway.CubeBlocks.CreateGrid(_dto.GridName, _dto.Position, _dto.Offset);
            }
        }
    }
}
"@
$spawnCommandHandler | Out-File -FilePath (Join-Path $handlersDir "SpawnCommandHandler.cs") -Encoding UTF8

# 5. Commands/Handlers/DespawnCommandHandler.cs
$despawnCommandHandler = @"
using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.DTOs;

namespace SEOC.Plugin.Commands.Handlers
{
    /// <summary>
    /// Handles despawn commands from NATS.
    /// </summary>
    public class DespawnCommandHandler : ICommandHandler
    {
        public string SubjectPattern => "seoc.command.despawn";

        public MainThreadCommand Deserialize(Msg natsMsg)
        {
            var json = System.Text.Encoding.UTF8.GetString(natsMsg.Data);
            var despawnDto = JsonSerializer.Deserialize<DespawnCommandDto>(json);

            return new DespawnMainThreadCommand(despawnDto);
        }

        /// <summary>
        /// Main thread command for despawning a grid.
        /// </summary>
        private class DespawnMainThreadCommand : MainThreadCommand
        {
            private readonly DespawnCommandDto _dto;

            public DespawnMainThreadCommand(DespawnCommandDto dto)
            {
                _dto = dto;
            }

            public override void Execute()
            {
                // TODO: Implement grid despawning logic using MyAPIGateway
                // Example: MyAPIGateway.CubeBlocks.RemoveGrid(_dto.GridEntityId);
            }
        }
    }
}
"@
$despawnCommandHandler | Out-File -FilePath (Join-Path $handlersDir "DespawnCommandHandler.cs") -Encoding UTF8

# 6. Commands/Handlers/PBLogInterceptor.cs
$pbLogInterceptor = @"
using System;
using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.DTOs;

namespace SEOC.Plugin.Commands.Handlers
{
    /// <summary>
    /// Intercepts log messages from Programmable Blocks and routes them via NATS.
    /// </summary>
    public class PBLogInterceptor : ICommandHandler
    {
        public string SubjectPattern => "seoc.pb.log";

        public MainThreadCommand Deserialize(Msg natsMsg)
        {
            var json = System.Text.Encoding.UTF8.GetString(natsMsg.Data);
            var logDto = JsonSerializer.Deserialize<PBLogCommandDto>(json);

            return new PBLogMainThreadCommand(logDto);
        }

        /// <summary>
        /// Main thread command for processing PB log messages.
        /// </summary>
        private class PBLogMainThreadCommand : MainThreadCommand
        {
            private readonly PBLogCommandDto _dto;

            public PBLogMainThreadCommand(PBLogCommandDto dto)
            {
                _dto = dto;
            }

            public override void Execute()
            {
                // TODO: Implement log forwarding logic
                // This could forward to external systems or update in-game displays
            }
        }
    }
}
"@
$pbLogInterceptor | Out-File -FilePath (Join-Path $handlersDir "PBLogInterceptor.cs") -Encoding UTF8

# 7. Commands/Handlers/PBInjectCommandHandler.cs
$pbInjectCommandHandler = @"
using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.DTOs;

namespace SEOC.Plugin.Commands.Handlers
{
    /// <summary>
    /// Handles code injection commands into Programmable Blocks.
    /// </summary>
    public class PBInjectCommandHandler : ICommandHandler
    {
        public string SubjectPattern => "seoc.command.pb.inject";

        public MainThreadCommand Deserialize(Msg natsMsg)
        {
            var json = System.Text.Encoding.UTF8.GetString(natsMsg.Data);
            var injectDto = JsonSerializer.Deserialize<PBInjectCommandDto>(json);

            return new PBInjectMainThreadCommand(injectDto);
        }

        /// <summary>
        /// Main thread command for injecting code into a PB.
        /// </summary>
        private class PBInjectMainThreadCommand : MainThreadCommand
        {
            private readonly PBInjectCommandDto _dto;

            public PBInjectMainThreadCommand(PBInjectCommandDto dto)
            {
                _dto = dto;
            }

            public override void Execute()
            {
                // TODO: Implement PB code injection logic
                // Example: Find PB block and set its program code
            }
        }
    }
}
"@
$pbInjectCommandHandler | Out-File -FilePath (Join-Path $handlersDir "PBInjectCommandHandler.cs") -Encoding UTF8

# 8. Commands/Handlers/PBRunCommandHandler.cs
$pbRunCommandHandler = @"
using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.DTOs;

namespace SEOC.Plugin.Commands.Handlers
{
    /// <summary>
    /// Handles run commands for Programmable Blocks.
    /// </summary>
    public class PBRunCommandHandler : ICommandHandler
    {
        public string SubjectPattern => "seoc.command.pb.run";

        public MainThreadCommand Deserialize(Msg natsMsg)
        {
            var json = System.Text.Encoding.UTF8.GetString(natsMsg.Data);
            var runDto = JsonSerializer.Deserialize<PBRunCommandDto>(json);

            return new PBRunMainThreadCommand(runDto);
        }

        /// <summary>
        /// Main thread command for running a PB.
        /// </summary>
        private class PBRunMainThreadCommand : MainThreadCommand
        {
            private readonly PBRunCommandDto _dto;

            public PBRunMainThreadCommand(PBRunCommandDto dto)
            {
                _dto = dto;
            }

            public override void Execute()
            {
                // TODO: Implement PB run/execute logic
                // Example: Find PB block and call Run() or RunWithArguments()
            }
        }
    }
}
"@
$pbRunCommandHandler | Out-File -FilePath (Join-Path $handlersDir "PBRunCommandHandler.cs") -Encoding UTF8

Write-Host "Phase 3 C# files generated successfully in: $basePath"
