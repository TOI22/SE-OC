using System;
using Newtonsoft.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.Commands;
using SEOC.Shared.Logs;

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
            var logDto = JsonConvert.DeserializeObject<PBLogMsg>(json);

            return new PBLogMainThreadCommand(logDto);
        }

        /// <summary>
        /// Main thread command for processing PB log messages.
        /// </summary>
        private class PBLogMainThreadCommand : MainThreadCommand
        {
            private readonly PBLogMsg _dto;

            public PBLogMainThreadCommand(PBLogMsg dto)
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
