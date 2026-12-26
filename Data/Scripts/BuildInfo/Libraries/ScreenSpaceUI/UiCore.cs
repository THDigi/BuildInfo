using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Collections;
using VRage.Game;
using VRage.Game.Components;
using VRage.Input;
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

        public override void BeforeStart()
        {
            try
            {
                Ui.RefreshUserConfig();
                MyAPIGateway.Gui.GuiControlRemoved += ScreenRemoved;
            }
            catch(Exception e)
            {
                // have to force a crash here otherwise it silently breaks all the things
                ModCrash.Throw(ModContext, e, schedule: true);
            }
        }

        protected override void UnloadData()
        {
            try // have to catch here otherwise it silently breaks other mods
            {
                Info = null;
                Error = null;
                RichText.Dispose();

                MyAPIGateway.Gui.GuiControlRemoved -= ScreenRemoved;
            }
            catch(Exception e)
            {
                Error(e.ToString());
            }
        }

        void ScreenRemoved(object screen)
        {
            try
            {
                if(screen.GetType().Name.EndsWith("ScreenOptionsSpace"))
                {
                    RichText.OptionsExited();
                    Ui.RefreshUserConfig();
                }
            }
            catch(Exception e)
            {
                Error(e.ToString());
            }
        }

        public override void HandleInput()
        {
            try
            {
                // done here because it's the earliest in the frame
                Ui.Update();
            }
            catch(Exception e)
            {
                Error(e.ToString());
            }
        }
    }

    [Flags]
    public enum UiCorners : byte
    {
        None = 0,
        TopLeft = (1 << 0),
        TopRight = (1 << 1),
        BottomLeft = (1 << 2),
        BottomRight = (1 << 3),
        All = TopLeft | TopRight | BottomLeft | BottomRight,
    }

    public enum UiLayout
    {
        None,
        Vertical,
        Horizontal
    }

    public static class Ui
    {
        /// <summary>Window pixels.</summary>
        public static Vector2 Resolution { get; private set; }

        /// <summary>Full area in layout units, AKA resolution scaled.</summary>
        public static Vector2 FullArea { get; private set; }

        /// <summary>Safe area in layout units.</summary>
        public static Vector2 SafeArea { get; private set; }

        /// <summary>Layout units are 1 px at this safe-area height.</summary>
        public const float ReferenceHeight = 1080f;

        /// <summary>Window pixels per layout unit.
        /// <para>Multiply lu to get px. Divide px to get lu.</para></summary>
        public static float ToPx { get; private set; } = 1f;

        /// <summary>Multiply px by this to turn it into layout units.</summary>
        public static float ToLu { get; private set; } = 1f;

        /// <summary>Client's UI opacity setting.</summary>
        public static float OpacityUI { get; private set; }

        /// <summary>Client's Background UI opacity setting.</summary>
        public static float OpacityUIBg { get; private set; }

        /// <summary>Client's HUD opacity setting.</summary>
        public static float OpacityHUD { get; private set; }

        internal static void Update()
        {
            Frame++;
            RectangleF safePx = MyScreenSpace.GetSafeGuiArea();

            if(safePx.Height <= 0) UiCore.Error($"Safe area is invalid: {safePx}");
            ToPx = safePx.Height > 0f ? safePx.Height / ReferenceHeight : 1f;
            ToLu = 1f / ToPx;

            Resolution = MyAPIGateway.Session.Camera?.ViewportSize ?? Vector2.One;
            FullArea = Resolution * ToPx;
            SafeArea = new Vector2(safePx.Width, safePx.Height) * ToPx;
            UiTheme.BorderPx = Math.Max(1, (int)Math.Round(UiTheme.BorderThickness * ToPx));
            UiTheme.CutPx = (int)Math.Round(UiTheme.CutSize * ToPx);
        }

        internal static void RefreshUserConfig()
        {
            var cfg = MyAPIGateway.Session?.Config;
            // defaults from MyConfig
            OpacityUI = cfg?.UIOpacity ?? 1f;
            OpacityUIBg = cfg?.UIBkOpacity ?? 0.8f;
            OpacityHUD = cfg?.HUDBkOpacity ?? 0.6f;
        }

        /// <summary>Transition alpha modifier for the given color</summary>
        public static Color TA(Color color, float transitionAlpha)
        {
            color.A = (byte)(color.A * transitionAlpha);
            return color;
        }

        /// <summary>Transition alpha modifier for the given color</summary>
        public static void TA(float transitionAlpha, ref Color a)
        {
            a.A = (byte)(a.A * transitionAlpha);
        }

        /// <summary>Transition alpha modifier for the given color</summary>
        public static void TA(float transitionAlpha, ref Color a, ref Color b)
        {
            a.A = (byte)(a.A * transitionAlpha);
            b.A = (byte)(b.A * transitionAlpha);
        }

        /// <summary>Transition alpha modifier for the given color</summary>
        public static void TA(float transitionAlpha, ref Color a, ref Color b, ref Color c)
        {
            a.A = (byte)(a.A * transitionAlpha);
            b.A = (byte)(b.A * transitionAlpha);
            c.A = (byte)(c.A * transitionAlpha);
        }

        /// <summary>Transition alpha modifier for the given color</summary>
        public static void TA(float transitionAlpha, ref Color a, ref Color b, ref Color c, ref Color d)
        {
            a.A = (byte)(a.A * transitionAlpha);
            b.A = (byte)(b.A * transitionAlpha);
            c.A = (byte)(c.A * transitionAlpha);
            d.A = (byte)(d.A * transitionAlpha);
        }

        /// <summary>Updated in HandleInput() therefore does not get paused with game pause</summary>
        public static int Frame;
    }

    public static class UiTheme
    {
        public static string Font = MyFontEnum.White;
        public static float TextScale = 0.8f;
        public static float TitleScale = 0.85f;

        public static Color Text = new Color(226, 233, 238);
        public static Color LinkText = new Color(120, 190, 235);
        public static Color LinkHover = new Color(200, 230, 250);

        public static Color PanelFill = new Color(37, 46, 53);
        public static Color PanelBorder = new Color(58, 74, 86);
        public static Color ListFill = new Color(41, 54, 62);
        public static Color Divider = new Color(92, 106, 118);
        public static Color TooltipFill = new Color(73, 86, 93);

        public static Color ButtonFill = new Color(41, 54, 62);
        public static Color ButtonHoverFill = new Color(60, 76, 82);
        public static Color ButtonPressedFill = new Color(91, 115, 123);
        public static Color ButtonSelectedFill = new Color(135, 180, 197);
        public static Color ButtonDisabledFill = new Color(87, 127, 147, 210);
        public static Color ButtonBorder = new Color(63, 71, 79);
        public static Color ButtonHoverBorder = new Color(112, 117, 122);

        public static Color BorderSelected = new Color(142, 188, 207);

        public static Color Accent = new Color(92, 120, 131);
        public static Color SliderTrack = new Color(96, 106, 117);
        public static Color SliderThumb = new Color(128, 138, 148);
        public static Color SliderLit = new Color(240, 244, 246);

        public static Color ScrollTrack = new Color(33, 45, 54);
        public static Color ScrollThumb = new Color(70, 84, 96);
        public static Color ScrollThumbHover = new Color(98, 114, 126);

        public static Color SoftRed = new Color(245, 69, 69);
        public static Color SoftYellow = new Color(245, 245, 69);
        public static Color SoftOrange = new Color(245, 155, 69);
        public static Color SoftGreen = new Color(69, 245, 69);
        public static Color SoftCyan = new Color(69, 245, 245);

        public static int BorderThickness = 1;
        public static int CutSize = 10;

        /// <summary>BorderThickness in window pixels (at least 1).</summary>
        public static int BorderPx { get; internal set; } = 1;

        /// <summary>CutSize in window pixels.</summary>
        public static int CutPx { get; internal set; } = 10;

        public static float DefaultWidth = 200f;
        public static float DefaultContainerHeight = 120f;
        public static float ButtonHeight = 40f;
        public static float ButtonSmallHeight = 26f;
        public static float SliderHeight = 44f;
        public static float CheckBoxHeight = 28f;
        public static float ProgressHeight = 24f;
        public static float TitleHeight = 56f;
        public static float SeparatorHeight = 9f;
        public static float ScrollbarWidth = 24f;
        public static float WheelStep = 100f;
    }

    /// <summary>For calculating transition alpha for custom UIs that don't have a screen to provide it.
    /// <para>Usage: hold a permanent reference, trigger with <see cref="FadeIn(int, bool)"/> and <see cref="FadeOut(int, bool)"/> methods, then retrieve alpha with <see cref="Alpha"/>.</para></summary>
    public class Transition
    {
        public enum Dir : byte { In, Out }

        /// <summary>Returns true if it finished fading out (for the purposes of hiding UI/stopping updating/etc)</summary>
        public bool FinishedFadingOut
        {
            get
            {
                float deltaSec = (Ui.Frame - StartFrame) * MyEngineConstants.UPDATE_STEP_SIZE_IN_SECONDS;
                return Direction == Dir.Out && deltaSec > TransitionSeconds;
            }
        }

        /// <summary>Returns true if it finished fading in (to start reading inputs, etc).</summary>
        public bool FinishedFadingIn
        {
            get
            {
                float deltaSec = (Ui.Frame - StartFrame) * MyEngineConstants.UPDATE_STEP_SIZE_IN_SECONDS;
                return Direction == Dir.In && deltaSec > TransitionSeconds;
            }
        }

        /// <summary>Transition duration in seconds. If 0, defaults to 0.2, which is what most vanilla GUIs use</summary>
        public float TransitionSeconds { get; private set; } = 0.2f;
        /// <summary>Direction it's currently fading towards</summary>
        public Dir Direction { get; private set; } = Dir.Out;

        int StartFrame = -1000;

        public Transition(float transitionSeconds = 0.2f)
        {
            if(transitionSeconds <= 0f) throw new ArgumentException("cannot be 0 or lower", nameof(transitionSeconds));
            TransitionSeconds = transitionSeconds;
        }

        /// <summary>Start fade in</summary>
        /// <param name="delay">optional delay until starts fading in, in <see cref="Ui.Frame"/> units.</param>
        /// <param name="once">only triggers fade if not already fading in</param>
        public void FadeIn(int delay = 0, bool once = true)
        {
            if(!once || Direction != Dir.In)
            {
                int offset = 0;
                if(Direction == Dir.Out) // other fade in progress, use its current stage to not be jarring
                {
                    int delta = Ui.Frame - StartFrame;
                    if(delta < (TransitionSeconds * MyEngineConstants.UPDATE_STEPS_PER_SECOND))
                        offset = delta;
                }
                StartFrame = (Ui.Frame + delay) - offset;
                Direction = Dir.In;
            }
        }

        /// <summary>Start fade out</summary>
        /// <param name="delay">optional delay until starts fading out, in <see cref="Ui.Frame"/> units.</param>
        /// <param name="once">only triggers fade if not already fading out</param>
        public void FadeOut(int delay = 0, bool once = true)
        {
            if(!once || Direction != Dir.Out)
            {
                int offset = 0;
                if(Direction == Dir.In) // other fade in progress, use its current stage to not be jarring
                {
                    int delta = Ui.Frame - StartFrame;
                    if(delta < (TransitionSeconds * MyEngineConstants.UPDATE_STEPS_PER_SECOND))
                        offset = delta;
                }
                StartFrame = (Ui.Frame + delay) - offset;
                Direction = Dir.Out;
            }
        }

        /// <summary>Calculates alpha (0..1) at the current frame, use this on your things that need to fade in/out.</summary>
        public float Alpha
        {
            get
            {
                float deltaSec = (Ui.Frame - StartFrame) * MyEngineConstants.UPDATE_STEP_SIZE_IN_SECONDS;
                float alpha = MathHelper.Clamp(deltaSec / TransitionSeconds, 0f, 1f);
                if(Direction == Dir.In)
                    alpha *= alpha; // MyGuiScreenBase.UpdateTransition() does this as well
                else
                    alpha = 1f - alpha;
                return alpha;
            }
        }
    }

    // TODO gamepad support?
    public static class UiInput
    {
        public static readonly MyStringId ContextGUI = MyStringId.GetOrCompute("GUI");
        public static readonly MyStringId ControlAccept = MyStringId.GetOrCompute("ACCEPT");
        public static readonly MyStringId ControlCancel = MyStringId.GetOrCompute("CANCEL");

        /// <summary>false when using gamepad, or machine is a DS of course</summary>
        public static bool HasCursor { get; private set; }
        /// <summary>pixel coordinates of the cursor</summary>
        public static Vector2 Cursor { get; private set; }
        public static bool LeftDown { get; private set; }
        public static bool LeftPressed { get; private set; }
        public static bool LeftReleased { get; private set; }
        public static int Wheel { get; private set; }

        public static bool NewCancel { get; private set; }

        public static void Poll(bool requireVisibleCursor = false)
        {
            Vector2 cursor;
            HasCursor = MyScreenSpace.TryGetCursorPositionPixels(out cursor);
            Cursor = cursor;

            if(HasCursor && requireVisibleCursor)
            {
                if(!MyAPIGateway.Gui.IsCursorVisible)
                    HasCursor = false;
            }

            LeftDown = MyAPIGateway.Input.IsLeftMousePressed();
            LeftPressed = MyAPIGateway.Input.IsNewLeftMousePressed();
            LeftReleased = MyAPIGateway.Input.IsNewLeftMouseReleased();
            Wheel = HasCursor ? MyAPIGateway.Input.DeltaMouseScrollWheelValue() : 0;

            NewCancel = MyAPIGateway.Input.IsNewKeyPressed(MyKeys.Escape) || MyAPIGateway.Input.IsControl(UiInput.ContextGUI, UiInput.ControlCancel, MyControlStateType.NEW_PRESSED);
        }
    }

    public static class UiDraw
    {
        public static readonly MyStringId FillMaterial = MyStringId.GetOrCompute("Square");
        public static readonly MyStringId Corner = MyStringId.GetOrCompute("BuildInfo_UI_Corner"); // TODO; change!

        public static void Fill(Rectangle r, Color c, MyScreenSpaceLayer layer)
        {
            if(c.A == 0 || r.Width <= 0 || r.Height <= 0)
                return;

            MyScreenSpaceSprite.DrawPixels(FillMaterial, r, null, c, 0f, layer);
        }

        public static void CutBox(Rectangle r, int cut, UiCorners corners, Color fill, Color border, int t,
            MyScreenSpaceLayer layer)
        {
            CutFill(r, cut, corners, fill, layer);
            CutBorder(r, cut, corners, t, border, layer);
        }

        /// <summary>Filled rectangle with 45 degree cut corners: rectangles for the body plus one triangle texture per cut corner.</summary>
        public static void CutFill(Rectangle r, int cut, UiCorners corners, Color fill, MyScreenSpaceLayer layer)
        {
            if(fill.A == 0 || r.Width <= 0 || r.Height <= 0) return;

            if(cut <= 0 || corners == UiCorners.None)
            {
                Fill(r, fill, layer);
                return;
            }

            cut = MathHelper.Clamp(cut, 0, Math.Min(r.Width, r.Height) / 2);

            bool tl = (corners & UiCorners.TopLeft) != 0;
            bool tr = (corners & UiCorners.TopRight) != 0;
            bool br = (corners & UiCorners.BottomRight) != 0;
            bool bl = (corners & UiCorners.BottomLeft) != 0;

            // Body: full-width middle band + top and bottom strips that stop short of cut corners.
            // All regions are disjoint, so semi-transparent fills don't double up.
            Fill(new Rectangle(r.X, r.Y + cut, r.Width, r.Height - cut * 2), fill, layer);

            int topL = tl ? cut : 0, topR = tr ? cut : 0;
            Fill(new Rectangle(r.X + topL, r.Y, r.Width - topL - topR, cut), fill, layer);

            int botL = bl ? cut : 0, botR = br ? cut : 0;
            Fill(new Rectangle(r.X + botL, r.Bottom - cut, r.Width - botL - botR, cut), fill, layer);

            if(tl) DrawCorner(Corner, r, cut, 0, fill, layer);
            if(tr) DrawCorner(Corner, r, cut, 1, fill, layer);
            if(br) DrawCorner(Corner, r, cut, 2, fill, layer);
            if(bl) DrawCorner(Corner, r, cut, 3, fill, layer);
        }

        /// <summary>Border rectangle with support for cut corners.</summary>
        public static void CutBorder(Rectangle r, int cut, UiCorners corners, int thickness, Color color, MyScreenSpaceLayer layer)
        {
            if(color.A == 0 || thickness <= 0 || r.Width <= 0 || r.Height <= 0)
                return;

            if(corners == UiCorners.None)
                cut = 0;
            else
                cut = MathHelper.Clamp(cut, 0, Math.Min(r.Width, r.Height) / 2);

            bool btl = (corners & UiCorners.TopLeft) != 0 && cut > 0;
            bool btr = (corners & UiCorners.TopRight) != 0 && cut > 0;
            bool bbr = (corners & UiCorners.BottomRight) != 0 && cut > 0;
            bool bbl = (corners & UiCorners.BottomLeft) != 0 && cut > 0;

            int tl = btl ? cut : 0;
            int tr = btr ? cut : 0;
            int br = bbr ? cut : 0;
            int bl = bbl ? cut : 0;

            Fill(new Rectangle(r.X + tl, r.Y, r.Width - tl - tr, thickness), color, layer);
            Fill(new Rectangle(r.X + bl, r.Bottom - thickness, r.Width - bl - br, thickness), color, layer);
            Fill(new Rectangle(r.X, r.Y + tl, thickness, r.Height - tl - bl), color, layer);
            Fill(new Rectangle(r.Right - thickness, r.Y + tr, thickness, r.Height - tr - br), color, layer);

            // Inward shift per axis: aligns with the pixel-row staircase of CutFill,
            const float InwardShift = 0f;
            // thickness / (2 * sqrt2) moves the centerline half a thickness inward (perpendicular to the diagonal).
            float shift = InwardShift + thickness * 0.35355339f;

            for(int k = 0; k < 4; k++)
            {
                int s = k == 0 ? tl : (k == 1 ? tr : (k == 2 ? bl : br));
                if(s <= 0) continue;

                float x0, y0, x1, y1;
                switch(k)
                {
                    case 0: x0 = r.X; y0 = r.Y + s; x1 = r.X + s; y1 = r.Y; break;
                    case 1: x0 = r.Right - s; y0 = r.Y; x1 = r.Right; y1 = r.Y + s; break;
                    case 2: x0 = r.X; y0 = r.Bottom - s; x1 = r.X + s; y1 = r.Bottom; break;
                    default: x0 = r.Right - s; y0 = r.Bottom; x1 = r.Right; y1 = r.Bottom - s; break;
                }

                // inward direction for this corner (towards the rect center)
                float sx = (k == 0 || k == 2) ? 1f : -1f;
                float sy = k < 2 ? 1f : -1f;

                float dx = x1 - x0;
                float dy = y1 - y0;
                float len = (float)Math.Sqrt(dx * dx + dy * dy) + 1f;
                int w = (int)Math.Ceiling(len);

                // center of the quad, moved inward
                float cx = (x0 + x1) * 0.5f + sx * shift;
                float cy = (y0 + y1) * 0.5f + sy * shift;

                // size first, then position from the integer size so the rotation pivot is the intended center
                var dest = new Rectangle((int)Math.Round(cx - w * 0.5f), (int)Math.Round(cy - thickness * 0.5f), w, thickness);

                // y is down, so atan2 gives the clockwise angle the sprite API expects
                MyScreenSpaceSprite.DrawPixels(FillMaterial, dest, null, color, (float)Math.Atan2(dy, dx), layer);
            }
        }

        /// <summary>
        /// Draws a corner texture in a cut x cut cell. k: 0=TL, 1=TR, 2=BR, 3=BL.
        /// The texture is authored for BL; each step rotates it 90 degrees clockwise
        /// (square cell, so the rotation stays inside the cell).
        /// </summary>
        static void DrawCorner(MyStringId material, Rectangle rect, int cut, int k, Color color, MyScreenSpaceLayer layer)
        {
            int x, y;
            switch(k)
            {
                case 0: x = rect.X; y = rect.Y; break; // top-left
                case 1: x = rect.Right - cut; y = rect.Y; break; // top-right
                case 2: x = rect.Right - cut; y = rect.Bottom - cut; break; // bottom-right
                case 3: x = rect.X; y = rect.Bottom - cut; break; // bottom-left
                default: return;
            }

            float angle = k * MathHelper.PiOver2;
            MyScreenSpaceSprite.DrawPixels(material, new Rectangle(x, y, cut, cut), null, color, angle, layer);
        }
    }

    public abstract class UiElementBase
    {
        /// <summary>Relative to the parent, in layout units. Containers overwrite it when they stack.</summary>
        public Vector2 Position;

        /// <summary>In layout units.</summary>
        public Vector2 Size;

        /// <summary>Whether this specific element should be visible. To get whether its parents are visible use <see cref="IsVisible"/> instead.</summary>
        public bool Visible = true;

        /// <summary>Check this and all parents for visibility, if any is not visible this returns false</summary>
        public bool IsVisible
        {
            get
            {
                var e = this;
                while(e != null)
                {
                    if(!e.Visible)
                        return false;

                    e = e.Parent;
                }
                return true;
            }
        }

        /// <summary></summary>
        public bool Enabled = true;

        /// <summary>When false the mouse passes through (labels, images).</summary>
        public bool BlocksMouse = true;

        /// <summary>Takes the space left over along the parent's stacking direction.</summary>
        public bool FillParentLayout = false;

        /// <summary>Optional tooltip that shows up when hovered, (<see cref="UiRoot"/> provides hovering logic).</summary>
        public string Tooltip;

        /// <summary>Optional payload to store for this element.</summary>
        public object CustomData;

        public UiElementBase Parent { get; private set; }

        public readonly ListReader<UiElementBase> Children;
        readonly List<UiElementBase> _children = new List<UiElementBase>();

        /// <summary>Enabled, and so are all parents.</summary>
        public bool Active { get; internal set; } = true;

        public bool Hovered { get; internal set; }

        /// <summary>Mainly useful for gamepads</summary>
        public bool Selected { get; internal set; }

        public bool Pressed { get; internal set; }

        /// <summary>Absolute position in window pixels, refreshed every Draw / HitTest.</summary>
        public Vector2 PositionAbs { get; private set; }

        /// <summary>Absolute rectangle in window pixels (rounded, so neighbours never gap).</summary>
        public Rectangle Rect { get; private set; }

        public UiElementBase()
        {
            Children = _children;
        }

        public virtual void Add(UiElementBase child)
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
            float s = Ui.ToPx;
            PositionAbs = new Vector2(origin.X + Position.X * s, origin.Y + Position.Y * s);
            int x0 = (int)Math.Round(PositionAbs.X);
            int y0 = (int)Math.Round(PositionAbs.Y);
            Rect = new Rectangle(x0, y0, (int)Math.Round(PositionAbs.X + Size.X * s) - x0, (int)Math.Round(PositionAbs.Y + Size.Y * s) - y0);
        }

        /// <summary>Topmost mouse-blocking element under a window-pixel point, or null. Children are clipped to their parent.</summary>
        public virtual UiElementBase HitTest(Vector2 p, Vector2 origin)
        {
            if(!Visible)
                return null;

            Place(origin);

            if(p.X < Rect.X || p.Y < Rect.Y || p.X >= Rect.Right || p.Y >= Rect.Bottom)
                return null;

            for(int i = Children.Count - 1; i >= 0; i--)
            {
                UiElementBase hit = Children[i].HitTest(p, PositionAbs);
                if(hit != null)
                    return hit;
            }

            return BlocksMouse ? this : null;
        }

        public struct DrawArgs
        {
            public readonly MyScreenSpaceLayer Layer;
            public readonly float ForegroundAlpha;
            public readonly float BackgroundAlpha;

            public DrawArgs(MyScreenSpaceLayer layer, float foregroundAlpha, float backgroundAlpha)
            {
                Layer = layer;
                ForegroundAlpha = foregroundAlpha;
                BackgroundAlpha = backgroundAlpha;
            }
        }

        /// <summary></summary>
        /// <param name="windowPxOrigin">In window pixels</param>
        /// <param name="args"></param>
        public virtual void Draw(Vector2 windowPxOrigin, DrawArgs args)
        {
            if(!Visible)
                return;

            Place(windowPxOrigin);
            OnDraw(args);

            foreach(UiElementBase c in Children)
            {
                c.Draw(PositionAbs, args);
            }
        }

        protected virtual void OnDraw(DrawArgs args) { }

        /// <summary>Measures / lays out. Leaf elements size themselves here.</summary>
        public virtual void Update()
        {
            if(!string.IsNullOrEmpty(Tooltip))
                BlocksMouse = true;
        }

        public virtual void OnMouseDown(Vector2 p) { }
        public virtual void OnMouseDrag(Vector2 p) { }
        /// <param name="inside">True if the button was released over this element.</param>
        public virtual void OnMouseUp(Vector2 p, bool inside) { }
        /// <summary>Return true if the wheel was consumed; otherwise it bubbles to the parent.</summary>
        public virtual bool OnMouseWheel(int delta) { return false; }

        public override string ToString()
        {
            return $"{CustomData as string ?? GetType().Name}"; // ({Position.X:0},{Position.Y:0}|{Size.X:0}x{Size.Y:0})";
        }

        protected void GenericSelectionDraw(float transitionAlpha, MyScreenSpaceLayer layer)
        {
            if(Selected && IsVisible)
            {
                UiDraw.CutBorder(Rect, 0, UiCorners.None, 1, Ui.TA(UiTheme.BorderSelected, transitionAlpha), layer);
            }
        }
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

        /// <summary>Automatic new rows for horizontal or automatic columns for vertical</summary>
        public bool Wrap = false;

        public UiContainer()
        {
            Size = new Vector2(UiTheme.DefaultWidth, UiTheme.DefaultContainerHeight);
            BlocksMouse = false;
        }

        public override void Update()
        {
            UpdateLayout(this, Layout, Spacing, Padding, Header, FitHeight, StretchContentWidth, Wrap);
        }

        internal static void UpdateLayout(UiElementBase e, UiLayout Layout, float spacing = 6f, float padding = 0f, float header = 0f, bool fit = false, bool stretch = true, bool wrap = false)
        {
            int count = e.Children.Count;
            for(int i = 0; i < count; i++)
            {
                UiElementBase c = e.Children[i];
                c.Active = e.Active && c.Enabled;
            }

            if(Layout == UiLayout.None)
            {
                for(int i = 0; i < count; i++)
                {
                    if(e.Children[i].Visible)
                        e.Children[i].Update();
                }
                return;
            }

            bool vertical = Layout == UiLayout.Vertical;
            float innerW = e.Size.X - 2f * padding;
            float innerH = e.Size.Y - header - 2f * padding;
            float used = 0f;
            int shown = 0, fillCount = 0;

            // 1) everything that sizes itself
            for(int i = 0; i < count; i++)
            {
                UiElementBase c = e.Children[i];
                if(!c.Visible) continue;

                shown++;

                // in a wrapping vertical layout children keep their own width (columns)
                if(vertical && stretch && !wrap)
                    c.Size.X = innerW;

                // Fill makes no sense along a wrapping axis, so it is ignored when wrapping
                if(c.FillParentLayout && !wrap)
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
                float free = (vertical ? innerH : innerW) - used - spacing * (shown - 1);
                float each = free > 0f ? free / fillCount : 0f;
                for(int i = 0; i < count; i++)
                {
                    UiElementBase c = e.Children[i];
                    if(!c.Visible || !c.FillParentLayout) continue;

                    if(vertical)
                        c.Size.Y = each;
                    else
                        c.Size.X = each;
                    c.Update();
                }
            }

            // 3) positions
            if(wrap)
            {
                float contentSize = PlaceWrapped(e, vertical, innerW, innerH, spacing, padding, header);

                // Vertical wrapping needs a fixed height to know where to break, so fit only applies to horizontal.
                if(fit && !vertical)
                    e.Size.Y = header + 2f * padding + contentSize;

                return;
            }

            float rowHeight = innerH;
            if(!vertical && fit)
            {
                rowHeight = 0f;
                for(int i = 0; i < count; i++)
                {
                    var c = e.Children[i];
                    if(c.Visible && c.Size.Y > rowHeight)
                        rowHeight = c.Size.Y;
                }
            }

            float pos = 0f;
            for(int i = 0; i < count; i++)
            {
                UiElementBase c = e.Children[i];
                if(!c.Visible)
                    continue;

                if(vertical)
                {
                    c.Position = new Vector2(padding, padding + header + pos);
                    pos += c.Size.Y + spacing;
                }
                else
                {
                    //c.Position = new Vector2(padding + pos, padding + header + (rowHeight - c.Size.Y) * 0.5f);
                    c.Position = new Vector2(padding + pos, padding + header);
                    pos += c.Size.X + spacing;
                }
            }

            if(fit)
            {
                float content = vertical ? (shown > 0 ? pos - spacing : 0f) : rowHeight;
                e.Size.Y = header + 2f * padding + content;
            }
        }

        /// <summary>
        /// Flow layout. Horizontal: fills rows left to right, starts a new row when the next child would pass innerW.
        /// Vertical: fills columns top to bottom, starts a new column when the next child would pass innerH.
        /// Returns the used extent along the cross axis (total height for horizontal, total width for vertical).
        /// </summary>
        static float PlaceWrapped(UiElementBase e, bool vertical, float innerW, float innerH, float spacing, float padding, float header)
        {
            float limit = vertical ? innerH : innerW;
            float main = 0f;        // position along the flow direction within the current line
            float cross = 0f;       // offset of the current line along the other axis
            float lineSize = 0f;    // biggest cross size in the current line
            int inLine = 0;

            int count = e.Children.Count;
            for(int i = 0; i < count; i++)
            {
                UiElementBase c = e.Children[i];
                if(!c.Visible) continue;

                float mainSize = vertical ? c.Size.Y : c.Size.X;
                float crossSize = vertical ? c.Size.X : c.Size.Y;

                // break the line, but never leave a line empty (oversized children get their own line)
                if(inLine > 0 && main + mainSize > limit)
                {
                    cross += lineSize + spacing;
                    main = 0f;
                    lineSize = 0f;
                    inLine = 0;
                }

                if(vertical)
                    c.Position = new Vector2(padding + cross, padding + header + main);
                else
                    c.Position = new Vector2(padding + main, padding + header + cross);

                main += mainSize + spacing;
                if(crossSize > lineSize) lineSize = crossSize;
                inLine++;
            }

            return inLine > 0 ? cross + lineSize : 0f;
        }
    }

    /// <summary>A container with input and hit handling. Does not block game input, need a <see cref="UiScreenBase"/> for that.</summary>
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

        /// <summary>In window pixels!</summary>
        public Vector2 Origin { get; set; }

        /// <summary>Element under the cursor, or null.</summary>
        public UiElementBase HoveredElement { get; private set; }
        /// <summary>Element holding the mouse button, or null.</summary>
        public UiElementBase CapturedElement { get; private set; }
        /// <summary>Last-clicked or gamepad-selected element.</summary>
        public UiElementBase SelectedElement { get; private set; }

        public delegate void HoveredChangedDel(UiElementBase previous, UiElementBase hovered);
        public event HoveredChangedDel HoveredChanged;

        public TooltipBox TooltipManager { get; } = new TooltipBox();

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
                    var old = HoveredElement;

                    if(HoveredElement != null)
                    {
                        HoveredElement.Hovered = false;
                    }

                    HoveredElement = hover;

                    if(HoveredElement != null && HoveredElement.Active)
                    {
                        HoveredElement.Hovered = true;
                    }

                    HoveredChanged?.Invoke(old, HoveredElement);
                    TooltipManager?.SetTooltip(HoveredElement?.Tooltip);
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
            else
            {
                if(HoveredElement != null)
                {
                    var old = HoveredElement;
                    HoveredElement.Hovered = false;
                    HoveredElement = null;
                    HoveredChanged?.Invoke(old, null);
                    TooltipManager?.SetTooltip(null);
                }
            }

            base.Update();
        }

        public void Draw(float transitionAlpha)
        {
            Draw(Origin, new DrawArgs(Layer, transitionAlpha * Ui.OpacityUI, transitionAlpha * Ui.OpacityUIBg));

            TooltipManager?.Draw();
        }
    }

    public class TooltipBox
    {
        /// <summary>Frames to wait hovered until the tooltip shows up.</summary>
        public int Delay { get; set; }

        //int ShowAt;
        //string TextAt;

        readonly UiPanel Bg;
        readonly RichText Text;
        //readonly Transition Transition = new Transition();

        public TooltipBox()
        {
            Bg = new UiPanel()
            {
                Background = UiTheme.TooltipFill,
                UsePlayerOpacity = false,
                Padding = 4f,
            };
            var label = new UiLabel()
            {
                Wrap = false,
                AutoSize = true,
                Scale = 0.7f,
            };
            Bg.Add(label);
            Text = label.Rich;
        }

        public void SetTooltip(string text)
        {
            Text.SetText(text);

            //if(string.IsNullOrEmpty(text))
            //{
            //    ShowAt = 0;
            //    Transition.FadeOut();
            //}
            //else
            //{
            //    if(Delay > 0 && Transition.Direction == Transition.Dir.Out)
            //    {
            //        ShowAt = UiTheme.Frame + Delay;
            //        TextAt = text;
            //    }
            //    else
            //    {
            //        Text.SetText(text);
            //        Transition.FadeIn();
            //    }
            //}
        }

        public void Draw()
        {
            //if(ShowAt == UiTheme.Frame)
            //{
            //    Text.SetText(TextAt);
            //    Transition.FadeIn();
            //    TextAt = null;
            //    ShowAt = 0;
            //}
            //
            //float tooltipAlpha = Transition.Alpha;
            //if(tooltipAlpha > 0f)

            if(!string.IsNullOrEmpty(Text.Text))
            {
                const float tooltipAlpha = 1f;
                Bg.Update();
                Bg.Size = Text.LayoutSize + (Bg.Padding * 2);

                Vector2 cursorWinPx;
                MyScreenSpace.TryGetCursorPositionPixels(out cursorWinPx);
                cursorWinPx += new Vector2(32, 32) * Ui.ToPx;

                var sizeWinPx = Bg.Size / Ui.ToPx;

                // TODO smarter placement
                if(cursorWinPx.X + sizeWinPx.X > Ui.Resolution.X)
                {
                    cursorWinPx.X -= sizeWinPx.X;
                }

                Bg.Draw(cursorWinPx, new UiElementBase.DrawArgs(MyScreenSpaceLayer.AboveEverything, tooltipAlpha, tooltipAlpha));
            }
        }
    }

    internal interface IUiEditor_Corners
    {
        UiCorners Corners { get; set; }
    }

    internal interface IUiEditor_TextInput
    {
        UiLabel Label { get; }
    }
}
