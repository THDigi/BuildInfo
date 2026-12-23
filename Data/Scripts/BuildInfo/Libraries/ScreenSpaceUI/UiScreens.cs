using System;
using Sandbox.ModAPI;
using VRage;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace Digi.ScreenSpaceUI
{
    /// <summary>A screen with an <see cref="UiRoot"/>. Starts off not opened.</summary>
    public abstract class UiScreenBase
    {
        public class GameScreen : MyModScreen
        {
            readonly UiScreenBase UiScreen;

            internal GameScreen(UiScreenBase uiScreen, bool isTopMost)
             : base(null, null, new Vector2(1f, 0.5f), null, null, isTopMost)
            {
                UiScreen = uiScreen;

                SkipTransition = false;
                CloseButtonEnabled = false; // important because pressing enter would trigger this
                CloseOnEscape = true;
            }

            protected override void OnOpened()
            {
                try
                {
                    UiScreen.OnOpened();
                }
                catch(Exception e)
                {
                    UiCore.Error(e.ToString());
                }
            }

            protected override bool OnCancelling()
            {
                return UiScreen.OnClosed();
            }

            protected override void OnClosed(bool isUnloading)
            {
                try
                {
                    if(!isUnloading)
                        UiScreen.OnClosed();
                }
                catch(Exception e)
                {
                    UiCore.Error(e.ToString());
                }
            }

            protected override void OnHandleInput()
            {
                try
                {
                    UiScreen.HandleInput();
                }
                catch(Exception e)
                {
                    UiCore.Error(e.ToString());
                }
            }

            protected override void OnUpdate(bool hasFocus)
            {
                try
                {
                    UiScreen.Root.Origin = MyScreenSpace.NormalizedToPixels(Vector2.Zero);
                    UiScreen.Root.Update();
                }
                catch(Exception e)
                {
                    UiCore.Error(e.ToString());
                }
            }

            protected override void OnDraw(float transitionAlpha)
            {
                try
                {
                    UiScreen.Root.Draw(transitionAlpha);
                }
                catch(Exception e)
                {
                    UiCore.Error(e.ToString());
                }
            }

            protected override void OnLayoutChanged()
            {
                try
                {
                    UiScreen.OnLayoutChanged();
                }
                catch(Exception e)
                {
                    UiCore.Error(e.ToString());
                }
            }
        }

        public readonly GameScreen Screen;
        public readonly UiRoot Root;

        public UiScreenBase(bool isTopMost)
        {
            Screen = new GameScreen(this, isTopMost);
            Root = new UiRoot(Screen);
            Root.Layer = MyScreenSpaceLayer.AboveEverything;
            Root.Visible = false;
        }

        public void Open()
        {
            Root.Visible = true;
            Root.Origin = MyScreenSpace.NormalizedToPixels(Vector2.Zero);
            Root.Update();
            Screen.Open();
        }

        public void Close()
        {
            Screen.Close();
        }

        protected abstract void OnOpened();
        /// <summary>Called when asking to close, return whether it should be allowed to close.</summary>
        protected abstract bool OnClosed();

        protected virtual void HandleInput() { }

        protected virtual void OnLayoutChanged() { }
    }

    /// <summary>A runtime-customizable popup screen. Call <see cref="AddElement(UiElementBase)"/> after instancing then <see cref="Open"/></summary>
    public class UiGenericPopupScreen : UiScreenBase
    {
        //public delegate void Del(UiPanel panel, ref Func<bool> submit, ref Func<bool> cancel);

        public readonly UiPanel Panel;

        /// <summary>Return true if it should close the window</summary>
        public event Func<bool> OnSubmit;

        /// <summary>Return true if it should close the window</summary>
        public event Func<bool> OnCancel;

        public event Action OnUpdate;

        UiButton ButtonOk;
        UiButton ButtonCancel;
        UiLabel GamepadInfo;
        bool FinishedUI = false;
        bool? UsingGamepad = null;

        public UiGenericPopupScreen(string title, Vector2? size = null)
             : base(true)
        {
            Panel = new UiPanel(title)
            {
                Size = size ?? new Vector2(420f, 0f),
                FitHeight = true,
                Padding = 16f,
                Spacing = 10f,
            };

            Root.Add(Panel);
        }

        /// <summary></summary>
        /// <param name="e">The element to add to the panel</param>
        /// <param name="select">Only works for the first thing setting this true, so choose wisely.</param>
        public void AddElement(UiElementBase e, bool select = false)
        {
            Panel.Add(e);
            if(select)
            {
                if(Root.SelectedElement == null)
                    Root.Select(e);
                else
                    UiCore.Error($"{GetType().Name}.{nameof(AddElement)}() :: already have a selection: {Root.SelectedElement}");
            }
        }

        protected override void OnOpened()
        {
            if(FinishedUI)
                return;

            FinishedUI = true;

            var buttonPanel = new UiContainer
            {
                Layout = UiLayout.Horizontal,
                FitHeight = true
            };
            Panel.Add(buttonPanel);

            ButtonOk = new UiButton(MyTexts.GetString("Ok"), null, b => PressedSubmit())
            {
                FillParentLayout = true,
            };
            buttonPanel.Add(ButtonOk);

            ButtonCancel = new UiButton(MyTexts.GetString("Cancel"), null, b => PressedCancel())
            {
                FillParentLayout = true,
            };
            buttonPanel.Add(ButtonCancel);

            GamepadInfo = new UiLabel(MyTexts.GetString("DialogAmount_Help_Screen"))
            {
                AutoSize = true,
            };
            buttonPanel.Add(GamepadInfo);

            CheckGamepad();
            OnLayoutChanged();
        }

        protected override bool OnClosed()
        {
            return OnCancel?.Invoke() ?? true;
        }

        void CheckGamepad()
        {
            var gamepad = MyAPIGateway.Input.IsJoystickLastUsed;
            if(UsingGamepad != gamepad)
            {
                UsingGamepad = gamepad;

                GamepadInfo.Visible = gamepad;
                ButtonOk.Visible = !gamepad;
                ButtonCancel.Visible = !gamepad;
            }
        }

        protected override void OnLayoutChanged()
        {
            Panel.Position = (UiTheme.SafeArea / 2f) - (Panel.Size / 2f);
        }

        protected override void HandleInput()
        {
            OnUpdate?.Invoke();

            CheckGamepad();

            if(MyAPIGateway.Input.IsControl(MyStringId.GetOrCompute("GUI"), MyStringId.GetOrCompute("ACCEPT"), MyControlStateType.NEW_PRESSED))
            {
                PressedSubmit();
            }
        }

        void PressedSubmit()
        {
            if(OnSubmit?.Invoke() ?? true)
                Close();
        }

        void PressedCancel()
        {
            if(OnCancel?.Invoke() ?? true)
                Close();
        }
    }
}