using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.Commands;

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
