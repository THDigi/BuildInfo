using System;
using System.Collections.Generic;
using System.Text;
using Digi.BuildInfo.Features;
using Digi.ComponentLib;
using Sandbox.ModAPI;
using VRage.Collections;
using VRage.Game.ModAPI;
using VRageMath;

namespace Digi.BuildInfo.Systems
{
    public class GUIMonitor : ModComponent
    {
        const bool LogEvents = false;

        public bool InAnyToolbarGUI { get; private set; }

        /// <summary>
        /// True if in hotkey-opened toolbar config (G-menu).
        /// Does not match button/timer/sensor/airvent/etc toolbar config menus.
        /// </summary>
        public bool InToolbarConfig { get; private set; }

        /// <summary>
        /// In any of the small dialog boxes like PB's Run, etc.
        /// </summary>
        public bool InAnyDialogBox { get; private set; }

        /// <summary>
        /// If terminal has been opened but not necessarily the focus screen.
        /// </summary>
        public bool InTerminal { get; private set; }

        /// <summary>
        /// List of currently seen screens
        /// </summary>
        public ListReader<string> Screens { get; }
        readonly List<string> _screens = new List<string>();

        public delegate void ScreenDel(string screenName);
        public event ScreenDel ScreenAdded;
        public event ScreenDel ScreenRemoved;

        public delegate void ActiveScreenChangedDel(string prevScreenName, string screenName);

        /// <summary>
        /// Works when <see cref="ScreenAdded"/>&<see cref="ScreenRemoved"/> events don't.
        /// Names are from screen type's GetFriendlyName() (or hardcoded to MyGuiScreenTerminal)
        /// </summary>
        public event ActiveScreenChangedDel ActiveScreenChanged;

        public event Action FirstScreenOpen;
        public event Action LastScreenClose;

        public event Action OptionsMenuClosed;
        public event Action ResolutionChanged;

        public GUIMonitor(BuildInfoMod main) : base(main)
        {
            Screens = new ListReader<string>(_screens);

            UpdateMethods = UpdateFlags.UPDATE_AFTER_SIM;
        }

        public override void RegisterComponent()
        {
            RefreshScreenInfo();

            MyAPIGateway.Gui.GuiControlCreated += GUIAdded;
            MyAPIGateway.Gui.GuiControlRemoved += GUIRemoved;
        }

        public override void UnregisterComponent()
        {
            MyAPIGateway.Gui.GuiControlCreated -= GUIAdded;
            MyAPIGateway.Gui.GuiControlRemoved -= GUIRemoved;
        }

        void GUIAdded(object obj)
        {
            try
            {
                string name = obj.GetType().Name;

                if(name.Contains("GuiScreenHudSpace"))
                    return; // ignore HUD as it's not actually a screen

                if(Screens.Count == 0)
                {
                    FirstScreenOpen?.Invoke();
                }

                _screens.Add(name);

                if(name.EndsWith("ScreenCubeBuilder")) // toolbar config menu, from MyGuiScreenCubeBuilder.GetFriendlyName()
                {
                    InAnyToolbarGUI = true;
                    InToolbarConfig = (MyAPIGateway.Gui.ActiveGamePlayScreen == "MyGuiScreenCubeBuilder");
                }
                else if(name.StartsWith("MyGuiScreenDialog")) // MyGuiScreenDialogText, MyGuiScreenDialogAmount, etc
                {
                    InAnyDialogBox = true;
                }
                else if(name.EndsWith("GuiScreenTerminal")) // terminal window, from MyGuiScreenTerminal.GetFriendlyName()
                {
                    InTerminal = true;
                }

                if(LogEvents)
                    DebugLog.PrintHUD(this, $"<c:gray>GUI Added: {name}; screens={string.Join("/", Screens)}", log: true);

                ScreenAdded?.Invoke(name);
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
        }

        void GUIRemoved(object obj)
        {
            try
            {
                string name = obj.GetType().Name;

                if(name.Contains("GuiScreenHudSpace"))
                    return; // ignore HUD as it's not actually a screen

                if(LogEvents && name != "MyGuiScreenLoading" && (Screens.Count == 0 || Screens[Screens.Count - 1] != name))
                {
                    Log.Error($"{GetType().Name}: Other screen ({name}) got removed before the last one! list={string.Join("/", Screens)}");
                }

                _screens.Remove(name);

                if(Screens.Count == 0)
                {
                    LastScreenClose?.Invoke();
                }

                if(name.EndsWith("ScreenCubeBuilder"))
                {
                    InAnyToolbarGUI = false;
                    InToolbarConfig = false;
                }
                else if(name.StartsWith("MyGuiScreenDialog"))
                {
                    InAnyDialogBox = false;
                }
                else if(name.EndsWith("GuiScreenTerminal"))
                {
                    InTerminal = false;
                }

                if(name.EndsWith("ScreenOptionsSpace"))
                {
                    RefreshScreenInfo();
                    OptionsMenuClosed?.Invoke();
                }

                if(LogEvents)
                    DebugLog.PrintHUD(this, $"<c:gray>GUI Removed: {name}; screens={string.Join("/", Screens)}", log: true);

                ScreenRemoved?.Invoke(name);
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
        }

        string LastScreen;
        public override void UpdateAfterSim(int tick)
        {
            string activeScreen = MyAPIGateway.Gui.ActiveGamePlayScreen;
            if(activeScreen != LastScreen)
            {
                var prev = LastScreen;
                LastScreen = activeScreen;
                ActiveScreenChanged?.Invoke(prev, activeScreen);

                if(LogEvents)
                    DebugLog.PrintHUD(this, $"<c:gray>ActiveScreen changed: {activeScreen ?? "(null)"}", log: true);
            }
        }

        Vector2I LastScreenResolution;
        void RefreshScreenInfo()
        {
            Vector2I screenSize = Vector2I.Round(MyAPIGateway.Session.Camera.ViewportSize);
            if(LastScreenResolution != screenSize)
            {
                var prev = LastScreenResolution;
                LastScreenResolution = screenSize;
                ResolutionChanged?.Invoke();

                IMyConfig cfg = MyAPIGateway.Session.Config;
                Vector2 viewport = MyAPIGateway.Session.Camera.ViewportSize;
                Vector2 mouseArea = MyAPIGateway.Input.GetMouseAreaSize();

                StringBuilder sb = new StringBuilder(512);

                if(prev != Vector2I.Zero)
                    sb.Append("Resolution changed (").Append(prev).Append(" -> ").Append(screenSize).Append("):");
                else
                    sb.Append("Resolution data:");

                sb.AppendLine().Append("Camera.ViewportSize = ").Append(viewport.X).Append(" x ").Append(viewport.Y);
                sb.AppendLine().Append("Config.Screen = ");
                if(cfg != null)
                    sb.Append(cfg.ScreenWidth?.ToString() ?? "W NULL").Append(" x ").Append(cfg.ScreenHeight?.ToString() ?? "H NULL");
                else
                    sb.Append("Config is NULL");
                sb.AppendLine().Append("Input.GetMouseAreaSize() = ").Append(mouseArea.X).Append(" x ").Append(mouseArea.Y);
                sb.AppendLine().Append("GetSafeGuiArea = ").Append(MyScreenSpace.GetSafeGuiArea());

                Log.Info(sb.ToString());
            }
        }
    }
}
