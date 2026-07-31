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
    /// Handles run commands for Programmable Blocks.
    /// </summary>
    public class PBRunCommandHandler : ICommandHandler
    {
        private readonly OutboundQueue _outboundQueue;

        public PBRunCommandHandler(OutboundQueue outboundQueue)
        {
            _outboundQueue = outboundQueue ?? throw new ArgumentNullException(nameof(outboundQueue));
        }

        public string SubjectPattern => "seoc.command.pb.run";

        public MainThreadCommand Deserialize(Msg natsMsg)
        {
            var json = System.Text.Encoding.UTF8.GetString(natsMsg.Data);
            var runDto = JsonConvert.DeserializeObject<PBRunCommandDto>(json);

            return new PBRunMainThreadCommand(runDto, _outboundQueue);
        }

        /// <summary>
        /// Main thread command for running a PB.
        /// </summary>
        private class PBRunMainThreadCommand : MainThreadCommand
        {
            private readonly PBRunCommandDto _dto;
            private readonly OutboundQueue _outboundQueue;

            public PBRunMainThreadCommand(PBRunCommandDto dto, OutboundQueue outboundQueue)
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

                    // 3. Execute the Programmable Block script
                    if (targetPb != null)
                    {
                        var ingamePb = targetPb as Sandbox.ModAPI.Ingame.IMyProgrammableBlock;
                        ingamePb?.TryRun(_dto.Argument ?? "");
                    }

                    // Publish run completion event
                    var eventMsg = new GridEventMsg
                    {
                        LogicalId = _dto.LogicalId ?? "",
                        EventType = "pb_run",
                        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        CommandId = _dto.CommandId
                    };
                    var eventJson = JsonConvert.SerializeObject(eventMsg);
                    var eventPayload = System.Text.Encoding.UTF8.GetBytes(eventJson);
                    _outboundQueue.Enqueue("se.events.grid.pb_run", eventPayload);
                }
                catch
                {
                    // Ignore or log
                }
            }
        }
    }
}
