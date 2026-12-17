#if false
using System;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Input;
using VRageMath;

namespace Digi.ScreenSpaceUI.Example
{
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class UiExampleSession : MySessionComponentBase
    {
        UiRoot root;
        UiPanel window;
        UiSlider slider;
        UiProgressBar progress;
        UiLabel status;
        int clicks;

        void CreateUI()
        {
            root = new UiRoot();

            window = new UiPanel();
            window.Position = new Vector2(200f, 120f);
            window.Size.X = 480f; // only the width; the height follows the content
            window.FitHeight = true;
            window.Spacing = 12f;
            window.TitleLabel.Rich.SetText("<c:88CCFF>SEUi</> demo window");
            window.Visible = false;
            root.Add(window);

            // rich text: colours, fonts, sizes, inline sprite, links
            var label = new UiLabel("Mixed <c:red>colours</>, <f:Blue>another font</>, <s:0.7>small</> and " +
                "<c:orange><sprite:Square:1></> an inline sprite or icon <sprite:Conveyor/LargeBlockConveyorPipeJunction>.\nSecond line with a <link:docs>link</> " +
                "and <u>underline</>. Literal << works, and > is fine without escape.");
            label.Wrap = true;
            label.LinkClicked += (l, id) => SetStatus("Link clicked: " + RichText.Escape(id));
            window.Add(label);

            window.Add(new UiSeparator());

            // a row of two equally wide buttons
            var buttons = new UiContainer();
            buttons.Layout = UiLayout.Horizontal;
            buttons.FitHeight = true;
            var b1 = new UiButton("Click me", "some helpful message", OnButton);
            b1.FillParentLayout = true;
            var b2 = new UiButton("<c:yellow>Second</>");
            b2.FillParentLayout = true;
            b2.Tooltip = "tooltip? yes.";
            b2.Click += b => SetStatus("Second button");
            buttons.Add(b1);
            buttons.Add(b2);
            window.Add(buttons);

            window.Add(new UiCheckBox("Enable second button", true, c => b2.Enabled = c.Checked));

            // label column + slider that fills the rest of the row
            var row = new UiContainer();
            row.Layout = UiLayout.Horizontal;
            row.FitHeight = true;
            var name = new UiLabel("Volume");
            name.Wrap = true;                   // width comes from Size.X, giving a fixed label column
            name.Size.X = 150f;
            slider = new UiSlider(0f, 100f, 40f, s => SetStatus("Slider = " + s.Value));
            slider.Step = 1f;
            slider.ShowValue = true;
            slider.ValueFormat = "0'%'";
            slider.FillParentLayout = true;
            row.Add(name);
            row.Add(slider);
            window.Add(row);

            progress = new UiProgressBar();
            window.Add(progress);

            status = new UiLabel("<c:gray>Status: idle</>");
            window.Add(status);

            // scroll view: a fixed height, the rows inside stack automatically
            var list = new UiScrollView();
            list.Size.Y = 160f;
            var content = list.Content;
            for(int i = 1; i <= 25; i++)
            {
                int n = i;
                if(i % 5 == 0) content.Add(new UiButton("Row " + i + " (button)", null, b => SetStatus("Row " + n)));
                else content.Add(new UiLabel("Row <c:88CCFF>" + i + "</> - scroll with the wheel or drag the bar"));
            }
            window.Add(list);
        }

        void OnButton(UiButton b)
        {
            clicks++;
            SetStatus("Clicked " + clicks + " time(s)");
        }

        void SetStatus(string markup)
        {
            status.Rich.SetText("<c:gray>Status:</> " + markup);
        }

        // bad example...
        BlankModScreen Screen = new BlankModScreen("");
        Transition Transition;
        bool Opened = false;

        public override void Draw()
        {
            try
            {
                var input = MyAPIGateway.Input;
                if(input != null && input.IsNewKeyPressed(MyKeys.L))
                {
                    Opened = !Opened;

                    if(Opened)
                    {
                        if(root == null)
                            CreateUI();

                        Screen.Open();
                        Transition.Open();
                    }
                    else
                    {
                        Screen.Close();
                        Transition.Close();
                    }
                }

                if(root == null)
                    return;

                if(Opened)
                {
                    window.Visible = true;
                }
                else if(Transition.FinishedFadingOut)
                {
                    window.Visible = false;
                }

                if(window.Visible)
                {
                    float transitionAlpha = Transition.Alpha;
                    progress.Value = slider.Value / 100f;
                    root.Update();
                    root.Draw(transitionAlpha);
                }
            }
            catch(Exception e)
            {
                UiCore.Error(e.ToString());
            }
        }

        protected override void UnloadData()
        {
            root = null;
        }
    }

    class BlankModScreen : MyModScreen
    {
        public BlankModScreen(string name, Vector2? position = null, Vector2? size = null, Vector4? backgroundColor = null, string backgroundTexture = null, bool isTopMost = false) : base(name, position, size, backgroundColor, backgroundTexture, isTopMost)
        {
            this.DrawMouseCursor = true;
            this.PausesGameInSinglePlayer = false;
        }
    }
}
#endif