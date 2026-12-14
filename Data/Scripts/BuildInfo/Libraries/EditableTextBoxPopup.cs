using System;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.Game.EntityComponents;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace Digi
{
    /// <summary>Allows for multi-line text input by taking advantage of game's LCD text editor.
    /// Spawns a cockpit locally that is then used to show the editor for one of its LCDs.
    /// Additionally supports cancelling (which the vanilla UI does not).
    /// Only one of these supported at any given time, check with <see cref="OpenedPopup"/>.
    /// <para>Requires <see cref="TempBlockSpawn"/>.</para></summary>
    public class EditableTextBoxPopup
    {
        [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
        class SimpleSession : MySessionComponentBase
        {
            protected override void UnloadData()
            {
                OpenedPopup = null;
            }

            public override void HandleInput()
            {
                OpenedPopup?.Update();
            }
        }

        public static EditableTextBoxPopup OpenedPopup { get; private set; }

        readonly string Title;
        readonly string InitialText = string.Empty;
        readonly Action<string> Submitted;
        readonly Action Cancelled;
        readonly bool VanillaCloseBehavior;
        MyCockpit OpenedCockpit;
        string ScreenName;

        /// <summary>Opens the editor window. See <see cref="EditableTextBoxPopup"/> for more info.</summary>
        /// <param name="title">The window title (noneditable by player)</param>
        /// <param name="initialText">The pre-filled text in the editable text window.</param>
        /// <param name="submitted">Required callback for when the window is closed with ok button and supplies the edit text.</param>
        /// <param name="cancelled">Optional, triggers when the window is closed without submitting text (esc,X,etc). Does not work if <paramref name="vanillaCloseBehavior"/> is enabled.</param>
        /// <param name="vanillaCloseBehavior">The game will always submit changes even if window is closed with X or escape. True to use that vanilla behavior (which never triggers <paramref name="cancelled"/> callback), or false to have esc/x/etc detected and trigger <paramref name="cancelled"/> accordingly.</param>
        public static void Open(string title, string initialText, Action<string> submitted, Action cancelled = null, bool vanillaCloseBehavior = false)
        {
            try
            {
                if(OpenedPopup != null)
                {
                    Log.Error($"{nameof(EditableTextBoxPopup)}: Already opened!");
                    return;
                }

                MyCockpitDefinition cockpitDef = null;

                foreach(var def in MyDefinitionManager.Static.GetAllDefinitions())
                {
                    var cockpit = def as MyCockpitDefinition;
                    if(cockpit?.ScreenAreas != null && cockpit.ScreenAreas.Count > 0)
                    {
                        cockpitDef = cockpit;
                        break;
                    }
                }

                if(cockpitDef == null)
                {
                    Log.Error($"{nameof(EditableTextBoxPopup)}: Failed to invoke editor - couldn't find any cockpit definitions that has LCDs screens!");
                    return;
                }

                var tracker = new EditableTextBoxPopup(title, initialText, submitted, cancelled, vanillaCloseBehavior);
                TempBlockSpawn.Spawn(cockpitDef, deleteGridOnSpawn: false, callback: tracker.Spawned, editBlockOB: tracker.EditBlockOB);
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
        }

        EditableTextBoxPopup(string title, string initialText, Action<string> submitted, Action cancelled, bool editOnCancel)
        {
            OpenedPopup = this;
            Title = title;
            InitialText = initialText;
            Submitted = submitted;
            Cancelled = cancelled;
            VanillaCloseBehavior = editOnCancel;
        }

        void EditBlockOB(MyObjectBuilder_CubeBlock blockOB)
        {
            var cockpitOB = (MyObjectBuilder_Cockpit)blockOB;
            cockpitOB.CustomName = Title ?? string.Empty;
        }

        void Spawned(IMySlimBlock slim)
        {
            try
            {
                OpenedCockpit = (MyCockpit)slim.FatBlock;

                if(!string.IsNullOrEmpty(InitialText))
                {
                    // IMyTextSurface's WriteText() does not work

                    var comp = OpenedCockpit.Components.Get<MyMultiTextPanelComponent>();
                    comp.ChangeText(0, InitialText);
                }

                OpenedCockpit.OpenWindow(true, false, true);
                ScreenName = MyAPIGateway.Gui.ActiveGamePlayScreen;
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
        }

        void Update() // required to detect ActiveGamePlayScreen changes because the screen does not trigger ScreenRemoved event.
        {
            if(OpenedCockpit == null)
                return;

            string screen = MyAPIGateway.Gui.ActiveGamePlayScreen;
            if(screen == ScreenName)
                return;

            OpenedPopup = null;

            try
            {
                if(!VanillaCloseBehavior)
                {
                    bool cancel = MyAPIGateway.Input.IsKeyPress(MyKeys.Escape);

                    if(!cancel)
                    {
                        // from MyGuiScreenBase.HandleInput()
                        cancel = MyAPIGateway.Input.IsControl(MyStringId.GetOrCompute("GUI"), MyStringId.GetOrCompute("CANCEL"), MyControlStateType.NEW_PRESSED, true);
                    }

                    if(!cancel)
                    {
                        Vector2 cursorPosN;
                        bool hasCursor = MyScreenSpace.TryGetCursorPosition(out cursorPosN);
                        cancel = hasCursor && cursorPosN.Y < 0.5f // cursor in the top half of the screen to not mistake for clicking OK
                                && MyAPIGateway.Input.IsNewLeftMouseReleased();
                    }

                    if(cancel)
                    {
                        Cancelled?.Invoke();
                        return;
                    }
                }
                // IMyTextSurface's GetText() nor ReadText() work here, have to get the OB.

                var comp = OpenedCockpit.Components.Get<MyMultiTextPanelComponent>();
                var panelOB = comp?.SerializePanel(0);
                string text = panelOB?.Text;

                if(text == null)
                {
                    Log.Error($"{nameof(EditableTextBoxPopup)}: Failed to retrieve text!");
                    return;
                }

                Submitted.Invoke(text);
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
            finally
            {
                OpenedCockpit.CubeGrid?.Close();
            }
        }
    }
}
