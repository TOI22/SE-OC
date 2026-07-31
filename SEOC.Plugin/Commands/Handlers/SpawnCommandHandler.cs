using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.Commands;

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
