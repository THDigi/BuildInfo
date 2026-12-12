using System;
using Digi.BuildInfo.Features.GUI;
using Digi.ComponentLib;
using Sandbox.ModAPI;
using VRageMath;

namespace Digi.BuildInfo.Features
{
    public abstract class Menu : MyModScreen
    {
        protected Menu() : base(null, null, null, null, null)
        {

        }
    }

    public class MenuHandler : ModComponent
    {
        public readonly ServerInfoMenu ServerInfo = new ServerInfoMenu();

        const string ChatScreenEndsWith = "ScreenChat";

        public MenuHandler(BuildInfoMod main) : base(main)
        {
            ServerInfoMenu.Test();
        }

        public override void RegisterComponent()
        {
            Main.GUIMonitor.ScreenAdded += ScreenAdded;
            Main.GUIMonitor.ScreenRemoved += ScreenRemoved;
        }

        public override void UnregisterComponent()
        {
            if(!Main.ComponentsRegistered)
                return;

            Main.GUIMonitor.ScreenAdded -= ScreenAdded;
            Main.GUIMonitor.ScreenRemoved -= ScreenRemoved;
        }

        void ScreenAdded(string screenName)
        {
            if(screenName.EndsWith(ChatScreenEndsWith))
            {
                SetUpdateMethods(UpdateFlags.UPDATE_DRAW, true);
            }
        }

        void ScreenRemoved(string screenName)
        {
            if(screenName.EndsWith(ChatScreenEndsWith))
            {
                SetUpdateMethods(UpdateFlags.UPDATE_DRAW, false);
            }
        }

        public override void UpdateDraw()
        {
            Vector2 px;
            if(MyScreenSpace.TryGetCursorPositionPixels(out px))
            {
                var rect = new Rectangle((int)px.X - 32, (int)px.Y - 32, 64, 64);
                MyScreenSpaceSprite.DrawPixels(Constants.MatUI_TextAPICursor, rect, null, Color.White, 0, MyScreenSpaceLayer.AboveEverything);
            }
        }

        /// <summary>
        /// Scalar (-1 to 1) mouse position for real GUI cursor.
        /// </summary>
        [Obsolete]
        public static Vector2D GetMousePositionGUI()
        {
            Vector2 mousePx = MyAPIGateway.Input.GetMousePosition();
            Vector2 guiSize = MyAPIGateway.Input.GetMouseAreaSize();
            Vector2 mousePosGUI = Vector2.Min(mousePx, guiSize) / guiSize; // pixels to scalar
            return new Vector2D(mousePosGUI.X * 2 - 1, 1 - 2 * mousePosGUI.Y); // turn from 0~1 to -1~1
        }
    }
}
