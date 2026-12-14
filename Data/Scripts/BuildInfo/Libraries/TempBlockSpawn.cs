using System;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRageMath;

namespace Digi
{
    public class TempBlockSpawn
    {
        public static void Spawn(MyCubeBlockDefinition def, bool deleteGridOnSpawn = true,
            Action<IMySlimBlock> callback = null, Action error = null,
            Action<MyObjectBuilder_CubeBlock> editBlockOB = null, Action<MyObjectBuilder_CubeGrid> editGridOB = null)
        {
            new TempBlockSpawn(def, deleteGridOnSpawn, callback, error, editBlockOB, editGridOB);
        }

        readonly bool DeleteGrid;
        readonly MyCubeBlockDefinition BlockDef;
        readonly Action<IMySlimBlock> Callback;
        readonly Action Error;

        TempBlockSpawn(MyCubeBlockDefinition def, bool deleteGridOnSpawn = true,
            Action<IMySlimBlock> callback = null, Action error = null,
            Action<MyObjectBuilder_CubeBlock> editBlockOB = null, Action<MyObjectBuilder_CubeGrid> editGridOB = null)
        {
            BlockDef = def;
            DeleteGrid = deleteGridOnSpawn;
            Callback = callback;
            Error = error;

            Log.Info($"Temp block spawned for {def.Id}");

            MatrixD camMatrix = MyAPIGateway.Session.Camera.WorldMatrix;
            Vector3D spawnPos = camMatrix.Translation + camMatrix.Backward * 100;

            MyObjectBuilder_CubeBlock blockOB = (MyObjectBuilder_CubeBlock)MyObjectBuilderSerializer.CreateNewObject(def.Id);
            blockOB.EntityId = 0;
            blockOB.Min = Vector3I.Zero;

            editBlockOB?.Invoke(blockOB);

            MyObjectBuilder_CubeGrid gridOB = MyObjectBuilderSerializer.CreateNewObject<MyObjectBuilder_CubeGrid>();
            gridOB.EntityId = 0;
            gridOB.DisplayName = $"TemporaryGrid:{MyAPIGateway.Utilities.GamePaths.ModScopeName}";
            gridOB.CreatePhysics = false;
            gridOB.GridSizeEnum = def.CubeSize;
            gridOB.PositionAndOrientation = new MyPositionAndOrientation(spawnPos, Vector3.Forward, Vector3.Up);
            gridOB.PersistentFlags = MyPersistentEntityFlags2.InScene;
            gridOB.IsStatic = true;
            gridOB.Editable = false;
            gridOB.DestructibleBlocks = false;
            gridOB.IsRespawnGrid = false;
            gridOB.CubeBlocks.Add(blockOB);

            editGridOB?.Invoke(gridOB);

            MyCubeGrid grid = (MyCubeGrid)MyAPIGateway.Entities.CreateFromObjectBuilderParallel(gridOB, true, SpawnCompleted);

            grid.IsPreview = true;
            grid.Save = false;
        }

        void SpawnCompleted(IMyEntity ent)
        {
            // has to be here if wanna do this, but not really important anyway
            // if done before it fully initializes, it can crash for certain blocks, like Holo LCD
            //ent.Render.Visible = false;

            IMyCubeGrid grid = ent as IMyCubeGrid;
            bool didCallback = false;

            try
            {
                IMySlimBlock block = grid?.GetCubeBlock(Vector3I.Zero);
                if(block == null)
                {
                    MyObjectBuilder_Checkpoint.ModItem mod = BlockDef.Context.ModItem;
                    Log.Error($"Can't get block from spawned entity for block: {BlockDef.Id.ToString()}; grid={grid?.EntityId.ToString() ?? "(NULL)"}; mod={mod.FriendlyName ?? mod.Name} ({mod.PublishedFileId})");
                    return;
                }

                Callback?.Invoke(block);
                didCallback = true;
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
            finally
            {
                if(DeleteGrid && grid != null)
                {
                    grid.Close();
                    MyEntities.UnregisterForDraw(grid); // HACK for "Entity ... is closed." spam from MyEntities.Draw() -> IsAnyRenderObjectVisible()
                }

                if(!didCallback)
                    Error?.Invoke();
            }
        }
    }
}