using System;
using System.Globalization;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace Digi.ScreenSpaceUI
{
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
    public class UiLabel : UiElementBase, IUiEditor_TextInput
    {
        /// <summary>The parsed text, e.g. to read Rich.Size.</summary>
        public readonly RichText Rich = new RichText();

        UiLabel IUiEditor_TextInput.Label => this;

        public string Font = UiTheme.Font;
        /// <summary>The game's text scale (not a layout unit); the game itself scales it with the resolution.</summary>
        public float Scale = UiTheme.TextScale;

        /// <summary>Word-wrap to next lines if too wide.</summary>
        public bool Wrap = false;

        /// <summary>Whether word wrap is allowed to split words</summary>
        public bool WrapSplitWords = false;

        /// <summary>Change height based on text size. Affects width if Wrap is false and Align is not LEFT</summary>
        public bool AutoSize = true;

        public TextAlignment Align = TextAlignment.LEFT;

        // TODO: vertical align instead?
        public bool VerticalCenter;

        public event Action<UiLabel, string> LinkClicked;

        Vector2 textOrigin;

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
            base.Update();

            BlocksMouse = Rich.HasLinks || !string.IsNullOrEmpty(Tooltip);
            Rich.DefaultFont = Font;
            Rich.DefaultScale = Scale;
            Rich.LinkColor = UiTheme.LinkText;
            Rich.LinkHoverColor = UiTheme.LinkHover;

            bool useSizeX = Wrap || Align != TextAlignment.LEFT;
            Vector2 s = Rich.Layout(Wrap ? Size.X : float.PositiveInfinity, WrapSplitWords);
            if(AutoSize)
            {
                Size.Y = s.Y;
                if(!useSizeX)
                    Size.X = s.X;
            }
        }

        protected override void OnDraw(DrawArgs args)
        {
            float oy = Math.Max(0f, VerticalCenter ? (Size.Y - Rich.LayoutSize.Y) * 0.5f : 0f);
            textOrigin = new Vector2(Rect.X, Rect.Y + (float)Math.Round(oy * UiTheme.Scale));

            string hover = (Rich.HasLinks && Hovered && Active) ? Rich.HitTestLink(textOrigin, Rect.Width, Align, UiInput.Cursor) : null;

            Rich.Draw(args.Layer, textOrigin, Align, Rect.Width, hover, args.ForegroundAlpha, grayscale: !Active);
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
        /// <summary>Can be one of (found in this order):<list type="number">
        /// <item>TransparentMaterial definition subtypeId</item>
        /// <item>LCDTexture definition subtypeId</item>
        /// <item>GUITexture definition subtypeId</item>
        /// <item>"TypeId/SubtypeId" of a definition to use its Icons[0]</item>
        /// <item><see cref="IMyGeneratedTexture.Name"/></item>
        /// </list></summary>
        public MyStringId Material;

        /// <summary>Color multiplier</summary>
        public Color Tint = Color.White;

        /// <summary>Pixel region of the texture to use. Null to use the entire texture.</summary>
        public Rectangle? UV;

        /// <summary>Clockwise radians</summary>
        public float Rotation;

        public UiImage(string material, float width, float height)
        {
            Material = MyStringId.GetOrCompute(material);
            Size = new Vector2(width, height);
            BlocksMouse = false;
        }

        protected override void OnDraw(DrawArgs args)
        {
            MyScreenSpaceSprite.DrawPixels(Material, Rect, UV, UiTheme.TA(Tint, args.ForegroundAlpha), Rotation, args.Layer);

            GenericSelectionDraw(args.ForegroundAlpha, args.Layer);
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

        protected override void OnDraw(DrawArgs args)
        {
            UiDraw.Fill(new Rectangle(Rect.X, Rect.Y + Rect.Height / 2, Rect.Width, UiTheme.BorderPx), UiTheme.Divider * args.BackgroundAlpha, args.Layer);
        }
    }

    /// <summary>Window / group background with an optional centred title and divider.</summary>
    public class UiPanel : UiContainer, IUiEditor_Corners, IUiEditor_TextInput
    {
        public Color Background = UiTheme.PanelFill;
        public Color Border = UiTheme.PanelBorder;

        public UiCorners Corners { get; set; } = UiCorners.None;
        /// <summary>Layout units.</summary>
        public int CutSize = UiTheme.CutSize;

        public bool DrawBackground = true;
        public bool UsePlayerOpacity = true;

        public readonly UiLabel TitleLabel = new UiLabel();
        UiLabel IUiEditor_TextInput.Label => TitleLabel;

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

        // custom hit for the title label which is not parented
        public override UiElementBase HitTest(Vector2 p, Vector2 origin)
        {
            var hit = base.HitTest(p, origin);
            if(hit == this)
                hit = TitleLabel.HitTest(p, origin) ?? hit;

            return hit;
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

        protected override void OnDraw(DrawArgs args)
        {
            float s = UiTheme.Scale;
            if(DrawBackground)
            {
                Color bgColor = Background;
                Color borderColor = Border;

                if(UsePlayerOpacity)
                    bgColor = UiTheme.TA(bgColor, UiTheme.OpacityUIBg);

                UiTheme.TA(args.BackgroundAlpha, ref bgColor, ref borderColor);
                UiDraw.CutBox(Rect, (int)Math.Round(CutSize * s), Corners, bgColor, borderColor, UiTheme.BorderPx, args.Layer);
            }

            bool hasTitle = !string.IsNullOrEmpty(TitleLabel.Rich.Text);
            if(hasTitle)
            {
                TitleLabel.Draw(PositionAbs, args);

                int pad = (int)Math.Round(Padding * s);
                UiDraw.Fill(new Rectangle(Rect.X + pad, Rect.Y + (int)Math.Round(UiTheme.TitleHeight * s),
                    Rect.Width - 2 * pad, UiTheme.BorderPx), UiTheme.Divider, args.Layer);
            }
        }
    }

    public class UiButton : UiElementBase, IUiEditor_Corners, IUiEditor_TextInput
    {
        public readonly UiLabel Label = new UiLabel();
        public UiCorners Corners { get; set; } = UiCorners.None;
        UiLabel IUiEditor_TextInput.Label => Label;

        /// <summary>Optional color multiplier for the background and border</summary>
        public Color? Tint;

        public event Action<UiButton> Click;

        public UiButton(string label = null, string tooltip = null, Action<UiButton> onClick = null)
        {
            Size = new Vector2(UiTheme.DefaultWidth, UiTheme.ButtonHeight);
            if(!string.IsNullOrEmpty(label))
                Label.Rich.SetText(label);

            Label.Align = TextAlignment.CENTER;
            Label.AutoSize = false;
            Label.VerticalCenter = true;

            Tooltip = tooltip;
            if(onClick != null)
                Click += onClick;
        }

        public override void Update()
        {
            base.Update();
            Label.Active = Active;
            Label.Size = Size;
            Label.Update();
        }

        protected override void OnDraw(DrawArgs args)
        {
            Color fillColor = UiTheme.ButtonFill;
            Color borderColor = UiTheme.ButtonBorder;

            if(Active)
            {
                if(Pressed)
                    fillColor = UiTheme.ButtonPressedFill;
                else if(Selected)
                    fillColor = UiTheme.ButtonSelectedFill;
                else if(Hovered)
                    fillColor = UiTheme.ButtonHoverFill;

                if(Hovered || Pressed)
                    borderColor = UiTheme.ButtonHoverBorder;
            }
            else
                fillColor = UiTheme.ButtonDisabledFill;

            if(Tint.HasValue)
            {
                var tint = Tint.Value.ToVector4();
                fillColor = new Color(fillColor.ToVector4() * tint);
                borderColor = new Color(borderColor.ToVector4() * tint);
            }

            UiTheme.TA(args.ForegroundAlpha, ref fillColor, ref borderColor);
            UiDraw.CutBox(Rect, UiTheme.CutPx, Corners, fillColor, borderColor, UiTheme.BorderPx, args.Layer);

            using(MyScreenSpace.UsingScissorRectanglePixels(Rect, args.Layer))
            {
                Label.Draw(PositionAbs, args);
            }

            GenericSelectionDraw(args.ForegroundAlpha, args.Layer);
        }

        public override void OnMouseUp(Vector2 p, bool inside)
        {
            if(inside && Active)
                Click?.Invoke(this);
        }
    }

    public class UiCheckBox : UiElementBase, IUiEditor_Corners, IUiEditor_TextInput
    {
        const float boxSize = 20f;
        const float labelGap = 10f;

        public readonly UiLabel Label = new UiLabel();
        UiLabel IUiEditor_TextInput.Label => Label;
        public UiCorners Corners { get; set; } = UiCorners.None;
        public bool Checked;

        public event Action<UiCheckBox> Toggled;

        public UiCheckBox(string markup, bool isChecked = false, Action<UiCheckBox> onToggled = null)
        {
            Size = new Vector2(UiTheme.DefaultWidth, UiTheme.CheckBoxHeight);
            Checked = isChecked;
            Label.Rich.SetText(markup);
            Label.AutoSize = true;
            Label.VerticalCenter = true;
            Label.Wrap = true;
            Toggled = onToggled;
        }

        public override void Update()
        {
            base.Update();
            Label.Active = Active;
            Label.Position = new Vector2(boxSize + labelGap, 0f);
            Label.Size.X = Math.Max(0f, Size.X - boxSize - labelGap);
            Label.Update();
            Size.Y = Label.Size.Y;
        }

        protected override void OnDraw(DrawArgs args)
        {
            float s = UiTheme.Scale;
            int side = (int)Math.Round(boxSize * s);
            var box = new Rectangle(Rect.X, Rect.Y + (Rect.Height - side) / 2, side, side);

            Color fillColor = Active ? UiTheme.ButtonFill : UiTheme.ButtonDisabledFill;
            Color borderColor = (Active && (Hovered || Pressed)) ? UiTheme.ButtonHoverBorder : UiTheme.ButtonBorder;
            UiTheme.TA(args.ForegroundAlpha, ref fillColor, ref borderColor);

            UiDraw.CutBox(box, UiTheme.CutPx, Corners, fillColor, borderColor, UiTheme.BorderPx, args.Layer);

            if(Checked)
            {
                int inset = (int)Math.Round(4f * s);
                var color = UiTheme.TA(Active ? UiTheme.Accent : UiTheme.ScrollThumb, args.ForegroundAlpha);
                UiDraw.Fill(new Rectangle(box.X + inset, box.Y + inset, box.Width - 2 * inset, box.Height - 2 * inset), color, args.Layer);
            }

            Label.Draw(PositionAbs, args);

            GenericSelectionDraw(args.ForegroundAlpha, args.Layer);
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
            Size = new Vector2(UiTheme.DefaultWidth, UiTheme.SliderHeight);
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
            base.Update();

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

            float t = (p.X - PositionAbs.X - (trackInset + thumbWidth * 0.5f) * s) / span;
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

        protected override void OnDraw(DrawArgs args)
        {
            float s = UiTheme.Scale;
            bool lit = Active && (Hovered || Pressed);

            var box = new Rectangle(Rect.X, Rect.Y, Rect.Width - (ShowValue ? (int)Math.Round(ValueWidth * s) : 0), Rect.Height);

            Color fillColor = Active ? UiTheme.ButtonFill : UiTheme.ButtonDisabledFill;
            Color borderColor = lit ? UiTheme.ButtonHoverBorder : UiTheme.ButtonBorder;
            UiTheme.TA(args.ForegroundAlpha, ref fillColor, ref borderColor);
            UiDraw.CutBox(box, 0, UiCorners.None, fillColor, borderColor, UiTheme.BorderPx, args.Layer);

            int inset = (int)Math.Round(trackInset * s);
            int thumbW = Math.Max(2, (int)Math.Round(thumbWidth * s));
            int trackX = box.X + inset;
            int trackW = box.Width - 2 * inset;
            float t = Max > Min ? (Value - Min) / (Max - Min) : 0f;
            int thumbX = trackX + (int)Math.Round(t * (trackW - thumbW));
            int trackH = Math.Max(2, (int)Math.Round(4f * s));
            int pad = (int)Math.Round(8f * s);

            UiDraw.Fill(new Rectangle(trackX, box.Y + (box.Height - trackH) / 2, trackW, trackH),
                UiTheme.TA(lit ? UiTheme.SliderLit : UiTheme.SliderTrack, args.ForegroundAlpha), args.Layer);
            UiDraw.Fill(new Rectangle(thumbX, box.Y + pad, thumbW, box.Height - 2 * pad),
                UiTheme.TA(lit ? UiTheme.SliderLit : UiTheme.SliderThumb, args.ForegroundAlpha), args.Layer);

            if(ShowValue)
                ValueLabel.Draw(PositionAbs, args);

            if(Selected && IsVisible)
            {
                UiDraw.CutBorder(box, 0, UiCorners.None, 1, UiTheme.TA(UiTheme.BorderSelected, args.ForegroundAlpha), args.Layer);
            }
        }
    }

    public class UiProgressBar : UiElementBase, IUiEditor_Corners, IUiEditor_TextInput
    {
        public readonly UiLabel Label = new UiLabel();
        UiLabel IUiEditor_TextInput.Label => Label;
        /// <summary>0..1</summary>
        public float Value;
        public Color FillColor = UiTheme.Accent;
        public UiCorners Corners { get; set; } = UiCorners.None;

        public UiProgressBar()
        {
            Size = new Vector2(UiTheme.DefaultWidth, UiTheme.ProgressHeight);
            BlocksMouse = false;
            Label.Align = TextAlignment.CENTER;
            Label.AutoSize = false;
            Label.VerticalCenter = true;
        }

        public override void Update()
        {
            base.Update();
            Label.Active = Active;
            Label.Size = Size;
            Label.Update();
        }

        protected override void OnDraw(DrawArgs args)
        {
            Color fillColor = UiTheme.ScrollTrack;
            Color borderColor = UiTheme.ButtonBorder;
            UiTheme.TA(args.ForegroundAlpha, ref fillColor, ref borderColor);
            UiDraw.CutBox(Rect, UiTheme.CutPx, Corners, fillColor, borderColor, UiTheme.BorderPx, args.Layer);

            float v = MathHelper.Saturate(Value); // cap between 0 and 1
            int inset = UiTheme.BorderPx + (int)Math.Round(2f * UiTheme.Scale);
            int w = (int)Math.Round((Rect.Width - 2 * inset) * v);
            if(w > 0)
                UiDraw.Fill(new Rectangle(Rect.X + inset, Rect.Y + inset, w, Rect.Height - 2 * inset), FillColor, args.Layer);

            Label.Draw(PositionAbs, args);
        }
    }

    /// <summary>
    /// Vertical scrollbar. Standalone-usable: set ViewSize and ContentSize (layout units), read Offset,
    /// listen to Scrolled. Offset is clamped in Update; it may be assigned freely.
    /// </summary>
    public class UiScrollbar : UiElementBase
    {
        const float minThumb = 24f;
        const float thumbInset = 8f;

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
            float local = (p.Y - PositionAbs.Y) / UiTheme.Scale;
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
            if(free > 0f && max > 0f)
                Offset = ((p.Y - PositionAbs.Y) / UiTheme.Scale - grab) / free * max;
        }

        public override void OnMouseUp(Vector2 p, bool inside) { dragging = false; }

        protected override void OnDraw(DrawArgs args)
        {
            var bgColor = UiTheme.ScrollTrack;
            var color = (dragging || Hovered) ? UiTheme.ScrollThumbHover : UiTheme.ScrollThumb;
            UiTheme.TA(args.ForegroundAlpha, ref bgColor, ref color);

            float s = UiTheme.Scale;
            UiDraw.Fill(Rect, bgColor, args.Layer);

            float top, length;
            GetThumb(out top, out length);
            int inset = (int)Math.Round(thumbInset * s);

            UiDraw.Fill(new Rectangle(Rect.X + inset, Rect.Y + (int)Math.Round(top * s), Math.Max(0, Rect.Width - 2 * inset),
                (int)Math.Round(length * s)), color, args.Layer);

            GenericSelectionDraw(args.ForegroundAlpha, args.Layer);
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
            base.Add(Content);
            base.Add(Bar);
        }

        public override void Add(UiElementBase child)
        {
            Content.Add(child);
        }

        public override void Update()
        {
            base.Update();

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

        public override void Draw(Vector2 origin, DrawArgs args)
        {
            if(!Visible)
                return;

            Place(origin);
            OnDraw(args);

            int b = UiTheme.BorderPx;
            var clip = new Rectangle(Rect.X + b, Rect.Y + b, Math.Max(0, Rect.Width - 2 * b), Math.Max(0, Rect.Height - 2 * b));
            using(MyScreenSpace.UsingScissorRectanglePixels(clip, args.Layer))
            {
                Content.Draw(PositionAbs, args);
            }

            Bar.Draw(PositionAbs, args);
        }

        public override bool OnMouseWheel(int delta)
        {
            if(Bar.ContentSize <= Bar.ViewSize)
                return false;

            Bar.Offset -= delta / 120f * UiTheme.WheelStep;
            return true;
        }
    }

    public class UiInputTextBox : UiElementBase, IUiEditor_Corners, IUiEditor_TextInput
    {
        public readonly UiLabel Text = new UiLabel();
        public UiCorners Corners { get; set; } = UiCorners.None;
        public bool Multiline = false;

        UiLabel IUiEditor_TextInput.Label => Text;

        public readonly StringBuilder Input;
        readonly int MaxLength;

        RichTextBuilder Builder = new RichTextBuilder();

        int Blinker = 0;

        public UiInputTextBox(string initialValue = null, int inputMaxLength = 128)
        {
            Size = new Vector2(UiTheme.DefaultWidth, UiTheme.ButtonHeight);

            MaxLength = inputMaxLength;
            Input = new StringBuilder(inputMaxLength);
            Input.AppendEscapedRich(initialValue);

            Text.Align = TextAlignment.LEFT;
            Text.AutoSize = false;
            Text.VerticalCenter = true;
        }

        public override void Update()
        {
            base.Update();

            if(Active && Selected)
            {
                var textInput = MyAPIGateway.Input.TextInput;
                foreach(char c in textInput)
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
                                if(Multiline)
                                {
                                    if(Input.Length + 1 < MaxLength)
                                        Input.Append('\n');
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

                if(++Blinker > 40)
                    Blinker = 0;

                if(textInput.Count > 0 || Blinker > 20)
                {
                    Builder.Start();
                    Builder.TextEscaped(Input);
                    if(Blinker > 20)
                        Builder.Color(Color.Gray);
                    else
                        Builder.Color(Color.Transparent);
                    Builder.Text('_');
                    Builder.Finish(Text.Rich);
                }
            }
            else // inactive or unselected
            {
                if(Text.Rich.Text.EndsWith(">_"))
                {
                    Text.Rich.SetText(RichText.Escape(Input.ToString()));
                }
            }

            Text.Active = Active;
            Text.Size = Size;
            Text.Update();
        }

        protected override void OnDraw(DrawArgs args)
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

            UiTheme.TA(args.ForegroundAlpha, ref fill, ref border);
            UiDraw.CutBox(Rect, UiTheme.CutPx, Corners, fill, border, UiTheme.BorderPx, args.Layer);

            int b = UiTheme.BorderPx;
            var clip = new Rectangle(Rect.X + b, Rect.Y + b, Math.Max(0, Rect.Width - 2 * b), Math.Max(0, Rect.Height - 2 * b));
            using(MyScreenSpace.UsingScissorRectanglePixels(clip, args.Layer))
            {
                Text.Draw(PositionAbs, args);
            }

            GenericSelectionDraw(args.ForegroundAlpha, args.Layer);
        }
    }
}
