using System;
using System.Collections.Generic;
using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.Commands;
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
                }
                catch
                {
                    // Ignore or log
                }
            }
        }
    }
}
