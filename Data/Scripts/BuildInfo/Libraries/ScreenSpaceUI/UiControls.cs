using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Digi.BuildInfo.Features;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.GUI.TextPanel;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace Digi.ScreenSpaceUI
{
    // UiLabel, UiImage, UiSeparator, UiPanel, UiButton, UiCheckBox, UiSlider, UiProgressBar, UiScrollbar, UiScrollView.
    // Interactive widgets raise events: Click, Toggled, ValueChanged, Scrolled, LinkClicked.
    // Widgets that show text own a UiLabel (a public field) that is not part of the child list, so a stacking
    // parent never lays it out; set its Text / Font / Scale / TextColor like any other label.
    //
    // All sizes you set are layout units (1 unit = 1 px at 1080p, scaled to the real resolution by UiTheme.Scale).
    // Inside OnDraw, Rect / Abs are already window pixels; "s" below is UiTheme.Scale.

    /// <summary>
    /// Rich text (see RichText for the markup). Height always follows the text when AutoSize is on.
    /// Width follows the text too, unless Wrap is on or Align is not LEFT; then it comes from Size.X
    /// (set it, or let a vertical parent stretch it).
    /// </summary>
    public class UiLabel : UiElementBase
    {
        /// <summary>The parsed text, e.g. to read Rich.Size.</summary>
        public readonly RichText Rich = new RichText();

        public string Font = UiTheme.Font;
        /// <summary>The game's text scale (not a layout unit); the game itself scales it with the resolution.</summary>
        public float Scale = UiTheme.TextScale;
        public Color TextColor = UiTheme.Text;
        public bool Wrap;

        /// <summary>Change height based on text size. Affects width if Wrap is false and Align is not LEFT</summary>
        public bool AutoSize = true;

        public TextAlignment Align = TextAlignment.LEFT;

        // TODO: vertical align instead?
        public bool VerticalCenter;

        public event Action<UiLabel, string> LinkClicked;

        Vector2 textOrigin;

        [Obsolete]
        public string Text
        {
            get { return Rich.Text; }
            set { Rich.SetText(value); }
        }

        public UiLabel()
        {
            BlocksMouse = false;
        }

        public UiLabel(string markup) : this()
        {
            Rich.SetText(markup);
        }

        public override void Update()
        {
            BlocksMouse = Rich.HasLinks;
            Rich.DefaultFont = Font;
            Rich.DefaultScale = Scale;
            Rich.LinkColor = UiTheme.LinkText;
            Rich.LinkHoverColor = UiTheme.LinkHover;

            bool useSizeX = Wrap || Align != TextAlignment.LEFT;
            Vector2 s = Rich.Layout(Wrap ? Size.X : float.PositiveInfinity);
            if(AutoSize)
            {
                Size.Y = s.Y;
                if(!useSizeX)
                    Size.X = s.X;
            }
        }

        protected override void OnDraw(MyScreenSpaceLayer layer)
        {
            float oy = Math.Max(0f, VerticalCenter ? (Size.Y - Rich.LayoutSize.Y) * 0.5f : 0f);
            textOrigin = new Vector2(Rect.X, Rect.Y + (float)Math.Round(oy * UiTheme.Scale));

            string hover = (Rich.HasLinks && Hovered && Active) ? Rich.HitTestLink(textOrigin, Rect.Width, Align, UiInput.Cursor) : null;
            Rich.Draw(textOrigin, Rect.Width, Align, Active ? TextColor : UiTheme.TextDisabled, layer, hover);
        }

        public override void OnMouseUp(Vector2 p, bool inside)
        {
            if(!inside || !Rich.HasLinks || LinkClicked == null)
                return;

            string link = Rich.HitTestLink(textOrigin, Rect.Width, Align, p);
            if(link != null)
                LinkClicked?.Invoke(this, link);
        }
    }

    public class UiImage : UiElementBase
    {
        public MyStringId Material;
        public Color Tint = Color.White;
        public Rectangle? Source;
        public float Rotation;

        public UiImage(string material, float width, float height)
        {
            Material = MyStringId.GetOrCompute(material);
            Size = new Vector2(width, height);
            BlocksMouse = false;
        }

        protected override void OnDraw(MyScreenSpaceLayer layer)
        {
            MyScreenSpaceSprite.DrawPixels(Material, Rect, Source, Tint, Rotation, layer);
        }
    }

    /// <summary>Thin horizontal divider like the ones between sections of the terminal.</summary>
    public class UiSeparator : UiElementBase
    {
        public UiSeparator()
        {
            Size.Y = UiTheme.SeparatorHeight;
            BlocksMouse = false;
        }

        protected override void OnDraw(MyScreenSpaceLayer layer)
        {
            UiDraw.Fill(new Rectangle(Rect.X, Rect.Y + Rect.Height / 2, Rect.Width, UiTheme.BorderPx), UiTheme.Divider, layer);
        }
    }

    // ====================================================================== panel

    /// <summary>Window / group background with an optional centred title and divider.</summary>
    public class UiPanel : UiContainer
    {
        public Color Background = UiTheme.PanelFill;
        public Color Border = UiTheme.PanelBorder;
        /// <summary>Layout units.</summary>
        public int CutSize = UiTheme.CutSize;
        public UiCorners Corners = UiTheme.PanelCorners;
        public bool DrawBackground = true;

        public readonly UiLabel TitleLabel = new UiLabel();

        public UiPanel()
        {
            BlocksMouse = true;
            Layout = UiLayout.Vertical;
            Padding = 16f;
            TitleLabel.Align = TextAlignment.CENTER;
            TitleLabel.AutoSize = false;
            TitleLabel.VerticalCenter = true;
            TitleLabel.Scale = UiTheme.TitleScale;
        }

        public UiPanel(string title) : this()
        {
            TitleLabel.Rich.SetText(title);
        }

        public override void Update()
        {
            bool hasTitle = !string.IsNullOrEmpty(TitleLabel.Rich.Text);
            Header = hasTitle ? UiTheme.TitleHeight : 0f;
            if(hasTitle)
            {
                TitleLabel.Active = Active;
                TitleLabel.Size = new Vector2(Size.X, UiTheme.TitleHeight);
                TitleLabel.Update();
            }
            base.Update();
        }

        protected override void OnDraw(MyScreenSpaceLayer layer)
        {
            float s = UiTheme.Scale;
            if(DrawBackground)
            {
                UiDraw.CutBox(Rect, (int)Math.Round(CutSize * s), Corners, Background, Border, UiTheme.BorderPx, layer);
            }

            bool hasTitle = !string.IsNullOrEmpty(TitleLabel.Rich.Text);
            if(hasTitle)
            {
                TitleLabel.Draw(layer, Abs);
                int pad = (int)Math.Round(Padding * s);
                UiDraw.Fill(new Rectangle(Rect.X + pad, Rect.Y + (int)Math.Round(UiTheme.TitleHeight * s),
                    Rect.Width - 2 * pad, UiTheme.BorderPx), UiTheme.Divider, layer);
            }
        }
    }

    public class UiButton : UiElementBase
    {
        public readonly UiLabel Label = new UiLabel();

        public event Action<UiButton> Click;

        public UiButton(string markup, Action<UiButton> onClick = null)
        {
            Size.Y = UiTheme.ButtonHeight;
            Label.Rich.SetText(markup);
            Label.Align = TextAlignment.CENTER;
            Label.AutoSize = false;
            Label.VerticalCenter = true;
            if(onClick != null) Click += onClick;
        }

        public override void Update()
        {
            Label.Active = Active;
            Label.Size = Size;
            Label.Update();
        }

        protected override void OnDraw(MyScreenSpaceLayer layer)
        {
            Color fill = UiTheme.ButtonFill;
            Color border = UiTheme.ButtonBorder;

            if(Active)
            {
                if(Pressed)
                    fill = UiTheme.ButtonPressedFill;
                else if(Selected)
                    fill = UiTheme.ButtonSelectedFill;
                else if(Hovered)
                    fill = UiTheme.ButtonHoverFill;

                if(Hovered || Pressed)
                    border = UiTheme.ButtonHoverBorder;
            }
            else
                fill = UiTheme.ButtonDisabledFill;

            UiDraw.CutBox(Rect, UiTheme.CutPx, UiTheme.ButtonCorners, fill, border, UiTheme.BorderPx, layer);
            Label.Draw(layer, Abs);
        }

        public override void OnMouseUp(Vector2 p, bool inside)
        {
            if(inside && Active)
                Click?.Invoke(this);
        }
    }

    public class UiCheckBox : UiElementBase
    {
        const float boxSize = 20f;
        const float labelGap = 10f;

        public readonly UiLabel Label = new UiLabel();
        public bool Checked;

        public event Action<UiCheckBox> Toggled;

        public UiCheckBox(string markup, bool isChecked = false, Action<UiCheckBox> onToggled = null)
        {
            Size.Y = UiTheme.CheckBoxHeight;
            Checked = isChecked;
            Label.Rich.SetText(markup);
            Label.AutoSize = true;
            Label.VerticalCenter = true;
            Label.Wrap = true;
            Toggled = onToggled;
        }

        public override void Update()
        {
            Label.Active = Active;
            Label.Position = new Vector2(boxSize + labelGap, 0f);
            Label.Size.X = Math.Max(0f, Size.X - boxSize - labelGap);
            Label.Update();
            Size.Y = Label.Size.Y;
        }

        protected override void OnDraw(MyScreenSpaceLayer layer)
        {
            float s = UiTheme.Scale;
            int side = (int)Math.Round(boxSize * s);
            var box = new Rectangle(Rect.X, Rect.Y + (Rect.Height - side) / 2, side, side);
            Color border = (Active && (Hovered || Pressed)) ? UiTheme.ButtonHoverBorder : UiTheme.ButtonBorder;
            UiDraw.CutBox(box, 0, UiCorners.None, Active ? UiTheme.ButtonFill : UiTheme.ButtonDisabledFill, border, UiTheme.BorderPx, layer);
            if(Checked)
            {
                int inset = (int)Math.Round(4f * s);
                UiDraw.Fill(new Rectangle(box.X + inset, box.Y + inset, box.Width - 2 * inset, box.Height - 2 * inset),
                    Active ? UiTheme.Accent : UiTheme.ScrollThumb, layer);
            }
            Label.Draw(layer, Abs);
        }

        public override void OnMouseUp(Vector2 p, bool inside)
        {
            if(!inside || !Active)
                return;

            Checked = !Checked;
            Toggled?.Invoke(this);
        }
    }

    /// <summary>Horizontal slider in the game's boxed style. Value is clamped (and snapped to Step) every frame.</summary>
    public class UiSlider : UiElementBase
    {
        const float thumbWidth = 12f;
        const float trackInset = 10f;

        public float Min;
        public float Max = 1f;
        public float Value;
        /// <summary>0 = continuous.</summary>
        public float Step;
        public bool ShowValue;
        /// <summary>.NET numeric format, e.g. "0", "0.0", "0.0'%'".</summary>
        public string ValueFormat = "0.##";
        /// <summary>Layout units reserved at the right for the value text.</summary>
        public float ValueWidth = 72f;
        public readonly UiLabel ValueLabel = new UiLabel();

        /// <summary>Raised only for changes made with the mouse.</summary>
        public event Action<UiSlider> ValueChanged;

        float shownValue = float.NaN;
        string shownFormat;

        public UiSlider(float min, float max, float value, Action<UiSlider> onChanged = null)
        {
            Size.Y = UiTheme.SliderHeight;
            Min = min;
            Max = max;
            Value = value;
            ValueLabel.Align = TextAlignment.RIGHT;
            ValueLabel.AutoSize = false;
            ValueLabel.VerticalCenter = true;
            ValueChanged = onChanged;
        }

        public override void Update()
        {
            if(Step > 0f) Value = Min + (float)Math.Round((Value - Min) / Step) * Step;
            if(Value > Max) Value = Max;
            if(Value < Min) Value = Min;

            if(!ShowValue)
                return;

            if(Value != shownValue || ValueFormat != shownFormat)
            {
                shownValue = Value;
                shownFormat = ValueFormat;
                ValueLabel.Rich.SetText(Value.ToString(ValueFormat, CultureInfo.InvariantCulture));
            }

            ValueLabel.Active = Active;
            ValueLabel.Position = new Vector2(Size.X - ValueWidth, 0f);
            ValueLabel.Size = new Vector2(ValueWidth, Size.Y);
            ValueLabel.Update();
        }

        void SetFromCursor(Vector2 p)
        {
            float s = UiTheme.Scale;
            float boxWidth = Rect.Width - (ShowValue ? ValueWidth * s : 0f);
            float span = boxWidth - (2f * trackInset + thumbWidth) * s;
            if(span <= 0f) return;

            float t = (p.X - Abs.X - (trackInset + thumbWidth * 0.5f) * s) / span;
            if(t < 0f) t = 0f;
            if(t > 1f) t = 1f;

            float v = Min + t * (Max - Min);
            if(Step > 0f) v = Min + (float)Math.Round((v - Min) / Step) * Step;
            if(v == Value) return;
            Value = v;
            ValueChanged?.Invoke(this);
        }

        public override void OnMouseDown(Vector2 p) { SetFromCursor(p); }
        public override void OnMouseDrag(Vector2 p) { if(Pressed) SetFromCursor(p); }

        protected override void OnDraw(MyScreenSpaceLayer layer)
        {
            float s = UiTheme.Scale;
            bool lit = Active && (Hovered || Pressed);

            var box = new Rectangle(Rect.X, Rect.Y, Rect.Width - (ShowValue ? (int)Math.Round(ValueWidth * s) : 0), Rect.Height);
            UiDraw.CutBox(box, 0, UiCorners.None, Active ? UiTheme.ButtonFill : UiTheme.ButtonDisabledFill,
                lit ? UiTheme.ButtonHoverBorder : UiTheme.ButtonBorder, UiTheme.BorderPx, layer);

            int inset = (int)Math.Round(trackInset * s);
            int thumbW = Math.Max(2, (int)Math.Round(thumbWidth * s));
            int trackX = box.X + inset;
            int trackW = box.Width - 2 * inset;
            float t = Max > Min ? (Value - Min) / (Max - Min) : 0f;
            int thumbX = trackX + (int)Math.Round(t * (trackW - thumbW));
            int trackH = Math.Max(2, (int)Math.Round(4f * s));
            int pad = (int)Math.Round(8f * s);

            UiDraw.Fill(new Rectangle(trackX, box.Y + (box.Height - trackH) / 2, trackW, trackH),
                lit ? UiTheme.SliderLit : UiTheme.SliderTrack, layer);
            UiDraw.Fill(new Rectangle(thumbX, box.Y + pad, thumbW, box.Height - 2 * pad),
                lit ? UiTheme.SliderLit : UiTheme.SliderThumb, layer);

            if(ShowValue) ValueLabel.Draw(layer, Abs);
        }
    }

    public class UiProgressBar : UiElementBase
    {
        public readonly UiLabel Label = new UiLabel();
        /// <summary>0..1</summary>
        public float Value;
        public Color FillColor = UiTheme.Accent;

        public UiProgressBar()
        {
            Size.Y = UiTheme.ProgressHeight;
            BlocksMouse = false;
            Label.Align = TextAlignment.CENTER;
            Label.AutoSize = false;
            Label.VerticalCenter = true;
        }

        public override void Update()
        {
            Label.Active = Active;
            Label.Size = Size;
            Label.Update();
        }

        protected override void OnDraw(MyScreenSpaceLayer layer)
        {
            UiDraw.CutBox(Rect, UiTheme.CutPx, UiTheme.ButtonCorners, UiTheme.ScrollTrack, UiTheme.ButtonBorder, UiTheme.BorderPx, layer);

            float v = MathHelper.Saturate(Value); // cap between 0 and 1
            int inset = UiTheme.BorderPx + (int)Math.Round(2f * UiTheme.Scale);
            int w = (int)Math.Round((Rect.Width - 2 * inset) * v);
            if(w > 0)
                UiDraw.Fill(new Rectangle(Rect.X + inset, Rect.Y + inset, w, Rect.Height - 2 * inset), FillColor, layer);

            Label.Draw(layer, Abs);
        }
    }

    /// <summary>
    /// Vertical scrollbar. Standalone-usable: set ViewSize and ContentSize (layout units), read Offset,
    /// listen to Scrolled. Offset is clamped in Update; it may be assigned freely.
    /// </summary>
    public class UiScrollbar : UiElementBase
    {
        const float minThumb = 24f;
        const float thumbInset = 2f;

        public float ViewSize;
        public float ContentSize;
        public float Offset;

        public event Action<UiScrollbar> Scrolled;

        bool dragging;
        float grab;
        float lastOffset;

        /// <summary>Thumb position and length along the track, in layout units.</summary>
        void GetThumb(out float top, out float length)
        {
            float content = ContentSize > 1f ? ContentSize : 1f;
            length = Size.Y * ViewSize / content;
            if(length < minThumb) length = minThumb;
            if(length > Size.Y) length = Size.Y;
            float max = ContentSize - ViewSize;
            top = max > 0f ? (Size.Y - length) * (Offset / max) : 0f;
        }

        public override void Update()
        {
            float max = ContentSize - ViewSize;
            if(max < 0f) max = 0f;
            if(Offset > max) Offset = max;
            if(Offset < 0f) Offset = 0f;
            if(Offset != lastOffset)
            {
                lastOffset = Offset;
                Scrolled?.Invoke(this);
            }
        }

        public override void OnMouseDown(Vector2 p)
        {
            float top, length;
            GetThumb(out top, out length);
            float local = (p.Y - Abs.Y) / UiTheme.Scale;
            if(local >= top && local < top + length)
            {
                dragging = true;
                grab = local - top;
            }
            else
            {
                float page = ViewSize * 0.9f;
                Offset += local < top ? -page : page;
            }
        }

        public override void OnMouseDrag(Vector2 p)
        {
            if(!dragging) return;
            float top, length;
            GetThumb(out top, out length);
            float free = Size.Y - length;
            float max = ContentSize - ViewSize;
            if(free > 0f && max > 0f) Offset = ((p.Y - Abs.Y) / UiTheme.Scale - grab) / free * max;
        }

        public override void OnMouseUp(Vector2 p, bool inside) { dragging = false; }

        protected override void OnDraw(MyScreenSpaceLayer layer)
        {
            float s = UiTheme.Scale;
            UiDraw.Fill(Rect, UiTheme.ScrollTrack, layer);

            float top, length;
            GetThumb(out top, out length);
            int inset = (int)Math.Round(thumbInset * s);
            UiDraw.Fill(new Rectangle(Rect.X + inset, Rect.Y + (int)Math.Round(top * s), Math.Max(0, Rect.Width - 2 * inset),
                (int)Math.Round(length * s)), (dragging || Hovered) ? UiTheme.ScrollThumbHover : UiTheme.ScrollThumb, layer);
        }
    }

    /// <summary>
    /// Clipped viewport with a scrollbar. Add children to Content, which is a vertical stack that grows to fit
    /// them. The mouse wheel scrolls; the bar only shows when the content is taller than the view.
    /// Give the view itself a height (Size.Y, or Fill inside a vertical parent).
    /// </summary>
    public class UiScrollView : UiPanel
    {
        public readonly UiContainer Content = new UiContainer();
        public readonly UiScrollbar Bar = new UiScrollbar();

        public UiScrollView()
        {
            Background = UiTheme.ListFill;
            Layout = UiLayout.None;
            Padding = 0f;
            Content.Layout = UiLayout.Vertical;
            Content.FitHeight = true;
            Content.Padding = 6f;
            Bar.Visible = false;
        }

        [Obsolete("WARNING: use Content instead!")]
        public void Add(UiElementBase e) => base.Add(e);

        public override void Update()
        {
            Content.Active = Active && Content.Enabled;
            Bar.Active = Active && Bar.Enabled;

            float viewH = Size.Y - 2f;
            bool needBar = Content.Size.Y > viewH + 0.5f;

            Content.Size.X = Size.X - 2f - (needBar ? UiTheme.ScrollbarWidth : 0f);
            Content.Update(); // sets Content.Size.Y

            Bar.Visible = needBar;
            Bar.Position = new Vector2(Size.X - UiTheme.ScrollbarWidth - 1f, 1f);
            Bar.Size = new Vector2(UiTheme.ScrollbarWidth, viewH);
            Bar.ViewSize = viewH;
            Bar.ContentSize = Content.Size.Y > viewH ? Content.Size.Y : viewH;
            Bar.Update(); // clamps Offset

            Content.Position = new Vector2(1f, 1f - Bar.Offset);
        }

        public override void Draw(MyScreenSpaceLayer layer, Vector2 origin)
        {
            if(!Visible)
                return;

            Place(origin);
            OnDraw(layer);

            int b = UiTheme.BorderPx;
            var clip = new Rectangle(Rect.X + b, Rect.Y + b, Math.Max(0, Rect.Width - 2 * b), Math.Max(0, Rect.Height - 2 * b));
            using(MyScreenSpace.UsingScissorRectanglePixels(clip, layer))
            {
                Content.Draw(layer, Abs);
            }

            Bar.Draw(layer, Abs);
        }

        public override bool OnMouseWheel(int delta)
        {
            if(Bar.ContentSize <= Bar.ViewSize)
                return false;

            Bar.Offset -= delta / 120f * UiTheme.WheelStep;
            return true;
        }
    }

    public class UiInputTextBox : UiElementBase
    {
        public readonly UiLabel Text = new UiLabel();

        public bool AllowMultiline = false;

        readonly StringBuilder Input;
        readonly int MaxLength;

        int BackspaceCooldown = 0;
        int Blinker = 0;

        public UiInputTextBox(string initialValue = null, int inputMaxLength = 128)
        {
            Size.Y = UiTheme.ButtonHeight;

            if(!string.IsNullOrEmpty(initialValue))
                Input.AppendEscapedRich(initialValue);

            Text.Align = TextAlignment.LEFT;
            Text.AutoSize = false;
            Text.VerticalCenter = true;

            MaxLength = inputMaxLength;
            Input = new StringBuilder(inputMaxLength);
        }

        public override void Update()
        {
            if(BackspaceCooldown > 0)
                BackspaceCooldown--;

            if(Active && Selected)
            {
                foreach(char c in MyAPIGateway.Input.TextInput)
                {
                    // got hints from MyGuiControlMultilineEditableText
                    if(char.IsControl(c))
                    {
                        switch(c)
                        {
                            //case '\u001a':
                            //    Undo();
                            //    break;
                            //case '\u0019':
                            //    Redo();
                            //    break;
                            case '\b':
                                if(Input.Length > 0) Input.Length--;
                                break;
                            case '\u007f': // ctrl+backspace
                                if(Input.Length > 0)
                                {
                                    // remove whole words
                                    int idx = Input.Length - 1;
                                    while(idx > 0 && !char.IsWhiteSpace(Input[idx]))
                                        idx--;

                                    Input.Length = idx;
                                }
                                break;
                            case '\r':
                                if(AllowMultiline)
                                {
                                    if(Input.Length + 1 < MaxLength)
                                        Input.Append('\n');
                                }
                                else
                                {
                                    // shift+enter to submit for multiline?
                                }
                                break;
                            case '\t':
                                if(Input.Length + 4 < MaxLength)
                                    Input.Append(' ', 4);
                                break;
                        }
                        continue;
                    }

                    if(Input.Length + 1 < MaxLength)
                        Input.Append(c);
                }
            }

            if(++Blinker > 40)
                Blinker = 0;

            string blinkerStr = (Active && Selected && Blinker > 20 ? "<c:gray>_" : "<c:0,0,0,0>_");
            Text.Rich.SetText(RichText.Escape(Input.ToString()) + blinkerStr);
            Text.Active = Active;
            Text.Size = Size;
            Text.Update();
        }

        protected override void OnDraw(MyScreenSpaceLayer layer)
        {
            Color fill = UiTheme.ButtonFill;
            Color border = UiTheme.ButtonBorder;

            if(Active)
            {
                if(Pressed)
                    fill = UiTheme.ButtonPressedFill;
                else if(Selected)
                    fill = UiTheme.ButtonSelectedFill;
                else if(Hovered)
                    fill = UiTheme.ButtonHoverFill;

                if(Hovered || Pressed)
                    border = UiTheme.ButtonHoverBorder;
            }
            else
                fill = UiTheme.ButtonDisabledFill;

            UiDraw.CutBox(Rect, UiTheme.CutPx, UiTheme.ButtonCorners, fill, border, UiTheme.BorderPx, layer);

            int b = UiTheme.BorderPx;
            var clip = new Rectangle(Rect.X + b, Rect.Y + b, Math.Max(0, Rect.Width - 2 * b), Math.Max(0, Rect.Height - 2 * b));
            using(MyScreenSpace.UsingScissorRectanglePixels(clip, layer))
            {
                Text.Draw(layer, Abs);
            }
        }

        public override void OnMouseUp(Vector2 p, bool inside)
        {
            if(inside && Active)
            {
            }
        }
    }
}
