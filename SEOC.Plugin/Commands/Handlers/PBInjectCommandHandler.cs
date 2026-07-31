using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Plugin.Infrastructure;
using SEOC.Shared.Commands;
using SEOC.Shared.Events;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRage.Game.ModAPI;
using Sandbox.Game.Entities;

namespace SEOC.Plugin.Commands.Handlers
{
    /// <summary>
    /// Handles code injection commands into Programmable Blocks.
    /// </summary>
    public class PBInjectCommandHandler : ICommandHandler
    {
        private readonly OutboundQueue _outboundQueue;

        public PBInjectCommandHandler(OutboundQueue outboundQueue)
        {
            _outboundQueue = outboundQueue ?? throw new ArgumentNullException(nameof(outboundQueue));
        }

        public string SubjectPattern => "seoc.command.pb.inject";

        public MainThreadCommand Deserialize(Msg natsMsg)
        {
            var json = System.Text.Encoding.UTF8.GetString(natsMsg.Data);
            var injectDto = JsonConvert.DeserializeObject<PBInjectCommandDto>(json);

            return new PBInjectMainThreadCommand(injectDto, _outboundQueue);
        }

        /// <summary>
        /// Main thread command for injecting code into a PB.
        /// </summary>
        private class PBInjectMainThreadCommand : MainThreadCommand
        {
            private readonly PBInjectCommandDto _dto;
            private readonly OutboundQueue _outboundQueue;

            public PBInjectMainThreadCommand(PBInjectCommandDto dto, OutboundQueue outboundQueue)
            {
                _dto = dto;
                _outboundQueue = outboundQueue;
            }

            public override void Execute()
            {
                try
                {
                    IMyCubeGrid targetGrid = null;

                    // 1. Resolve target grid by LogicalId/DisplayName
                    if (!string.IsNullOrEmpty(_dto.LogicalId))
                    {
                        var entities = new HashSet<IMyEntity>();
                        MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);
                        foreach (var ent in entities)
                        {
                            var grid = ent as IMyCubeGrid;
                            if (grid != null)
                            {
                                if (string.Equals(grid.DisplayName, _dto.LogicalId, StringComparison.OrdinalIgnoreCase))
                                {
                                    targetGrid = grid;
                                    break;
                                }
                            }
                        }
                    }

                    if (targetGrid == null)
                        return;

                    // 2. Find the Programmable Block on the grid
                    var blocks = new List<IMySlimBlock>();
                    targetGrid.GetBlocks(blocks, null);

                    Sandbox.ModAPI.IMyProgrammableBlock targetPb = null;

                    foreach (var slim in blocks)
                    {
                        if (slim?.FatBlock is Sandbox.ModAPI.IMyProgrammableBlock pb)
                        {
                            if (!string.IsNullOrEmpty(_dto.PBBlockName))
                            {
                                var terminalBlock = pb as Sandbox.ModAPI.Ingame.IMyTerminalBlock;
                                if (terminalBlock != null && string.Equals(terminalBlock.CustomName, _dto.PBBlockName, StringComparison.OrdinalIgnoreCase))
                                {
                                    targetPb = pb;
                                    break;
                                }
                            }
                            else
                            {
                                targetPb = pb; // Fallback to first PB
                                break;
                            }
                        }
                    }

                    // 3. Inject code and auto-run if requested
                    if (targetPb != null)
                    {
                        targetPb.ProgramData = _dto.Code;
                        
                        if (_dto.AutoRun)
                        {
                            var ingamePb = targetPb as Sandbox.ModAPI.Ingame.IMyProgrammableBlock;
                            ingamePb?.TryRun(_dto.RunArgument ?? "");
                        }
                    }

                    // Publish inject completion event
                    var eventMsg = new GridEventMsg
                    {
                        LogicalId = _dto.LogicalId ?? "",
                        EventType = "pb_injected",
                        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        CommandId = _dto.CommandId
                    };
                    var eventJson = JsonConvert.SerializeObject(eventMsg);
                    var eventPayload = System.Text.Encoding.UTF8.GetBytes(eventJson);
                    _outboundQueue.Enqueue("se.events.grid.pb_injected", eventPayload);
                }
                catch
                {
                    // Ignore or log
                }
            }
        }
    }
}
