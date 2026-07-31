using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.Commands;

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
