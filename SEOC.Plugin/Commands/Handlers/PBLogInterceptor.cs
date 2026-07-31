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
