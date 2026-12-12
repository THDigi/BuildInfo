using System;
using System.Collections.Generic;
using Digi.ScreenSpaceUI.Editor;
using Sandbox.ModAPI;
using VRage.Collections;
using VRage.Game;
using VRage.Game.Components;
using VRage.Utils;
using VRageMath;

namespace Digi.ScreenSpaceUI
{
    // Theme, input, primitive drawing, element base class, stacking container and root.
    //
    // Update/Draw model: build the tree once, then every frame call root.Update(); root.Draw();
    // Sizes flow top-down (a parent hands its width to children, a stacking container reads the heights back),
    // so you normally never position anything by hand:
    //   * UiContainer / UiPanel with Layout = Vertical stacks children and (with FitHeight) grows to fit them.
    //   * Layout = Horizontal makes a row; children are vertically centred.
    //   * Fill = true on a child makes it take the space left over along the stacking direction.
    // UNITS: every Position / Size / Padding / Spacing is in layout units, where 1 unit = 1 pixel of a 1080p
    // screen. Units are relative to the game's safe GUI rectangle (the same origin as the normalized coordinates
    // of MyScreenSpaceText / MyScreenSpaceSprite) and are multiplied by UiTheme.Scale, which UiRoot refreshes every
    // frame from the safe GUI rectangle (it follows resolution and the player's UI Scale). So a window laid out as
    // 480 x 600 units fills the same share of the screen at any resolution, and text (which the game scales the
    // same way) keeps its proportions. Only Rect / Abs / the cursor are in real window pixels.
    // Public state is plain fields on purpose: the game wraps every method and property in a profiler.

    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    internal class UiCore : MySessionComponentBase
    {
        /// <summary>
        /// Set whether the mod is in dev mode to show dev-specific messages
        /// </summary>
        internal static bool IsDevMode;
        internal static Action<string> Info = (msg) => MyLog.Default.Info(msg);
        internal static Action<string> Error = (msg) => MyLog.Default.Error(msg);

        public override void LoadData()
        {
            UiTheme.Update();
        }

        protected override void UnloadData()
        {
            Info = null;
            Error = null;
            RichText.Dispose();
        }

        public override void HandleInput()
        {
            // done here because it's the earliest in the frame
            UiTheme.Update();
        }
    }

    [Flags]
    public enum UiCorners
    {
        None = 0,
        TopLeft = 1,
        TopRight = 2,
        BottomLeft = 4,
        BottomRight = 8,
        All = 15
    }

    public enum UiLayout
    {
        None,
        Vertical,
        Horizontal
    }

    /// <summary>
    /// Values sampled from the game's Terminal / Options screens. Change any field at startup.
    /// All sizes below are layout units (see UiCore header).
    /// </summary>
    public static class UiTheme
    {
        /// <summary>Safe area in layout units. Written by <see cref="Update"/>.</summary>
        public static Vector2 SafeArea { get; private set; }
        /// <summary>Layout units are 1 px at this safe-area height.</summary>
        public const float ReferenceHeight = 1080f;
        /// <summary>Window pixels per layout unit. Written by <see cref="Update"/>.</summary>
        public static float Scale { get; private set; } = 1f;
        /// <summary>BorderThickness in window pixels (at least 1). Written by <see cref="Update"/>.</summary>
        public static int BorderPx { get; private set; } = 1;
        /// <summary>CutSize in window pixels. Written by <see cref="Update"/>.</summary>
        public static int CutPx { get; private set; } = 10;

        public static string Font = MyFontEnum.Debug;
        public static float TextScale = 0.8f;
        public static float TitleScale = 0.85f;

        public static Color Text = new Color(226, 233, 238);
        public static Color TextDisabled = new Color(112, 126, 136);
        public static Color LinkText = new Color(120, 190, 235);
        public static Color LinkHover = new Color(200, 230, 250);

        public static Color PanelFill = new Color(35, 47, 57, 245);
        public static Color PanelBorder = new Color(58, 74, 86);
        public static Color ListFill = new Color(39, 53, 64);
        public static Color Divider = new Color(92, 106, 118);

        public static Color ButtonFill = new Color(38, 52, 62);
        public static Color ButtonHoverFill = new Color(54, 72, 84);
        public static Color ButtonPressedFill = new Color(88, 112, 122);
        public static Color ButtonSelectedFill = new Color(96, 120, 128);
        public static Color ButtonDisabledFill = new Color(30, 41, 49);
        public static Color ButtonBorder = new Color(56, 72, 84);
        public static Color ButtonHoverBorder = new Color(96, 118, 132);

        public static Color BorderSelected = new Color(142, 188, 207);

        public static Color Accent = new Color(92, 120, 131);
        public static Color SliderTrack = new Color(96, 106, 117);
        public static Color SliderThumb = new Color(128, 138, 148);
        public static Color SliderLit = new Color(240, 244, 246);

        public static Color ScrollTrack = new Color(33, 45, 54);
        public static Color ScrollThumb = new Color(70, 84, 96);
        public static Color ScrollThumbHover = new Color(98, 114, 126);

        public static int BorderThickness = 1;
        /// <summary>The game's current look is square; set a size and corners here to cut them.</summary>
        public static int CutSize = 10;
        public static UiCorners PanelCorners = UiCorners.None;
        public static UiCorners ButtonCorners = UiCorners.None;

        public static float ButtonHeight = 40f;
        public static float SliderHeight = 44f;
        public static float CheckBoxHeight = 28f;
        public static float ProgressHeight = 24f;
        public static float TitleHeight = 56f;
        public static float SeparatorHeight = 9f;
        public static float ScrollbarWidth = 14f;
        public static float WheelStep = 40f;

        public static void Update()
        {
            RectangleF safe = MyScreenSpace.GetSafeGuiArea();
            Scale = safe.Height > 0f ? safe.Height / ReferenceHeight : 1f;
            SafeArea = new Vector2(safe.Width, safe.Height);
            BorderPx = Math.Max(1, (int)Math.Round(BorderThickness * Scale));
            CutPx = (int)Math.Round(CutSize * Scale);
        }
    }

    // TODO gamepad support?
    public static class UiInput
    {
        /// <summary>false when using gamepad, or machine is a DS of course</summary>
        public static bool HasCursor;
        /// <summary>pixel coordinates of the cursor</summary>
        public static Vector2 Cursor;
        public static bool LeftDown, LeftPressed, LeftReleased;
        public static int Wheel;

        public static void Poll(bool requireVisibleCursor)
        {
            HasCursor = MyScreenSpace.TryGetCursorPositionPixels(out Cursor);

            if(HasCursor && requireVisibleCursor)
            {
                if(!MyAPIGateway.Gui.IsCursorVisible)
                    HasCursor = false;
            }

            LeftDown = MyAPIGateway.Input.IsLeftMousePressed();
            LeftPressed = MyAPIGateway.Input.IsNewLeftMousePressed();
            LeftReleased = MyAPIGateway.Input.IsNewLeftMouseReleased();
            Wheel = HasCursor ? MyAPIGateway.Input.DeltaMouseScrollWheelValue() : 0;
        }
    }

    public static class UiDraw
    {
        public static readonly MyStringId FillMaterial = MyStringId.GetOrCompute("Square");

        public static void Fill(Rectangle r, Color c, MyScreenSpaceLayer layer)
        {
            if(c.A == 0 || r.Width <= 0 || r.Height <= 0)
                return;

            MyScreenSpaceSprite.DrawPixels(FillMaterial, r, null, c, 0f, layer);
        }

        /// <summary>Filled rectangle with 45 degree cut corners, drawn as horizontal strips.</summary>
        public static void CutFill(Rectangle r, int cut, UiCorners corners, Color fill, MyScreenSpaceLayer layer)
        {
            if(fill.A == 0 || r.Width <= 0 || r.Height <= 0) return;
            if(cut > r.Width / 2) cut = r.Width / 2;
            if(cut > r.Height / 2) cut = r.Height / 2;
            if(cut <= 0 || corners == UiCorners.None)
            {
                Fill(r, fill, layer);
                return;
            }

            bool tl = (corners & UiCorners.TopLeft) != 0;
            bool tr = (corners & UiCorners.TopRight) != 0;
            bool bl = (corners & UiCorners.BottomLeft) != 0;
            bool br = (corners & UiCorners.BottomRight) != 0;

            int runStart = 0, runL = -1, runR = -1;
            for(int y = 0; y <= r.Height; y++)
            {
                int l = 0, rr = 0;
                if(y < r.Height)
                {
                    if(y < cut)
                    {
                        int inset = cut - y;
                        if(tl) l = inset;
                        if(tr) rr = inset;
                    }
                    int fromBottom = r.Height - 1 - y;
                    if(fromBottom < cut)
                    {
                        int inset = cut - fromBottom;
                        if(bl && inset > l) l = inset;
                        if(br && inset > rr) rr = inset;
                    }
                }

                if(y == r.Height || l != runL || rr != runR)
                {
                    if(y > runStart && runL >= 0)
                    {
                        Fill(new Rectangle(r.X + runL, r.Y + runStart, r.Width - runL - runR, y - runStart), fill, layer);
                    }
                    runStart = y;
                    runL = l;
                    runR = rr;
                }
            }
        }

        /// <summary>Outline matching CutFill: four edges plus a rotated quad per cut corner.</summary>
        public static void CutBorder(Rectangle rect, int cut, UiCorners corners, int thickness, Color color, MyScreenSpaceLayer layer)
        {
            if(color.A == 0 || thickness <= 0 || rect.Width <= 0 || rect.Height <= 0) return;
            if(cut > rect.Width / 2) cut = rect.Width / 2;
            if(cut > rect.Height / 2) cut = rect.Height / 2;
            if(cut < 0 || corners == UiCorners.None) cut = 0;

            int tl = (corners & UiCorners.TopLeft) != 0 ? cut : 0;
            int tr = (corners & UiCorners.TopRight) != 0 ? cut : 0;
            int bl = (corners & UiCorners.BottomLeft) != 0 ? cut : 0;
            int br = (corners & UiCorners.BottomRight) != 0 ? cut : 0;

            Fill(new Rectangle(rect.X + tl, rect.Y, rect.Width - tl - tr, thickness), color, layer);
            Fill(new Rectangle(rect.X + bl, rect.Bottom - thickness, rect.Width - bl - br, thickness), color, layer);
            Fill(new Rectangle(rect.X, rect.Y + tl, thickness, rect.Height - tl - bl), color, layer);
            Fill(new Rectangle(rect.Right - thickness, rect.Y + tr, thickness, rect.Height - tr - br), color, layer);

            for(int k = 0; k < 4; k++)
            {
                int s = k == 0 ? tl : (k == 1 ? tr : (k == 2 ? bl : br));
                if(s <= 0) continue;

                float x0, y0, x1, y1;
                switch(k)
                {
                    case 0: x0 = rect.X; y0 = rect.Y + s; x1 = rect.X + s; y1 = rect.Y; break;
                    case 1: x0 = rect.Right - s; y0 = rect.Y; x1 = rect.Right; y1 = rect.Y + s; break;
                    case 2: x0 = rect.X; y0 = rect.Bottom - s; x1 = rect.X + s; y1 = rect.Bottom; break;
                    default: x0 = rect.Right - s; y0 = rect.Bottom; x1 = rect.Right; y1 = rect.Bottom - s; break;
                }

                float dx = x1 - x0, dy = y1 - y0;
                float len = (float)Math.Sqrt(dx * dx + dy * dy) + 1f;
                var dest = new Rectangle(
                    (int)Math.Round((x0 + x1) * 0.5f - len * 0.5f),
                    (int)Math.Round((y0 + y1) * 0.5f - thickness * 0.5f),
                    (int)Math.Ceiling(len), thickness);

                // y is down, so atan2 gives the clockwise angle the sprite API expects
                MyScreenSpaceSprite.DrawPixels(FillMaterial, dest, null, color, (float)Math.Atan2(dy, dx), layer);
            }
        }

        public static void CutBox(Rectangle r, int cut, UiCorners corners, Color fill, Color border, int t,
            MyScreenSpaceLayer layer)
        {
            CutFill(r, cut, corners, fill, layer);
            CutBorder(r, cut, corners, t, border, layer);
        }
    }

    public abstract class UiElementBase
    {
        /// <summary>Relative to the parent, in layout units. Containers overwrite it when they stack.</summary>
        public Vector2 Position;
        public Vector2 Size;
        public bool Visible = true;
        public bool Enabled = true;
        /// <summary>When false the mouse passes through (labels, images).</summary>
        public bool BlocksMouse = true;
        /// <summary>Takes the space left over along the parent's stacking direction.</summary>
        public bool FillParentLayout;
        public object Tag;

        public string Tooltip;

        public UiElementBase Parent { get; private set; }

        public readonly ListReader<UiElementBase> Children;
        readonly List<UiElementBase> _children = new List<UiElementBase>();

        // Written by Update / Draw / UiRoot, read by drawing and input.
        /// <summary>Enabled, and so are all parents.</summary>
        public bool Active { get; internal set; } = true;
        public bool Hovered { get; internal set; }
        /// <summary>Mainly useful for gamepads</summary>
        public bool Selected { get; internal set; }
        public bool Pressed { get; internal set; }
        /// <summary>Absolute position in window pixels, refreshed every Draw / HitTest.</summary>
        public Vector2 Abs { get; private set; }
        /// <summary>Absolute rectangle in window pixels (edges are rounded, so neighbours never gap).</summary>
        public Rectangle Rect { get; private set; }

        public UiElementBase()
        {
            Children = _children;
        }

        public void Add(UiElementBase child)
        {
            if(child == null || child == this)
                return;

            child.Parent?._children.Remove(child);
            child.Parent = this;
            _children.Add(child);
        }

        /// <summary>
        /// Do not use while iterating <see cref="Children"/>.
        /// </summary>
        public void Remove(UiElementBase child)
        {
            if(child != null && _children.Remove(child))
                child.Parent = null;
        }

        public void ClearChildren()
        {
            foreach(var c in _children)
            {
                c.Parent = null;
            }
            _children.Clear();
        }

        /// <summary>Converts Position / Size from layout units to window pixels. origin = parent's Abs.</summary>
        public void Place(Vector2 origin)
        {
            float s = UiTheme.Scale;
            Abs = new Vector2(origin.X + Position.X * s, origin.Y + Position.Y * s);
            int x0 = (int)Math.Round(Abs.X);
            int y0 = (int)Math.Round(Abs.Y);
            Rect = new Rectangle(x0, y0, (int)Math.Round(Abs.X + Size.X * s) - x0, (int)Math.Round(Abs.Y + Size.Y * s) - y0);
        }

        /// <summary>Topmost mouse-blocking element under a window-pixel point, or null. Children are clipped to their parent.</summary>
        public UiElementBase HitTest(Vector2 p, Vector2 origin)
        {
            if(!Visible)
                return null;

            Place(origin);

            if(p.X < Rect.X || p.Y < Rect.Y || p.X >= Rect.Right || p.Y >= Rect.Bottom)
                return null;

            for(int i = Children.Count - 1; i >= 0; i--)
            {
                UiElementBase hit = Children[i].HitTest(p, Abs);
                if(hit != null)
                    return hit;
            }

            return BlocksMouse ? this : null;
        }

        public virtual void Draw(MyScreenSpaceLayer layer, Vector2 origin)
        {
            if(!Visible)
                return;

            Place(origin);
            OnDraw(layer);

            foreach(UiElementBase c in Children)
            {
                c.Draw(layer, Abs);
            }
        }

        protected virtual void OnDraw(MyScreenSpaceLayer layer) { }

        /// <summary>Measures / lays out. Leaf elements size themselves here.</summary>
        public virtual void Update() { }

        public virtual void OnMouseDown(Vector2 p) { }
        public virtual void OnMouseDrag(Vector2 p) { }
        /// <param name="inside">True if the button was released over this element.</param>
        public virtual void OnMouseUp(Vector2 p, bool inside) { }
        /// <summary>Return true if the wheel was consumed; otherwise it bubbles to the parent.</summary>
        public virtual bool OnMouseWheel(int delta) { return false; }
    }

    /// <summary>Invisible group that can stack its children.</summary>
    public class UiContainer : UiElementBase
    {
        public UiLayout Layout = UiLayout.None;
        public float Spacing = 6f;
        public float Padding;
        /// <summary>Extra space above the children (UiPanel uses it for the title).</summary>
        public float Header;
        /// <summary>
        /// Vertical: height = all children. Horizontal: height = the tallest child. Width always comes
        /// from the parent (or Size.X). Do not combine with Fill children along the height.
        /// </summary>
        public bool FitHeight;
        /// <summary>Vertical layouts give every child the full inner width.</summary>
        public bool StretchContentWidth = true;

        public UiContainer()
        {
            BlocksMouse = false;
        }

        public override void Update()
        {
            int count = Children.Count;
            for(int i = 0; i < count; i++)
            {
                UiElementBase c = Children[i];
                c.Active = Active && c.Enabled;
            }

            if(Layout == UiLayout.None)
            {
                for(int i = 0; i < count; i++)
                {
                    if(Children[i].Visible) Children[i].Update();
                }
                return;
            }

            bool vertical = Layout == UiLayout.Vertical;
            float innerW = Size.X - 2f * Padding;
            float innerH = Size.Y - Header - 2f * Padding;
            float used = 0f;
            int shown = 0, fillCount = 0;

            // 1) everything that sizes itself
            for(int i = 0; i < count; i++)
            {
                UiElementBase c = Children[i];
                if(!c.Visible) continue;

                shown++;

                if(vertical && StretchContentWidth)
                    c.Size.X = innerW;

                if(c.FillParentLayout)
                {
                    fillCount++;
                    continue;
                }

                c.Update();
                used += vertical ? c.Size.Y : c.Size.X;
            }

            // 2) the leftover goes to Fill children
            if(fillCount > 0)
            {
                float free = (vertical ? innerH : innerW) - used - Spacing * (shown - 1);
                float each = free > 0f ? free / fillCount : 0f;
                for(int i = 0; i < count; i++)
                {
                    UiElementBase c = Children[i];
                    if(!c.Visible || !c.FillParentLayout) continue;

                    if(vertical)
                        c.Size.Y = each;
                    else
                        c.Size.X = each;
                    c.Update();
                }
            }

            // 3) positions
            float rowHeight = innerH;
            if(!vertical && FitHeight)
            {
                rowHeight = 0f;
                for(int i = 0; i < count; i++)
                {
                    var c = Children[i];
                    if(c.Visible && c.Size.Y > rowHeight)
                        rowHeight = c.Size.Y;
                }
            }

            float pos = 0f;
            for(int i = 0; i < count; i++)
            {
                UiElementBase c = Children[i];
                if(!c.Visible) continue;

                if(vertical)
                {
                    c.Position = new Vector2(Padding, Padding + Header + pos);
                    pos += c.Size.Y + Spacing;
                }
                else
                {
                    c.Position = new Vector2(Padding + pos, Padding + Header + (rowHeight - c.Size.Y) * 0.5f);
                    pos += c.Size.X + Spacing;
                }
            }

            if(FitHeight)
            {
                float content = vertical ? (shown > 0 ? pos - Spacing : 0f) : rowHeight;
                Size.Y = Header + 2f * Padding + content;
            }
        }
    }

    public sealed class UiRoot : UiContainer
    {
        public MyScreenSpaceLayer Layer = MyScreenSpaceLayer.AboveHud;

        /// <summary>
        /// When true (default) the UI only reacts while the game shows a mouse cursor, so clicks in the world
        /// with a captured mouse do not press buttons. Set to false inside a MyModScreen.
        /// </summary>
        public bool RequireVisibleCursor = true;

        /// <summary>Optional screen to poll for <see cref="MyModScreen.HasFocus"/> to determine if inputs should be taken.</summary>
        public MyModScreen ScreenForFocus = null;

        /// <summary>Top-left of the safe GUI rectangle in window pixels; everything is placed relative to it.</summary>
        public Vector2 Origin { get; private set; }

        /// <summary>Element under the cursor, or null.</summary>
        public UiElementBase HoveredElement { get; private set; }
        /// <summary>Element holding the mouse button, or null.</summary>
        public UiElementBase CapturedElement { get; private set; }
        /// <summary>Last-clicked or gamepad-selected element.</summary>
        public UiElementBase SelectedElement { get; private set; }

        public UiRoot(MyModScreen screenForFocus = null)
        {
            ScreenForFocus = screenForFocus;
        }

        public void Select(UiElementBase e)
        {
            if(SelectedElement != null) SelectedElement.Selected = false;
            SelectedElement = e;
            if(SelectedElement != null) SelectedElement.Selected = true;
        }

        public override void Update()
        {
            Active = Enabled;

            if(!Visible)
            {
                if(HoveredElement != null)
                {
                    HoveredElement.Hovered = false;
                    HoveredElement = null;
                }

                if(CapturedElement != null)
                {
                    CapturedElement.Pressed = false;
                    CapturedElement = null;
                }

                if(SelectedElement != null)
                {
                    SelectedElement.Selected = false;
                    SelectedElement = null;
                }
                return;
            }

            bool focus = ScreenForFocus?.HasFocus ?? true;

            RectangleF safe = MyScreenSpace.GetSafeGuiArea();
            Origin = new Vector2(safe.X, safe.Y);
            Size = UiTheme.SafeArea;

            if(focus)
            {
                UiInput.Poll(RequireVisibleCursor);
                Vector2 p = UiInput.Cursor;

                UiElementBase hover = null;
                if(UiInput.HasCursor)
                {
                    for(int i = Children.Count - 1; i >= 0 && hover == null; i--)
                        hover = Children[i].HitTest(p, Origin);
                }

                if(HoveredElement != hover)
                {
                    if(HoveredElement != null)
                    {
                        HoveredElement.Hovered = false;
                    }

                    HoveredElement = hover;

                    if(HoveredElement != null && HoveredElement.Active)
                    {
                        HoveredElement.Hovered = true;
                    }
                }

                UiElementBase cap = CapturedElement;
                if(cap != null)
                {
                    if(cap.Visible)
                    {
                        cap.OnMouseDrag(p);
                        cap.Pressed = hover == cap;
                        if(UiInput.LeftReleased || !UiInput.LeftDown)
                        {
                            CapturedElement = null;
                            cap.Pressed = false;
                            cap.OnMouseUp(p, hover == cap);
                        }
                    }
                    else
                    {
                        cap.Pressed = false;
                        CapturedElement = null;
                    }
                }
                else if(UiInput.LeftPressed && hover != null && hover.Active)
                {
                    CapturedElement = hover;
                    hover.Pressed = true;
                    hover.OnMouseDown(p);
                }

                if(UiInput.LeftPressed && hover != null && hover.Active && hover != SelectedElement)
                {
                    Select(hover);
                }

                if(UiInput.Wheel != 0 && hover != null)
                {
                    for(UiElementBase e = hover; e != null; e = e.Parent)
                    {
                        if(e.Active && e.OnMouseWheel(UiInput.Wheel))
                            break;
                    }
                }
            }

            base.Update();
        }

        public void Draw()
        {
            Draw(Layer, Origin);

            if(SelectedElement != null)
            {
                UiDraw.CutBorder(SelectedElement.Rect, 0, UiCorners.None, 1, UiTheme.BorderSelected, MyScreenSpaceLayer.AboveEverything);
            }
        }
    }
}
