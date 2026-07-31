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
    /// Handles despawn commands from NATS.
    /// </summary>
    public class DespawnCommandHandler : ICommandHandler
    {
        private readonly OutboundQueue _outboundQueue;

        public DespawnCommandHandler(OutboundQueue outboundQueue)
        {
            _outboundQueue = outboundQueue ?? throw new ArgumentNullException(nameof(outboundQueue));
        }

        public string SubjectPattern => "seoc.command.despawn";

        public MainThreadCommand Deserialize(Msg natsMsg)
        {
            var json = System.Text.Encoding.UTF8.GetString(natsMsg.Data);
            var despawnDto = JsonConvert.DeserializeObject<DespawnCommandDto>(json);

            return new DespawnMainThreadCommand(despawnDto, _outboundQueue);
        }

        /// <summary>
        /// Main thread command for despawning a grid.
        /// </summary>
        private class DespawnMainThreadCommand : MainThreadCommand
        {
            private readonly DespawnCommandDto _dto;
            private readonly OutboundQueue _outboundQueue;

            public DespawnMainThreadCommand(DespawnCommandDto dto, OutboundQueue outboundQueue)
            {
                _dto = dto;
                _outboundQueue = outboundQueue;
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
                        if (targetEntity is IMyCubeGrid grid)
                        {
                            var group = new List<IMyCubeGrid>();
                            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Logical, group);
                            
                            foreach (var g in group)
                            {
                                if (g != null && !g.Closed)
                                {
                                    g.Close();
                                }
                            }
                        }
                        else
                        {
                            targetEntity.Close();
                        }
                    }

                    // Publish despawn completion event
                    var eventMsg = new GridEventMsg
                    {
                        LogicalId = _dto.LogicalId ?? $"entity-{(_dto.EntityId ?? 0)}",
                        EntityId = _dto.EntityId ?? 0,
                        EventType = "despawned",
                        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        CommandId = _dto.CommandId
                    };
                    var eventJson = JsonConvert.SerializeObject(eventMsg);
                    var eventPayload = System.Text.Encoding.UTF8.GetBytes(eventJson);
                    _outboundQueue.Enqueue("se.events.grid.despawned", eventPayload);
                }
                catch
                {
                    // Ignore or log
                }
            }
        }
    }
}
