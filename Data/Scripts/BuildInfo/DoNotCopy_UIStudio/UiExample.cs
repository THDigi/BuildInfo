#if false
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Input;
using VRageMath;

namespace Digi.ScreenSpaceUI.Example
{
    // Demo: L toggles a window. Nothing is positioned by hand except the window itself: the panel stacks its
    // children vertically, rows are horizontal containers, and the window grows to fit.
    // All numbers are layout units (1 unit = 1 px at 1080p, scaled automatically to the real resolution), and
    // positions are relative to the safe GUI rectangle, so this window looks the same at any resolution.
    // Delete this file (or the descriptor attribute) once you build your own UI.
    //
    // For a window that owns the mouse, build the same tree in a MyModScreen, call root.Update() / root.Draw()
    // from its OnDraw and set root.RequireVisibleCursor = false.

    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class UiExampleSession : MySessionComponentBase
    {
        UiRoot root;
        UiPanel window;
        UiSlider slider;
        UiProgressBar progress;
        UiLabel status;
        int clicks;

        public override void LoadData()
        {
            if(MyAPIGateway.Utilities == null || MyAPIGateway.Utilities.IsDedicated) return;

            root = new UiRoot();

            window = new UiPanel();
            window.Position = new Vector2(200f, 120f);
            window.Size.X = 480f;               // only the width; the height follows the content
            window.FitHeight = true;
            window.Spacing = 12f;
            window.Title = "<c:88CCFF>SEUi</> demo window";
            window.Visible = false;
            root.Add(window);

            // rich text: colours, fonts, sizes, inline sprite, links
            var label = new UiLabel("Mixed <c:red>colours</>, <f:Blue>another font</>, <s:0.7>small</> and " +
                "<c:orange><sprite:Square:1></> an inline sprite or icon <sprite:Conveyor/LargeBlockConveyorPipeJunction>.\nSecond line with a <link:docs>link</> " +
                "and <u>underline</u>. Literal << works.");
            label.Wrap = true;
            label.LinkClicked += (l, id) => SetStatus("Link clicked: " + RichText.Escape(id));
            window.Add(label);

            window.Add(new UiSeparator());

            // a row of two equally wide buttons
            var buttons = new UiContainer();
            buttons.Layout = UiLayout.Horizontal;
            buttons.FitHeight = true;
            var b1 = new UiButton("Click me", OnButton);
            b1.Fill = true;
            var b2 = new UiButton("<c:yellow>Second</>");
            b2.Fill = true;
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
            slider.Fill = true;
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
            for(int i = 1; i <= 25; i++)
            {
                int n = i;
                if(i % 5 == 0) list.Content.Add(new UiButton("Row " + i + " (button)", b => SetStatus("Row " + n)));
                else list.Content.Add(new UiLabel("Row <c:88CCFF>" + i + "</> - scroll with the wheel or drag the bar"));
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
            status.Rich.Parse("<c:gray>Status:</> " + markup);
        }

        BlankModScreen Screen = new BlankModScreen("");

        public override void Draw()
        {
            if(root == null) return;

            var input = MyAPIGateway.Input;
            if(input != null && input.IsNewKeyPressed(MyKeys.L))
            {
                window.Visible = !window.Visible;

                if(window.Visible)
                    Screen.Open();
                else
                    Screen.Close();
            }

            progress.Value = slider.Value / 100f;
            root.Update();
            root.Draw();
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