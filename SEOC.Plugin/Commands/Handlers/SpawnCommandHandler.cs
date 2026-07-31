using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using NATS.Client;
using SEOC.Plugin.Commands;
using SEOC.Shared.Commands;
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
        public string SubjectPattern => "seoc.command.spawn";

        public MainThreadCommand Deserialize(Msg natsMsg)
        {
            var json = System.Text.Encoding.UTF8.GetString(natsMsg.Data);
            var spawnDto = JsonSerializer.Deserialize<SpawnCommandDto>(json);

            return new SpawnMainThreadCommand(spawnDto);
        }

        /// <summary>
        /// Main thread command for spawning a grid.
        /// </summary>
        private class SpawnMainThreadCommand : MainThreadCommand
        {
            private readonly SpawnCommandDto _dto;
            private static readonly object _serializeLock = new object();

            public SpawnMainThreadCommand(SpawnCommandDto dto)
            {
                _dto = dto;
            }

            public override void Execute()
            {
                try
                {
                    // 1. Locate the blueprint folder
                    var blueprintsDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "SpaceEngineers", "Blueprints", "local", _dto.Blueprint);
                    var bpFile = Path.Combine(blueprintsDir, "bp.sbc");

                    if (!File.Exists(bpFile))
                    {
                        bpFile = _dto.Blueprint;
                        if (!File.Exists(bpFile))
                        {
                            return; // Silent fail or log
                        }
                    }

                    // 2. Deserialize blueprint XML using Keen's serializer
                    MyObjectBuilder_Definitions definitions;
                    lock (_serializeLock)
                    {
                        using (var stream = File.OpenRead(bpFile))
                        {
                            VRage.ObjectBuilders.Private.MyObjectBuilderSerializerKeen.DeserializeXML(
                                stream, out MyObjectBuilder_Base obj, typeof(MyObjectBuilder_Definitions));
                            definitions = obj as MyObjectBuilder_Definitions;
                        }
                    }

                    if (definitions?.ShipBlueprints == null || definitions.ShipBlueprints.Length == 0)
                        return;

                    var shipBp = definitions.ShipBlueprints[0];
                    if (shipBp.CubeGrids == null || shipBp.CubeGrids.Length == 0)
                        return;

                    var gridBuilders = new List<MyObjectBuilder_CubeGrid>();
                    foreach (var g in shipBp.CubeGrids)
                    {
                        if (g is MyObjectBuilder_CubeGrid cg)
                        {
                            gridBuilders.Add(cg);
                        }
                    }

                    // 3. Remap object builder entity IDs to prevent conflicts
                    MyAPIGateway.Entities.RemapObjectBuilderCollection(gridBuilders);

                    // 4. Configure positions & orientation, then spawn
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
                            displayName = null; // Only rename first grid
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
