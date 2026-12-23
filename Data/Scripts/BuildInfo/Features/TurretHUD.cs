using System;
using System.Collections.Generic;
using Digi.BuildInfo.Features.ReloadTracker;
using Digi.BuildInfo.Utilities;
using Digi.ComponentLib;
using Digi.ScreenSpaceUI;
using Sandbox.Definitions;
using Sandbox.Game.Weapons;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;
using BlendTypeEnum = VRageRender.MyBillboard.BlendTypeEnum;

namespace Digi.BuildInfo.Features
{
    // TODO: show ammo for CTC?

    public class TurretHUD : ModComponent
    {
        const string TextFont = FontsHandler.BI_SEOutlined;

        const int SkipTicks = 6; // ticks between text updates, min value 1.

        IMyLargeTurretBase PrevTurret;
        MyWeaponBlockDefinition WeaponBlockDef;
        MyWeaponDefinition WeaponDef;
        TrackedWeapon WeaponTracker;
        bool WeaponCoreBlock;

        public TurretHUD(BuildInfoMod main) : base(main)
        {
        }

        public override void RegisterComponent()
        {
            Main.EquipmentMonitor.ControlledChanged += ComputeUpdateRequirements;
            Main.Config.TurretHUD.ValueAssigned += SettingChanged;

            GenerateUI();
        }

        public override void UnregisterComponent()
        {
            if(!Main.ComponentsRegistered)
                return;

            Main.EquipmentMonitor.ControlledChanged -= ComputeUpdateRequirements;
            Main.Config.TurretHUD.ValueAssigned -= SettingChanged;
        }

        void SettingChanged(bool oldValue, bool newValue, ConfigLib.SettingBase<bool> setting)
        {
            ComputeUpdateRequirements(MyAPIGateway.Session.ControlledObject);
        }

        void ComputeUpdateRequirements(VRage.Game.ModAPI.Interfaces.IMyControllableEntity controlled)
        {
            IMyLargeTurretBase turret = (Main.Config.TurretHUD.Value ? controlled as IMyLargeTurretBase : null);
            bool updateSim = (turret != null);
            SetUpdateMethods(UpdateFlags.UPDATE_AFTER_SIM, updateSim);

            if(!updateSim)
                HideHUD();

            IMyCockpit cockpit = (updateSim ? MyAPIGateway.Session.Player?.Character?.Parent as IMyCockpit : null);
            bool updateDraw = (cockpit != null && cockpit.IsSameConstructAs(turret));
            SetUpdateMethods(UpdateFlags.UPDATE_DRAW, updateDraw);
        }

        // draw ship relative direction indicator
        public override void UpdateDraw()
        {
            if(Main.GUIMonitor.Screens.Count > 0)
                return;

            IMyLargeTurretBase turret = MyAPIGateway.Session.ControlledObject as IMyLargeTurretBase;
            if(turret == null)
                return;

            IMyCockpit cockpit = MyAPIGateway.Session.Player?.Character?.Parent as IMyCockpit;
            if(cockpit == null)
                return;

            if(!cockpit.IsSameConstructAs(turret))
                return; // different ships

            MatrixD camMatrix = MyAPIGateway.Session.Camera.WorldMatrix;

            Vector3D pos = Main.DrawUtils.TextAPIHUDtoWorld(new Vector2D(0, -0.5));

            float scaleFOV = Main.DrawUtils.ScaleFOV;
            float length = 0.01f * scaleFOV;
            float thick = 0.0002f * scaleFOV;

            Vector3D screenToPosDir = Vector3D.Normalize(pos - camMatrix.Translation);
            double angle = Math.Acos(Vector3D.Dot(screenToPosDir, camMatrix.Forward));
            Vector3D shipForwardScreen = Vector3D.TransformNormal(cockpit.WorldMatrix.Forward, MatrixD.CreateFromAxisAngle(camMatrix.Right, -angle));

            double dirDot = Vector3D.Dot(camMatrix.Forward, shipForwardScreen);
            Color color = Color.Lerp(Color.Red, Color.Lime, (float)((1 + dirDot) / 2));

            // central larger dot
            MyTransparentGeometry.AddPointBillboard(Constants.Mat_Dot, color, pos, thick * 3f, 0, blendType: BlendTypeEnum.PostPP);

            MyTransparentGeometry.AddLineBillboard(Constants.MatUI_Square, color, pos, (Vector3)shipForwardScreen, length, thick, BlendTypeEnum.PostPP);

            // round off the end of the line
            MyTransparentGeometry.AddPointBillboard(Constants.Mat_Dot, color, pos + shipForwardScreen * length, thick, 0, blendType: BlendTypeEnum.PostPP);

            if(UiContainer.Visible)
            {
                UiContainer.Draw(MyScreenSpace.GetSafeGuiArea().Position, new UiElementBase.DrawArgs(MyScreenSpaceLayer.AboveHud, 1f, 1f));
            }
        }

        public override void UpdateAfterSim(int tick)
        {
            if(tick % SkipTicks != 0)
                return;

            IMyLargeTurretBase turret = MyAPIGateway.Session.ControlledObject as IMyLargeTurretBase;
            if(turret != null)
            {
                try
                {
                    if(PrevTurret != turret)
                    {
                        TurretChanged(turret);
                    }

                    if(WeaponCoreBlock)
                    {
                        HideHUD();
                        return;
                    }

                    GenerateText(turret);
                }
                catch(Exception e)
                {
                    Log.Error($"TurretHUD error for {turret?.BlockDefinition}\n{e}");
                }
            }
            else
            {
                HideHUD();
            }
        }

        void HideHUD()
        {
            if(!UiContainer.Visible)
                return;

            WeaponTracker = null;
            WeaponBlockDef = null;
            WeaponDef = null;
            PrevTurret = null;
            WeaponTracker = null;
            UiContainer.Visible = false;
        }

        void TurretChanged(IMyLargeTurretBase newTurret)
        {
            WeaponTracker = null;
            WeaponBlockDef = null;
            WeaponDef = null;
            WeaponCoreBlock = Main.CoreSystemsAPIHandler.Weapons.ContainsKey(newTurret.BlockDefinition);

            if(!WeaponCoreBlock)
            {
                WeaponTracker = Main.ReloadTracking.WeaponLookup.GetValueOrDefault(newTurret.EntityId, null);
                WeaponBlockDef = newTurret.SlimBlock.BlockDefinition as MyWeaponBlockDefinition;
                WeaponDef = (WeaponBlockDef != null ? MyDefinitionManager.Static.GetWeaponDefinition(WeaponBlockDef.WeaponDefinitionId) : null);

                if(WeaponDef == null || !WeaponDef.HasAmmoMagazines())
                {
                    WeaponTracker = null;
                    WeaponBlockDef = null;
                    WeaponDef = null;
                }
            }

            PrevTurret = newTurret;
        }

        UiContainer UiContainer;
        UiLabel MainText;
        UiProgressBar AmmoFillLevel;
        UiLabel SubText;
        RichTextBuilder RB = new RichTextBuilder(null);

        void GenerateUI()
        {
            UiContainer = new UiContainer();
            UiContainer.Visible = false;
            UiContainer.Size = new Vector2(250f, 200f);
            UiContainer.Layout = UiLayout.Vertical;
            UiContainer.Position = new Vector2(1180f, UiTheme.ReferenceHeight / 2f - 120f);

            MainText = new UiLabel();
            MainText.Position = new Vector2(8f, 8f);
            MainText.Scale = 1.5f;
            MainText.Font = TextFont;
            UiContainer.Add(MainText);

            AmmoFillLevel = new UiProgressBar();
            AmmoFillLevel.Position = new Vector2(8f, 44f);
            AmmoFillLevel.Size = new Vector2(204f, 16f);
            UiContainer.Add(AmmoFillLevel);

            SubText = new UiLabel();
            SubText.Position = new Vector2(36f, 64f);
            SubText.Scale = 1f;
            SubText.Font = TextFont;
            UiContainer.Add(SubText);
        }

        void GenerateText(IMyLargeTurretBase turret)
        {
            if(WeaponDef == null)
                return;

            IMyGunObject<MyGunBase> gun = turret as IMyGunObject<MyGunBase>;
            MyAmmoMagazineDefinition magDef = gun?.GunBase?.CurrentAmmoMagazineDefinition;
            if(gun?.GunBase == null || magDef == null || !gun.GunBase.HasAmmoMagazines)
                return;

            int loadedAmmo = gun.GunBase.CurrentAmmo; // rounds left in currently loaded magazine, has no relation to reloading!
            int magsInInv = gun.GunBase.GetInventoryAmmoMagazinesCount();
            int totalAmmo = loadedAmmo + (magsInInv * magDef.Capacity);

            // assume one mag is loaded for simplicty sake
            if(magDef.Capacity > 1 && loadedAmmo == 0 && magsInInv > 0)
            {
                loadedAmmo = magDef.Capacity;
                magsInInv -= 1;
            }

            int maxMags = 0;
            IMyInventory inv = turret.GetInventory();
            if(inv != null)
            {
                double invCap = (double)inv.MaxVolume + 0.0001f; // HACK: ensure items that fit perfectly get detected
                maxMags = (int)Math.Floor(invCap / magDef.Volume);
            }

            #region Main big text
            AmmoFillLevel.Value = 0f;

            RB.Start();
            if(totalAmmo == 0)
            {
                RB.Color(Color.Red).Text("No ammo!");
            }
            else if(WeaponTracker != null) // supports reloading
            {
                int shotsLeft = WeaponTracker.ShotsUntilReload;
                int current = Math.Min(shotsLeft, totalAmmo);
                int internalMagSize = WeaponTracker.InternalMagazineCapacity;

                if(WeaponTracker.ReloadUntilTick > Main.Tick)
                {
                    RB.Color(Color.Yellow).Text("Reloading");

                    AmmoFillLevel.Value = 1f - ((WeaponTracker.ReloadUntilTick - Main.Tick) / (float)WeaponTracker.ReloadDurationTicks);
                }
                else
                {
                    if(current <= 0)
                        RB.Color(Color.Red);
                    else if(current <= (internalMagSize / 10))
                        RB.Color(new Color(255, 155, 0));
                    else if(current <= (internalMagSize / 4))
                        RB.Color(Color.Yellow);

                    if(magDef.Capacity == 1)
                    {
                        RB.Number(current).Text("x ").CloseLast().Image(magDef.Id);
                    }
                    else
                    {
                        RB.Number(current).Text(" rounds");
                    }

                    AmmoFillLevel.Value = (current / (float)internalMagSize);
                }

                totalAmmo -= current; // intended to affect the other texts

                //ammoSB.Color(Color.Gray).Append(" / ").Number(totalAmmo);
            }
            else // turret does not reload
            {
                // limit the max rounds only in the coloring context, as interior turret can fit thousands of magazines...
                int maxRounds = maxMags * magDef.Capacity;
                int maxRoundsColoring = Math.Min(maxMags, (300 / magDef.Capacity)) * magDef.Capacity;

                if(totalAmmo <= 0)
                    RB.Color(Color.Red);
                else if(totalAmmo > 0 && totalAmmo <= (maxRoundsColoring / 10))
                    RB.Color(new Color(255, 155, 0));
                else if(totalAmmo > 0 && totalAmmo <= (maxRoundsColoring / 4))
                    RB.Color(Color.Yellow);

                RB.Number(totalAmmo);

                AmmoFillLevel.Value = (totalAmmo / (float)maxRounds);
            }

            RB.Finish(MainText.Rich);
            #endregion

            #region Smaller text
            RB.Start();

            // only show inventory if weapon can be reloaded, otherwise total ammo is shown above
            if(WeaponTracker != null)
                RB.Text("Inventory: ").Number(totalAmmo).Text(" rounds");
            RB.Line();

            RB.Line();

            bool hasMultipleMags = (WeaponDef.AmmoMagazinesId.Length > 1);

            if(hasMultipleMags)
                RB.Image(magDef.Id).Underline().Text(magDef.DisplayNameText).CleanLine();
            else
                RB.Image(magDef.Id).Text(magDef.DisplayNameText).CleanLine();

            if(hasMultipleMags)
                RB.Color(Main.TextGeneration.COLOR_UNIMPORTANT);

            foreach(MyDefinitionId otherMagId in WeaponDef.AmmoMagazinesId)
            {
                if(otherMagId == magDef.Id)
                    continue;

                MyAmmoMagazineDefinition otherMagDef = Utils.TryGetMagazineDefinition(otherMagId, WeaponDef.Context);
                if(otherMagDef != null)
                {
                    RB.Image(otherMagDef.Id).Text(otherMagDef.DisplayNameText).Line();
                }
            }

            RB.Finish(SubText.Rich);
            #endregion

            UiContainer.Visible = true;
            UiContainer.Update();
        }
    }
}