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
                try
                {
                    IMyEntity targetEntity = null;

                    // 1. Try resolving by EntityId
                    if (_dto.EntityId.HasValue && _dto.EntityId.Value != 0)
                    {
                        targetEntity = MyAPIGateway.Entities.GetEntityById(_dto.EntityId.Value);
                    }

                    // 2. Fallback to searching by LogicalId (DisplayName)
                    if (targetEntity == null && !string.IsNullOrEmpty(_dto.LogicalId))
                    {
                        var entities = new HashSet<IMyEntity>();
                        MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);
                        foreach (var ent in entities)
                        {
                            var grid = ent as IMyCubeGrid;
                            if (grid != null)
                            {
                                // Check DisplayName
                                if (string.Equals(grid.DisplayName, _dto.LogicalId, StringComparison.OrdinalIgnoreCase))
                                {
                                    targetEntity = ent;
                                    break;
                                }
                            }
                        }
                    }

                    // 3. Close the entity to despawn it
                    if (targetEntity != null && !targetEntity.Closed)
                    {
                        targetEntity.Close();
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
