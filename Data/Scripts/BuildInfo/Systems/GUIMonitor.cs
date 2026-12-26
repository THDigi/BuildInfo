using System;
using System.Collections.Generic;
using System.Text;
using Digi.BuildInfo.Features;
using Digi.ComponentLib;
using Digi.ScreenSpaceUI;
using Sandbox.ModAPI;
using VRage.Collections;
using VRage.Game.ModAPI;
using VRageMath;

namespace Digi.BuildInfo.Systems
{
    public class GUIMonitor : ModComponent
    {
        /// <summary>For development purposes only</summary>
        public bool LogEvents = false;

        public bool InAnyToolbarGUI { get; private set; }

        /// <summary>True if in hotkey-opened toolbar config (G-menu).
        /// Does not match button/timer/sensor/airvent/etc toolbar config menus.</summary>
        public bool InToolbarConfig { get; private set; }

        /// <summary>In any of the small dialog boxes like PB's Run, etc.</summary>
        public bool InAnyDialogBox { get; private set; }

        /// <summary>If terminal has been opened but not necessarily the focus screen.</summary>
        public bool InTerminal { get; private set; }

        /// <summary>List of currently seen screens in order of spawn.</summary>
        public readonly ListReader<string> Screens;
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

        /// <summary>A cached <see cref="IMyGui.ActiveGamePlayScreen"/>.</summary>
        public string ActiveScreen { get; private set; }

        /// <summary>The last screen added by the events. Not all screens will be detected though, check with <see cref="ActiveScreen"/> too.</summary>
        public string LastAddedScreen { get; private set; }

        public event Action FirstScreenOpen;
        public event Action LastScreenClose;

        public event Action OptionsMenuClosed;
        public event Action ResolutionChanged;

        public GUIMonitor(BuildInfoMod main) : base(main)
        {
            Screens = new ListReader<string>(_screens);
            UpdateMethods = UpdateFlags.UPDATE_INPUT;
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
                LastAddedScreen = name;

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
                    DebugLog.PrintHUD(this, new RichTextBuilder().Color(Color.Gray).Text($"GUI Added: {name}; screens={string.Join("/", Screens)}").ToString(), log: true);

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

                bool removedNotLast = false;

                // seems some UI things don't trigger this event, like for:
                // MyGuiScreenMainMenu/MyGuiScreenOptionsSpace/MyGuiScreenOptionsDisplay/MyGuiScreenMessageBox
                // the MyGuiScreenMessageBox never gets removed, then MyGuiScreenOptionsDisplay gets removed and triggers this "error"
                if(LogEvents && name != "MyGuiScreenLoading" && (Screens.Count == 0 || Screens[Screens.Count - 1] != name))
                {
                    removedNotLast = true;
                }

                _screens.Remove(name);
                LastAddedScreen = _screens.Count > 0 ? _screens[_screens.Count - 1] : null;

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
                {
                    var rtb = new RichTextBuilder().Color(Color.Gray)
                        .Text($"GUI Removed: {name}; screens={string.Join("/", Screens)}");

                    if(removedNotLast)
                        rtb.Color(new Color(155, 155, 128)).Text(" (removed was not last)");

                    DebugLog.PrintHUD(this, rtb.ToString(), log: true);
                }

                ScreenRemoved?.Invoke(name);
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
        }

        public override void UpdateInput(bool anyKeyOrMouse, bool inMenu, bool paused)
        {
            string screen = MyAPIGateway.Gui.ActiveGamePlayScreen;
            if(ActiveScreen != screen)
            {
                var prev = ActiveScreen;
                ActiveScreen = screen;
                ActiveScreenChanged?.Invoke(prev, screen);

                if(LogEvents)
                    DebugLog.PrintHUD(this, new RichTextBuilder().Color(Color.Gray).Text("ActiveGameplayScreen changed: ").Text(screen ?? "(null)").ToString(), log: true);
            }
        }

        Vector2I LastRenderResolution;
        Vector2I LastWindowResolution;
        void RefreshScreenInfo()
        {
            Vector2I renderSize = Vector2I.Round(MyAPIGateway.Session.Camera.ViewportSize);
            Vector2I windowSize = Vector2I.Round(MyAPIGateway.Input.GetMouseAreaSize());
            bool renderChanged = LastRenderResolution != renderSize;
            bool windowChanged = LastWindowResolution != windowSize;
            if(renderChanged | windowChanged)
            {
                var prevRender = LastRenderResolution;
                var prevWindow = LastWindowResolution;
                LastRenderResolution = renderSize;
                LastWindowResolution = windowSize;
                ResolutionChanged?.Invoke();

                IMyConfig cfg = MyAPIGateway.Session.Config;
                Vector2 viewport = MyAPIGateway.Session.Camera.ViewportSize;
                Vector2 mouseArea = MyAPIGateway.Input.GetMouseAreaSize();

                StringBuilder sb = new StringBuilder(512);

                if(prevRender == Vector2I.Zero)
                {
                    sb.Append("Resolution data").AppendLine();
                }
                else
                {
                    if(renderChanged)
                        sb.Append("Render resolution changed (").Append(prevRender).Append(" -> ").Append(renderSize).Append(")").AppendLine();

                    if(windowChanged)
                        sb.Append("Window resolution changed (").Append(prevWindow).Append(" -> ").Append(windowSize).Append(")").AppendLine();
                }

                sb.Append("Camera.ViewportSize (render) = ").Append(viewport.X).Append(" x ").Append(viewport.Y);
                sb.AppendLine().Append("Input.GetMouseAreaSize() (window) = ").Append(mouseArea.X).Append(" x ").Append(mouseArea.Y);
                sb.AppendLine().Append("Config.Screen = ");
                if(cfg != null)
                    sb.Append(cfg.ScreenWidth?.ToString() ?? "W NULL").Append(" x ").Append(cfg.ScreenHeight?.ToString() ?? "H NULL");
                else
                    sb.Append("Config is NULL");
                sb.AppendLine().Append("GetSafeGuiArea = ").Append(MyScreenSpace.GetSafeGuiArea().ToString());

                Ui.Update();
                sb.AppendLine().Append($"UiTheme.Scale = {Ui.ToPx:0.#####}");

                Log.Info(sb.ToString());
            }
        }
    }
}
