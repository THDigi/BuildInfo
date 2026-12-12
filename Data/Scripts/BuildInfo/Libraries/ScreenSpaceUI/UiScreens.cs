using System;
using System.Text;
using Digi.BuildInfo.Features;
using Sandbox.ModAPI;
using VRageMath;

namespace Digi.ScreenSpaceUI
{
    public class UiScreenBase : MyModScreen
    {
        public readonly UiRoot Root;

        public UiScreenBase(bool isTopMost)
             : base(null, null, new Vector2(1f, 0.5f), Vector4.One, @"Square", isTopMost)
        {
            Root = new UiRoot(this);
            Root.Layer = MyScreenSpaceLayer.AboveEverything;
            Root.Visible = false;
        }

        protected override void OnOpened()
        {
            base.OnOpened();
            Root.Visible = true;
        }

        protected void AddElement(UiElementBase e) => Root.Add(e);
    }

    public class UiPopupScreen : UiScreenBase
    {
        /// <summary></summary>
        /// <param name="input">data being given, check if it's good</param>
        /// <param name="error">output null if all is ok</param>
        public delegate void SubmitDel(string input, out string error);

        readonly UiPanel Panel;
        readonly UiInputTextBox InputTextBox;

        readonly StringBuilder InputText;
        readonly int InputMaxLength;

        SubmitDel OnSubmit;
        Action OnCancel;
        string Error = null;

        public UiPopupScreen(string title, string initialValue = null, SubmitDel onSubmit = null, Action onCancel = null, Vector2? size = null, int inputMaxLength = 128, bool pauseGameInSP = false)
             : base(true)
        {
            this.PausesGameInSinglePlayer = pauseGameInSP;
            SkipTransition = true;
            CloseOnEscape = true;
            CloseButtonEnabled = false; // important because pressing enter would trigger this

            Panel = new UiPanel()
            {
                Size = new Vector2(420f, 0f),
                FitHeight = true,
                Padding = 16f,
                Spacing = 10f,
            };
            Panel.TitleLabel.Rich.SetText(title);
            AddElement(Panel);

            InputTextBox = new UiInputTextBox(inputMaxLength: inputMaxLength);
            Root.Select(InputTextBox);
            Panel.Add(InputTextBox);

            var buttonPanel = new UiContainer
            {
                Layout = UiLayout.Horizontal,
                FitHeight = true
            };
            Panel.Add(buttonPanel);

            var ok = new UiButton("Ok (enter)", b => PressedSubmit())
            {
                FillParentLayout = true,
            };
            buttonPanel.Add(ok);

            var cancel = new UiButton("Cancel (esc)", b => PressedCancel())
            {
                FillParentLayout = true,
            };
            buttonPanel.Add(cancel);

            InputMaxLength = inputMaxLength;
            InputText = new StringBuilder(InputMaxLength);
            InputText.Append(initialValue);
            OnSubmit = onSubmit;
            OnCancel = onCancel;

            this.Open();
        }

        protected override bool OnCancelling()
        {
            OnCancel?.Invoke();
            return base.OnCancelling();
        }

        protected override void OnClosed(bool isUnloading)
        {
            Dispose();
            base.OnClosed(isUnloading);
        }

        bool PressedSubmit()
        {
            if(OnSubmit == null)
                return true;

            OnSubmit.Invoke(InputText.ToString(), out Error);

            if(Error == null)
            {
                Close();
                return true;
            }
            else
                return false;
        }

        void PressedCancel()
        {
            OnCancel?.Invoke();
            Close();
        }

        void Dispose()
        {
            OnSubmit = null;
            OnCancel = null;
        }

        protected override void OnDraw(float transitionAlpha)
        {
            try
            {
                base.OnDraw(transitionAlpha);

                Root.Update();

                Panel.Position = (UiTheme.SafeArea / 2f) - (Panel.Size / 2f);

                Root.Draw();
            }
            catch(Exception e)
            {
                UiCore.Error(e.ToString());
            }
        }
    }
}