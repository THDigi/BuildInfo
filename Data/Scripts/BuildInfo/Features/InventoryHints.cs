using System;
using System.Diagnostics.PerformanceData;
using Digi.BuildInfo.Features.MultiTool;
using Digi.BuildInfo.Features.Tooltips;
using Digi.ComponentLib;
using Digi.ScreenSpaceUI;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRage.Voxels;
using VRageMath;

namespace Digi.BuildInfo.Features
{
    public class InventoryHints : ModComponent
    {
        UiRoot TipsRoot;
        UiPanel TipsPanel;
        UiLabel ReqElectricity;

        UiRoot PowerRoot;
        UiLabel PowerLabel;

        Transition Transition = new Transition();

        public InventoryHints(BuildInfoMod main) : base(main)
        {
            SetUpdateMethods(UpdateFlags.UPDATE_DRAW, true);
        }

        public override void RegisterComponent()
        {
            Main.GUIMonitor.FirstScreenOpen += FirstScreenOpen;
            Main.GUIMonitor.LastScreenClose += LastScreenClose;
        }

        public override void UnregisterComponent()
        {
            if(!Main.ComponentsRegistered)
                return;

            Main.GUIMonitor.FirstScreenOpen -= FirstScreenOpen;
            Main.GUIMonitor.LastScreenClose -= LastScreenClose;
        }

        void FirstScreenOpen()
        {
            SetUpdateMethods(UpdateFlags.UPDATE_DRAW, true);
            Transition.FadeIn(once: false); // force fade in case it never fades out
        }

        void LastScreenClose()
        {
            SetUpdateMethods(UpdateFlags.UPDATE_DRAW, false);
        }

        public override void UpdateDraw()
        {
            var page = MyAPIGateway.Gui.GetCurrentScreen;
            if(page == MyTerminalPageEnum.Gps || page == MyTerminalPageEnum.Comms || page == MyTerminalPageEnum.Factions)
                return;

            if(Main.GUIMonitor.LastAddedScreen != "MyGuiScreenTerminal"
            || Main.GUIMonitor.ActiveScreen != "MyGuiScreenTerminal")
                return;

            float alpha = Transition.Alpha;
            bool blink = MyAPIGateway.Session.GameplayFrameCounter % 40 < 20;

            #region Compute power status and its color
            var interactedBlock = MyAPIGateway.Gui.InteractedEntity as IMyCubeBlock;
            if(interactedBlock == null && Main.TerminalInfo.SelectedInTerminal.Count > 0)
                interactedBlock = Main.TerminalInfo.SelectedInTerminal[0];

            MyResourceStateEnum powerStatus = interactedBlock?.CubeGrid?.ResourceDistributor?.ResourceState ?? MyResourceStateEnum.Ok;

            Color powerStatusColor = Color.White;
            string powerStatusText = null;
            string powerStatusTooltip = null;
            switch(powerStatus)
            {
                case MyResourceStateEnum.NoPower:
                    powerStatusColor = UiTheme.SoftRed;
                    powerStatusText = "Power: None";
                    powerStatusTooltip = "The selected block's grid has nothing generating power!";
                    break;

                case MyResourceStateEnum.Disrupted:
                    powerStatusColor = UiTheme.SoftCyan;
                    powerStatusText = "Power: Disrupted";
                    powerStatusTooltip = "The selected block's grid power is currently disrupted.";
                    break;

                case MyResourceStateEnum.OverloadAdaptible:
                case MyResourceStateEnum.OverloadBlackout:
                    powerStatusColor = UiTheme.SoftOrange;
                    powerStatusText = "Power: Overload";
                    powerStatusTooltip = "Not enough power for all blocks, some sink groups will be unpowered depending on how much they require and their order.";
                    break;
            }
            #endregion

            #region Draw power status at the bottom 
            //if(page == MyTerminalPageEnum.Inventory || page == MyTerminalPageEnum.ControlPanel || page == MyTerminalPageEnum.Production || page == MyTerminalPageEnum.Info)
            {
                if(powerStatusText != null)
                {
                    if(PowerRoot == null)
                    {
                        PowerRoot = new UiRoot()
                        {
                            Layer = MyScreenSpaceLayer.AboveEverything,
                        };
                        PowerLabel = new UiLabel()
                        {
                            Font = FontsHandler.BI_SEOutlined,
                            AutoSize = true,
                            Wrap = false,
                            Scale = 0.7f,
                        };
                        PowerRoot.Add(PowerLabel);
                    }

                    var posN = new Vector2(0.5f, 0.8954f);
                    PowerRoot.Origin = MyScreenSpace.NormalizedToPixels(posN);

                    PowerLabel.Rich.DefaultColor = powerStatusColor;
                    PowerLabel.Rich.SetText(powerStatusText);
                    PowerLabel.Tooltip = powerStatusTooltip;

                    PowerRoot.Update();
                    PowerLabel.Position = PowerLabel.Size / -2f; // align center both on axis
                    PowerRoot.Draw(alpha);

                    //MyScreenSpaceText.Draw(FontsHandler.BI_SEOutlined, powerStatusText, posN, 0.7f, powerStatusColor,
                    //    MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER, layer: MyScreenSpaceLayer.AboveEverything);
                }
            }
            #endregion

            if(page == MyTerminalPageEnum.Inventory)
            {
                #region Draw flashing highlighter
                if(blink)
                {
                    // the directly-interacted blocks that don't have their inventories showing up in all inventories would become confusing.
                    // this renders a pulsing green outline over the right side astronaut icon to bring player's attention to it.
                    var interacted = MyAPIGateway.Gui.InteractedEntity;
                    if(interacted != null && interacted.InventoryCount > 0 && interacted.GetInventory(0).ItemCount > 0)
                    {
                        if(interacted.GetType() == typeof(MyCubeBlock)
                        || interacted is IMyFloatingObject
                        || interacted is IMyInventoryBag)
                        {
                            var pos = new Vector2(0.5396f, 0.2315f);
                            var size = MyScreenSpace.PixelSizeToNormalized(new Vector2(64, 64) * Ui.ToPx);
                            MyScreenSpaceSprite.Draw(Constants.MatUI_SquareHollow, pos, size, Ui.TA(Color.Lime, alpha),
                                                    MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER, 0, MyScreenSpaceLayer.AboveEverything);
                        }
                    }
                }
                #endregion

                #region Draw tips right side
                const float MinWidthLu = 180;
                const float MaxWidthLu = 400;
                const float SpacingRightLu = 4;
                var posPx = MyScreenSpace.NormalizedToPixels(new Vector2(0.9571f, (287f / 1080f)));
                var widthLu = (Ui.Resolution.X - posPx.X) * Ui.ToLu - SpacingRightLu;
                if(widthLu >= MinWidthLu)
                {
                    if(TipsRoot == null)
                        CreateHints();

                    ReqElectricity.Rich.DefaultColor = (blink && powerStatusText != null) ? powerStatusColor : UiTheme.Text;

                    TipsPanel.Size.X = Math.Min(widthLu, MaxWidthLu);

                    TipsRoot.Origin = posPx;
                    TipsRoot.Update();
                    TipsRoot.Draw(alpha);
                }
                #endregion
            }
        }

        void CreateHints()
        {
            TipsRoot = new UiRoot()
            {
                Layer = MyScreenSpaceLayer.AboveEverything,
            };
            TipsRoot.TooltipManager.Delay = 0;

            TipsPanel = new UiPanel("Tips")
            {
                Size = new Vector2(300, 100),
                Layout = UiLayout.Vertical,
                FitHeight = true,
            };
            TipsPanel.TitleLabel.Tooltip = $"Provided by the {BuildInfoMod.ModName} mod";
            TipsRoot.Add(TipsPanel);

            const float TextScale = 0.6f;

            TipsPanel.Add(new UiLabel("Requirements for manually transfering items:")
            {
                Wrap = true,
                Scale = TextScale,
            });

            TipsPanel.Add(ReqElectricity = new UiLabel("- Electricity present")
            {
                Wrap = true,
                Scale = TextScale,
                Tooltip = "Conveyors do not work if the grid is not powered!",
            });

            TipsPanel.Add(new UiLabel("- Items must fit conveyor port size")
            {
                Wrap = true,
                Scale = TextScale,
                Tooltip = "Certain items cannot fit through small conveyor ports, they are marked with a " + ItemTooltips.ReqLargeConveyorSymbol + " symbol",
            });

            TipsPanel.Add(new UiLabel("- Target inventory needs space and to allow the item")
            {
                Wrap = true,
                Scale = TextScale,
                Tooltip = "Test if the target inventory accepts the item by directly interacting with it and placing the item in its inventory.",
            });

            TipsPanel.Add(new UiLabel("- Conveyor connection and not damaged")
            {
                Wrap = true,
                Scale = TextScale,
                Tooltip = new RichTextBuilder(capacity: 512).Text("The target inventory must be connected with conveyor blocks to the inventory you're dragging from,")
                         .Line().Text("and those conveyors must not be damaged below functional red line.")
                         .Line().Text("Use the ").Image(MultiToolHandler.IdForIcon).Text("Multi-Tool's ").Image(Constants.MatUI_Icon_ConveyorVis.String).Text("Conveyor Visualizer to inspect the conveyor path.")
                         .ToString(),
            });

            TipsPanel.Add(new UiLabel("- Check conveyor sorters on the path")
            {
                Wrap = true,
                Scale = TextScale,
                Tooltip = new RichTextBuilder(capacity: 512).Text("Conveyor Sorter blocks on the path must:")
                         .Line().Text("- Be turned on")
                         .Line().Text("- Allow the item")
                         .Line().Text("- Be oriented in the proper direction")
                         .Line().Text("Use the ").Image(MultiToolHandler.IdForIcon).Text("Multi-Tool's ").Image(Constants.MatUI_Icon_ConveyorVis.String).Text("Conveyor Visualizer to inspect the conveyor path.")
                         .ToString(),
            });

            var hoverTip = new UiLabel()
            {
                Wrap = true,
                Scale = TextScale,
            };
            using(var b = hoverTip.Rich.Builder)
                b.Color(Color.Gray).Text("(hover the above for more details)");
            TipsPanel.Add(hoverTip);
        }
    }
}
