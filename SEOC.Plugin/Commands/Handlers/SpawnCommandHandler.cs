using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Plugin.Infrastructure;
using SEOC.Shared.Commands;
using SEOC.Shared.Events;
using Sandbox.ModAPI;
using VRage;
using VRage.ObjectBuilders;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;
using Sandbox.Game.Entities;

namespace SEOC.Plugin.Commands.Handlers
{
    /// <summary>
    /// Handles spawn commands from NATS.
    /// </summary>
    public class SpawnCommandHandler : ICommandHandler
    {
        private readonly OutboundQueue _outboundQueue;

        public SpawnCommandHandler(OutboundQueue outboundQueue)
        {
            _outboundQueue = outboundQueue ?? throw new ArgumentNullException(nameof(outboundQueue));
        }

        public string SubjectPattern => "seoc.command.spawn";

        public MainThreadCommand Deserialize(Msg natsMsg)
        {
            var json = Encoding.UTF8.GetString(natsMsg.Data);
            PluginLogger.Info($"SpawnCommandHandler.Deserialize: {json.Substring(0, Math.Min(200, json.Length))}...");
            var spawnDto = JsonConvert.DeserializeObject<SpawnCommandDto>(json);
            PluginLogger.Info($"  Blueprint: {spawnDto.Blueprint}, DisplayName: {spawnDto.DisplayName}, CommandId: {spawnDto.CommandId}");

            return new SpawnMainThreadCommand(spawnDto, _outboundQueue);
        }

        private class SpawnMainThreadCommand : MainThreadCommand
        {
            private readonly SpawnCommandDto _dto;
            private readonly OutboundQueue _outboundQueue;
            private static readonly object _serializeLock = new object();

            public SpawnMainThreadCommand(SpawnCommandDto dto, OutboundQueue outboundQueue)
            {
                _dto = dto;
                _outboundQueue = outboundQueue;
            }

            public override void Execute()
            {
                try
                {
                    PluginLogger.Info($"SpawnMainThreadCommand.Execute: blueprint={_dto.Blueprint}, hasData={!string.IsNullOrEmpty(_dto.BlueprintData)}");

                    // 1. Deserialize blueprint XML
                    MyObjectBuilder_Definitions definitions;
                    lock (_serializeLock)
                    {
                        if (!string.IsNullOrEmpty(_dto.BlueprintData))
                        {
                            PluginLogger.Info("  Deserializing from BlueprintData (network)...");
                            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(_dto.BlueprintData)))
                            {
                                VRage.ObjectBuilders.Private.MyObjectBuilderSerializerKeen.DeserializeXML(
                                    stream, out MyObjectBuilder_Base obj, typeof(MyObjectBuilder_Definitions));
                                definitions = obj as MyObjectBuilder_Definitions;
                            }
                        }
                        else
                        {
                            var blueprintsDir = Path.Combine(
                                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                "SpaceEngineers", "Blueprints", "local", _dto.Blueprint);
                            var bpFile = Path.Combine(blueprintsDir, "bp.sbc");
                            PluginLogger.Info($"  Looking for blueprint at: {bpFile}");

                            if (!File.Exists(bpFile))
                            {
                                bpFile = _dto.Blueprint;
                                PluginLogger.Info($"  Retrying with raw path: {bpFile}");
                                if (!File.Exists(bpFile))
                                {
                                    PluginLogger.Error($"  Blueprint file NOT FOUND: {_dto.Blueprint}");
                                    return;
                                }
                            }

                            PluginLogger.Info($"  Reading blueprint from disk: {bpFile}");
                            using (var stream = File.OpenRead(bpFile))
                            {
                                VRage.ObjectBuilders.Private.MyObjectBuilderSerializerKeen.DeserializeXML(
                                    stream, out MyObjectBuilder_Base obj, typeof(MyObjectBuilder_Definitions));
                                definitions = obj as MyObjectBuilder_Definitions;
                            }
                        }
                    }

                    if (definitions?.ShipBlueprints == null || definitions.ShipBlueprints.Length == 0)
                    {
                        PluginLogger.Error("  ShipBlueprints is null or empty");
                        return;
                    }

                    var shipBp = definitions.ShipBlueprints[0];
                    if (shipBp.CubeGrids == null || shipBp.CubeGrids.Length == 0)
                    {
                        PluginLogger.Error("  CubeGrids is null or empty");
                        return;
                    }

                    PluginLogger.Info($"  ShipBp has {shipBp.CubeGrids.Length} grids");

                    var gridBuilders = new List<MyObjectBuilder_CubeGrid>();
                    foreach (var g in shipBp.CubeGrids)
                    {
                        if (g is MyObjectBuilder_CubeGrid cg)
                            gridBuilders.Add(cg);
                    }

                    // 2. Remap
                    MyAPIGateway.Entities.RemapObjectBuilderCollection(gridBuilders);
                    PluginLogger.Info("  Entities remapped");

                    // 3. Configure positions & spawn
                    var offset = new Vector3D(_dto.Position.X, _dto.Position.Y, _dto.Position.Z);
                    var forward = _dto.Orientation != null
                        ? new Vector3D(_dto.Orientation.Forward.X, _dto.Orientation.Forward.Y, _dto.Orientation.Forward.Z)
                        : Vector3D.Forward;
                    var up = _dto.Orientation != null
                        ? new Vector3D(_dto.Orientation.Up.X, _dto.Orientation.Up.Y, _dto.Orientation.Up.Z)
                        : Vector3D.Up;

                    forward.Normalize();
                    up.Normalize();

                    string displayName = _dto.DisplayName;
                    long firstEntityId = 0;

                    foreach (var gb in gridBuilders)
                    {
                        gb.CreatePhysics = true;
                        gb.Editable = true;
                        gb.DestructibleBlocks = true;

                        var po = gb.PositionAndOrientation;
                        MatrixD m;
                        if (po.HasValue)
                        {
                            var localPos = po.Value.Position;
                            var rotation = MatrixD.CreateWorld(Vector3D.Zero, forward, up);
                            var rotatedPos = Vector3D.Transform(localPos, rotation);
                            m = MatrixD.CreateWorld(rotatedPos + offset, forward, up);
                        }
                        else
                        {
                            m = MatrixD.CreateWorld(offset, forward, up);
                        }
                        gb.PositionAndOrientation = new MyPositionAndOrientation(m);

                        var ent = MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(gb);
                        if (ent is MyCubeGrid grid && !string.IsNullOrEmpty(displayName))
                        {
                            grid.DisplayName = displayName;
                            displayName = null;
                        }
                        if (firstEntityId == 0 && ent is MyCubeGrid firstGrid)
                        {
                            firstEntityId = firstGrid.EntityId;
                        }

                        PluginLogger.Info($"  Spawned entity: {ent?.GetType().Name} ID={ent?.EntityId}");
                    }

                    // 4. Publish completion event
                    var eventMsg = new GridEventMsg
                    {
                        LogicalId = _dto.DisplayName ?? _dto.Blueprint,
                        EntityId = firstEntityId,
                        EventType = "spawned",
                        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        CommandId = _dto.CommandId,
                        Metadata = new GridEventMetadata
                        {
                            Blueprint = _dto.Blueprint,
                            DisplayName = _dto.DisplayName
                        }
                    };
                    var eventJson = JsonConvert.SerializeObject(eventMsg);
                    var eventPayload = Encoding.UTF8.GetBytes(eventJson);
                    _outboundQueue.Enqueue("se.events.grid.spawned", eventPayload);
                    PluginLogger.Info($"  Published spawn event to se.events.grid.spawned. CommandId={_dto.CommandId}");
                }
                catch (Exception ex)
                {
                    PluginLogger.Error($"SpawnMainThreadCommand.Execute FAILED for {_dto.Blueprint}", ex);
                }
            }
        }
    }
}
