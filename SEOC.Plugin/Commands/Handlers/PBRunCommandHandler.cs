using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.Commands;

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
