using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.Definitions;
using VRage.Game.GUI.TextPanel;
using VRage.Input;
using VRage.Library.Utils;
using VRage.Utils;
using VRageMath;

namespace Digi.ScreenSpaceUI.Editor
{
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class UiEditorSession : MySessionComponentBase
    {
        const string ExportFile = "UiEditorExport.cs";
        const float Grid = 4f; // layout units
        const float Margin = 8f; // layout units
        const int HandleSize = 10; // corner draggable square for resize, in pixels

        /// <summary>what controls a size axis, <see cref="Restrictions(UiElementBase, out Restrict, out Restrict)"/></summary>
        enum Restrict
        {
            None = 0,
            /// <summary>a label sizing itself</summary>
            Auto = 1,
            /// <summary>a container's <see cref="UiContainer.FitHeight"/></summary>
            Fit = 2,
            /// <summary><see cref="UiElementBase.FillParentLayout"/> inside a stacking parent</summary>
            Fill = 4,
            /// <summary>The parent using <see cref="UiContainer.StretchContentWidth"/></summary>
            Stretch = 8,
        }

        enum DragMode { None, Move, Resize }

        static readonly Color OutlineColor = new Color(255, 255, 255, 45);
        static readonly Color SafeAreaColor = new Color(160, 160, 160, 70);
        static readonly Color SelectionColor = new Color(70, 200, 255, 255);
        static readonly Color PartialColor = new Color(255, 210, 60, 255);
        static readonly Color LockedColor = new Color(255, 70, 70, 255);

        UiRoot root;                                       // the editor's own interface
        readonly UiContainer canvas = new UiContainer();   // the design being edited; updated and drawn here, never given input
        UiPanel toolbox;
        UiPanel infoPanel;
        UiLabel status;
        UiScrollView treeScroll;
        UiLabel treeText;
        RichTextBuilder treeRB;

        UiLabel tooltip;

        UiElementBase selected;
        UiElementBase builtFor;     // selection the property rows were built for
        bool rowsDirty;
        readonly List<Action> refreshers = new List<Action>();
        readonly Dictionary<string, UiElementBase> rowByKey = new Dictionary<string, UiElementBase>();

        UiEditorScreen screen;
        bool visible;
        bool screenOpen;
        bool preview;

        DragMode drag;
        Vector2 grab;
        bool handleHot;

        UiPanel popup;
        UiLabel popupText;
        bool popupOpen;
        readonly StringBuilder popupBuffer = new StringBuilder();
        PopupDel popupApply;

        /// <summary>
        /// </summary>
        /// <param name="input"></param>
        /// <returns>error (or null for ok)</returns>
        delegate string PopupDel(string input);
        string popupError;

        readonly Dictionary<string, int> counters = new Dictionary<string, int>();
        readonly HashSet<string> exportedNames = new HashSet<string>();

        Dictionary<string, ElementInfo> ElementKinds = new Dictionary<string, ElementInfo>();

        public override void LoadData()
        {
            try
            {
            }
            catch(Exception e)
            {
                UiCore.Error(e.ToString());
            }
        }

        protected override void UnloadData()
        {
            try
            {
                CloseEditor();
            }
            catch(Exception e)
            {
                UiCore.Error(e.ToString());
            }
        }

        void CreateUI()
        {
            screen = new UiEditorScreen();
            screen.OnManualClose += CloseEditor;
            root = new UiRoot(screen);

            AddElementKind("Label", () => new UiLabel("Label"));
            AddElementKind("Button", () => new UiButton("Button"));
            AddElementKind("InputTextBox", () => new UiInputTextBox("Editable text..."));
            AddElementKind("CheckBox", () => new UiCheckBox("CheckBox"));
            AddElementKind("Slider", () => new UiSlider(0f, 100f, 33f));
            AddElementKind("ProgressBar", () => new UiProgressBar() { Value = 0.75f, });
            AddElementKind("Image", () => new UiImage("Square", 64, 64));
            AddElementKind("Separator", () => new UiSeparator());
            AddElementKind("Panel", () => new UiPanel("Optional title") { Size = new Vector2(400, 300) });
            AddElementKind("Container", () => new UiContainer() { Size = new Vector2(300, 200) });
            AddElementKind("ScrollView", () => new UiScrollView() { Size = new Vector2(200, 300) });

            toolbox = new UiPanel("UI Editor") { Size = new Vector2(224f, 0f), Padding = 10f, Spacing = 4f, FitHeight = true };

            foreach(ElementInfo ei in ElementKinds.Values)
            {
                toolbox.Add(SmallButton("+ " + ei.Name, b => Create(ei), align: TextAlignment.LEFT));
            }

            toolbox.Add(new UiSeparator());
            toolbox.Add(SmallButton("Select parent", b => { if(selected != null && selected.Parent != canvas) selected = selected.Parent; }));
            toolbox.Add(SmallButton(new RichTextBuilder().Text("Delete (").Color(Color.Yellow).Text("del").Text(")").ToString(), b => Delete()));
            toolbox.Add(SmallButton("Delete all", b => DeleteAll()));
            toolbox.Add(SmallButton("Export to file", b => ExportToFile()));
            toolbox.Add(SmallButton("Export to clipboard", b => ExportToClipboard()));
            toolbox.Add(SmallButton("Close editor", b => ToggleEditor()));

            status = new UiLabel { Wrap = true };
            SetStatus("Hold ALT to preview.");
            toolbox.Add(status);

            treeText = new UiLabel();
            treeText.Wrap = false;
            treeText.FillParentLayout = true;
            treeText.AutoSize = true;
            treeRB = new RichTextBuilder(treeText.Rich, 1024);

            treeScroll = new UiScrollView();
            treeScroll.Size = new Vector2(200, 400);
            treeScroll.FillParentLayout = true;
            treeScroll.Add(treeText);
            toolbox.Add(treeScroll);

            infoPanel = new UiPanel { Size = new Vector2(230f, 0f), Padding = 10f, Spacing = 4f, FitHeight = true };

            popup = new UiPanel { Size = new Vector2(420f, 0f), Padding = 16f, Spacing = 10f, FitHeight = true, Visible = false };
            popupText = new UiLabel { Wrap = true };
            popup.Add(popupText);

            var buttons = new UiContainer { Layout = UiLayout.Horizontal, FitHeight = true };
            UiButton ok = SmallButton("OK (Enter)", b => CommitPopup());
            UiButton cancel = SmallButton("Cancel", b => ClosePopup());
            ok.FillParentLayout = true;
            cancel.FillParentLayout = true;
            buttons.Add(ok);
            buttons.Add(cancel);
            popup.Add(buttons);

            root.Add(toolbox);
            root.Add(infoPanel);
            root.Add(popup); // last = on top

            tooltip = new UiLabel();
            tooltip.BlocksMouse = false;
            tooltip.AutoSize = true;

            RebuildRows();
        }

        void AddElementKind(string name, Func<UiElementBase> factory)
        {
            ElementKinds[name] = new ElementInfo(name, factory);
        }

        public override void Draw()
        {
            try
            {
                var input = MyAPIGateway.Input;

                if(input.IsNewKeyPressed(MyKeys.F11) && input.IsAnyCtrlKeyPressed())
                {
                    ToggleEditor();
                }

                if(!visible)
                    return;

                bool alt = input.IsAnyAltKeyPressed();
                if(alt != preview)
                {
                    preview = alt;

                    if(preview)
                        StopInputCapture(); // gives the game its controls back
                    else
                        StartInputCapture();
                }

                toolbox.Visible = infoPanel.Visible = !preview;
                popup.Visible = popupOpen && !preview;
                toolbox.Enabled = infoPanel.Enabled = !popupOpen;
                handleHot = false;

                if(popupOpen && !preview)
                    UpdatePopup();
                else if(screenOpen && selected != null && input.IsNewKeyPressed(MyKeys.Delete))
                    Delete();

                if(selected != builtFor || rowsDirty)
                    RebuildRows();

                UpdateTree();

                foreach(Action a in refreshers)
                    a.Invoke();

                root.Update();

                // chrome sits outside the safe GUI area, against the window edges (units are relative to the safe area's corner)
                RectangleF safe = MyScreenSpace.GetSafeGuiArea();
                float s = UiTheme.Scale;

                canvas.Position = new Vector2(safe.X / s, safe.Y / s);
                //canvas.Size = new Vector2(safe.Width / s, safe.Height / s);
                canvas.Size = UiTheme.FullArea;
                // TODO: fix canvas not getting input from outside safe area...

                toolbox.Position = new Vector2(Margin, Margin);
                infoPanel.Position = new Vector2(UiTheme.FullArea.X - infoPanel.Size.X - Margin, Margin);
                popup.Position = UiTheme.FullArea / 2 - popup.Size / 2;

                //toolbox.Position = new Vector2(-safe.X / s + Margin, -safe.Y / s + Margin);
                //infoPanel.Position = new Vector2((safe.X + safe.Width) / s - Margin - infoPanel.Size.X, -safe.Y / s + Margin);
                //popup.Position = new Vector2((canvas.Size.X - popup.Size.X) * 0.5f, canvas.Size.Y * 0.3f);

                if(!preview && !popupOpen)
                    HandleMouse();

                const float transitionAlpha = 1f;

                canvas.Update();
                canvas.Draw(root.Origin, new UiElementBase.DrawArgs(root.Layer, transitionAlpha, transitionAlpha));

                if(!preview)
                    DrawWireframes(transitionAlpha);

                root.Draw(transitionAlpha);

                if(!preview)
                    DrawHighlights(transitionAlpha);
            }
            catch(Exception e)
            {
                UiCore.Error(e.ToString());
            }
        }

        public void ToggleEditor()
        {
            if(screen == null)
                CreateUI();

            visible = !visible;
            preview = false;

            if(visible)
            {
                StartInputCapture();
            }
            else
            {
                StopInputCapture();
                popupOpen = false;
            }
        }

        public void CloseEditor()
        {
            if(visible)
                ToggleEditor();
        }

        void StartInputCapture()
        {
            if(screenOpen)
                return;

            screen.Open();
            screenOpen = true;
        }

        void StopInputCapture()
        {
            if(!screenOpen)
                return;

            screen.Close();
            screenOpen = false;
        }

        void SetStatus(string message)
        {
            using(var rtb = status.Rich.Builder)
                rtb.Color(Color.Gray).TextEscaped(message);
        }

        void UpdateTree()
        {
            treeRB.Start();

            treeRB.Text("Element Tree:");
            if(canvas.Children.Count > 0)
                TreeEntry(canvas, 0);
            else
                treeRB.Line().Color(Color.Gray).Text("(empty)");

            treeRB.Finish();
        }

        void TreeEntry(UiElementBase element, int level)
        {
            foreach(var c in element.Children)
            {
                treeRB.Line().Text('-', level).Text(" ");

                if(selected == c)
                    treeRB.Color(SelectionColor);

                treeRB.Text(c.ToString());

                if(selected == c)
                    treeRB.CloseLast();

                TreeEntry(c, level + 1);
            }
        }

        static UiButton SmallButton(string text, Action<UiButton> click, float width = 0f, TextAlignment align = TextAlignment.CENTER, string tooltip = null)
        {
            var button = new UiButton(text, tooltip, click);
            button.Size.Y = UiTheme.ButtonSmallHeight;
            button.Label.Align = align;
            if(width > 0f)
                button.Size.X = width;
            return button;
        }

        #region what controls a size
        /// <summary>
        /// For each axis, a mask of what controls it (0 = Size is free there). A label sizing itself, a container's
        /// FitHeight, Fill and the parent's width stretch are the only things that overwrite Size.
        /// </summary>
        static void Restrictions(UiElementBase e, out Restrict rx, out Restrict ry)
        {
            rx = 0;
            ry = 0;

            var parent = e.Parent as UiContainer;
            var label = e as UiLabel;
            var container = e as UiContainer;

            if(label != null && label.AutoSize)
            {
                ry |= Restrict.Auto;

                if(!label.Wrap && label.Align == TextAlignment.LEFT)
                    rx |= Restrict.Auto;
            }

            if(container != null && container.FitHeight && container.Layout != UiLayout.None)
                ry |= Restrict.Fit;

            if(parent != null)
            {
                if(parent.Layout == UiLayout.Vertical && parent.StretchContentWidth)
                    rx |= Restrict.Stretch;

                if(e.FillParentLayout && parent.Layout == UiLayout.Vertical)
                    ry |= Restrict.Fill;

                if(e.FillParentLayout && parent.Layout == UiLayout.Horizontal)
                    rx |= Restrict.Fill;
            }
        }

        static Color HandleColor(Restrict x, Restrict y)
        {
            if(x != Restrict.None && y != Restrict.None)
                return LockedColor;
            else if(x != Restrict.None || y != Restrict.None)
                return PartialColor;
            else
                return SelectionColor;
        }

        static Rectangle HandleRect(UiElementBase e)
        {
            return new Rectangle(e.Rect.Right - HandleSize, e.Rect.Bottom - HandleSize, HandleSize, HandleSize);
        }
        #endregion

        #region mouse editing
        static float Snap(float value)
        {
            return (float)Math.Round(value / Grid) * Grid;
        }

        /// <summary>Deepest element under the point (ignoring BlocksMouse), not looking inside <paramref name="skip"/> or scroll views.</summary>
        static UiElementBase Pick(UiElementBase e, Vector2 p, UiElementBase skip)
        {
            if(e == skip || !e.Visible)
                return null;

            var point = new Point((int)p.X, (int)p.Y);
            if(!e.Rect.Contains(point))
                return null;

            for(int i = e.Children.Count - 1; i >= 0; i--)
            {
                UiElementBase hit = Pick(e.Children[i], p, skip);
                if(hit != null)
                    return hit;
            }

            return e;
        }

        void HandleMouse()
        {
            if(!screen.HasFocus)
                return;

            if(!UiInput.HasCursor || !UiInput.LeftDown)
                drag = DragMode.None;

            if(!UiInput.HasCursor)
                return;

            Vector2 p = UiInput.Cursor;
            float s = UiTheme.Scale;
            bool onHandle = selected != null && root.HoveredElement == null && HandleRect(selected).Contains((int)p.X, (int)p.Y);
            handleHot = selected != null && (drag == DragMode.Resize || onHandle);

            // TODO: tooltips into its own thing
            var hovered = root.HoveredElement;
            if(hovered?.Tooltip != null)
            {
                tooltip.Rich.SetText(hovered.Tooltip);
                tooltip.Update();
                tooltip.Draw(UiInput.Cursor + new Vector2(32, 32), new UiElementBase.DrawArgs(MyScreenSpaceLayer.AboveEverything, 1f, 1f));
            }

            if(UiInput.LeftPressed && root.HoveredElement == null) // pressed on the canvas, not on the chrome
            {
                drag = DragMode.None;

                if(onHandle)
                {
                    drag = DragMode.Resize;

                    // both axes controlled, and some of it is not a setting of this element (so it cannot be pointed at): turn it off
                    Restrict rx, ry;
                    Restrictions(selected, out rx, out ry);
                    var parent = selected.Parent as UiContainer;
                    if(rx != Restrict.None && ry != Restrict.None && ((rx | ry) & Restrict.Stretch) != 0 && parent != null)
                    {
                        parent.StretchContentWidth = false;
                        rowsDirty = true;
                    }
                }
                else
                {
                    UiElementBase hit = Pick(canvas, p, null);
                    selected = hit == canvas ? null : hit;

                    if(selected != null)
                    {
                        drag = DragMode.Move;
                        grab = p - selected.PositionAbs;
                    }
                }
            }
            else if(selected != null && drag == DragMode.Resize)
            {
                // only axes nothing controls follow the mouse
                Restrict rx, ry;
                Restrictions(selected, out rx, out ry);
                Vector2 size = selected.Size;

                if(rx == Restrict.None)
                    size.X = Math.Max(Grid * 2, Snap((p.X - selected.PositionAbs.X) / s));

                if(ry == Restrict.None)
                    size.Y = Math.Max(Grid * 2, Snap((p.Y - selected.PositionAbs.Y) / s));

                selected.Size = size;
            }
            else if(selected != null && drag == DragMode.Move)
            {
                // where would it land: inside the container under the cursor (a leaf means its parent)
                UiElementBase target = Pick(canvas, p, selected);
                UiContainer drop = target as UiContainer;

                if(drop == null)
                    drop = target?.Parent as UiContainer ?? canvas;

                if(selected.Parent != drop)
                {
                    selected.Parent.Remove(selected);
                    drop.Add(selected);
                    rowsDirty = true; // the rows depend on the parent's layout
                }

                if(drop.Layout == UiLayout.None)
                {
                    selected.Position = new Vector2(
                        Snap((p.X - grab.X - drop.PositionAbs.X) / s),
                        Snap((p.Y - grab.Y - drop.PositionAbs.Y) / s));
                }
                else if(target != null && target != selected && target.Parent == drop)
                {
                    MoveToSibling(drop, selected, target, p);
                }
            }
        }

        /// <summary>Reorders in a stacking container once the cursor passes the middle of the sibling, so it does not flicker.</summary>
        static void MoveToSibling(UiContainer parent, UiElementBase e, UiElementBase target, Vector2 p)
        {
            var clonedChildren = parent.Children.ToList();

            int from = clonedChildren.IndexOf(e);
            int to = clonedChildren.IndexOf(target);
            bool vertical = parent.Layout == UiLayout.Vertical;
            bool pastMiddle = vertical ? p.Y > target.Rect.Y + target.Rect.Height / 2 : p.X > target.Rect.X + target.Rect.Width / 2;

            if(from == to || (from < to) != pastMiddle)
                return;

            clonedChildren.RemoveAt(from);
            clonedChildren.Insert(to, e);

            foreach(UiElementBase c in clonedChildren) parent.Remove(c);
            foreach(UiElementBase c in clonedChildren) parent.Add(c);
        }
        #endregion

        #region wireframes
        void DrawWireframes(float transitionAlpha)
        {
            //var safeF = MyScreenSpace.GetSafeGuiArea();
            //var safe = new Rectangle((int)safeF.X, (int)safeF.Y, (int)safeF.Width, (int)safeF.Height);
            UiDraw.CutBorder(canvas.Rect, 0, UiCorners.None, 1, UiTheme.TA(SafeAreaColor, transitionAlpha), root.Layer);

            DrawOutlines(canvas, transitionAlpha);

            if(selected == null)
                return;

            Restrict rx, ry;
            Restrictions(selected, out rx, out ry);
            UiDraw.CutBorder(selected.Rect, 0, UiCorners.None, 2, UiTheme.TA(SelectionColor, transitionAlpha), root.Layer);
            UiDraw.Fill(HandleRect(selected), UiTheme.TA(HandleColor(rx, ry), transitionAlpha), root.Layer);
        }

        void DrawOutlines(UiElementBase e, float transitionAlpha)
        {
            if(!e.Visible)
                return;

            if(e != canvas)
                UiDraw.CutBorder(e.Rect, 0, UiCorners.None, 1, UiTheme.TA(OutlineColor, transitionAlpha), root.Layer);

            for(int i = 0; i < e.Children.Count; i++)
            {
                DrawOutlines(e.Children[i], transitionAlpha);
            }
        }

        /// <summary>While the cursor is on the resize square, outlines the settings that control the size.</summary>
        void DrawHighlights(float transitionAlpha)
        {
            if(selected == null || !handleHot)
                return;

            Restrict rx, ry;
            Restrictions(selected, out rx, out ry);
            Color c = HandleColor(rx, ry);
            UiTheme.TA(transitionAlpha, ref c);

            Restrict all = rx | ry;
            Highlight("autosize", (all & Restrict.Auto) != 0, c);
            Highlight("wrap", (rx & Restrict.Auto) != 0, c); // these two also free the width of a label
            Highlight("align", (rx & Restrict.Auto) != 0, c);
            Highlight("fit", (all & Restrict.Fit) != 0, c);
            Highlight("fill", (all & Restrict.Fill) != 0, c);
        }

        void Highlight(string key, bool on, Color color) // color pre-transition-alpha'd
        {
            UiElementBase row;
            if(on && rowByKey.TryGetValue(key, out row))
                UiDraw.CutBorder(row.Rect, 0, UiCorners.None, 2, color, root.Layer);
        }
        #endregion

        #region add / delete
        class ElementInfo
        {
            public string Name;
            public Func<UiElementBase> Factory;

            public ElementInfo(string name, Func<UiElementBase> factory)
            {
                Name = name;
                Factory = factory;
            }
        }

        void Create(ElementInfo ei)
        {
            UiElementBase e = ei.Factory.Invoke();

            int count;
            counters.TryGetValue(ei.Name, out count);
            counters[ei.Name] = ++count;
            string varName = char.ToLowerInvariant(ei.Name[0]) + ei.Name.Substring(1);
            if(count > 1)
                varName += count.ToString();
            e.CustomData = varName;

            UiContainer parent;

            parent = selected as UiContainer ?? selected?.Parent as UiContainer ?? canvas;

            parent.Add(e);
            e.Position = new Vector2(16f, 16f);
            selected = e;
        }

        void Delete()
        {
            if(selected == null)
                return;

            UiElementBase parent = selected.Parent;
            parent?.Remove(selected);
            selected = parent == canvas ? null : parent;
        }

        void DeleteAll()
        {
            OpenPopup("Type 'yes' to confirm", "", (s) =>
            {
                if(s.Equals("yes", StringComparison.OrdinalIgnoreCase))
                {
                    selected = null;
                    foreach(var c in canvas.Children.ToArray())
                    {
                        canvas.Remove(c);
                    }
                    SetStatus("Cleared canvas");
                }
                return null;
            });
        }
        #endregion

        #region property rows (rebuilt when the selection changes)
        static bool IsIdentifier(string s)
        {
            if(s.Length == 0 || !(char.IsLetter(s[0]) || s[0] == '_'))
                return false;

            foreach(char c in s)
            {
                if(!char.IsLetterOrDigit(c) && c != '_')
                    return false;
            }

            return true;
        }

        static string Shorten(string s)
        {
            s = s.Replace("\n", "\\n");

            if(s.Length > 18)
                s = s.Substring(0, 18) + "...";

            return RichText.Escape(s);
        }

        void RebuildRows()
        {
            root.Select(null);

            builtFor = selected;
            rowsDirty = false;

            while(infoPanel.Children.Count > 0)
                infoPanel.Remove(infoPanel.Children[0]);

            refreshers.Clear();
            rowByKey.Clear();

            UiElementBase e = selected;
            var header = new UiLabel { Wrap = true };
            infoPanel.Add(header);

            if(e == null)
            {
                using(var rtb = header.Rich.Builder)
                    rtb.Color(Color.Gray).Text("Nothing selected. Click an element, or add one with the + buttons.");
                return;
            }

            refreshers.Add(() =>
            {
                using(var rtb = header.Rich.Builder)
                    rtb.Color(new Color(136, 204, 255)).TextEscaped(e.ToString()).CloseLast().Text($"({e.GetType().Name})");
            });

            var parent = e.Parent as UiContainer;
            Restrict rx, ry;
            Restrictions(e, out rx, out ry);

            var label = e as UiLabel;
            var check = e as UiCheckBox;
            var slider = e as UiSlider;
            var progress = e as UiProgressBar;
            var image = e as UiImage;
            var panel = e as UiPanel;
            var container = e as UiContainer;
            var scrollView = e as UiScrollView;
            var inputTextBox = e as UiInputTextBox;

            var editableText = e as IUiEditor_TextInput;
            var corners = e as IUiEditor_Corners;

            TextRow("Name", () => e.ToString(), s =>
            {
                if(!IsIdentifier(s))
                    return "Not a valid C# identifier.";

                e.CustomData = s;
                return null;
            });

            if(parent != null && parent != canvas)
            {
                ButtonRow($"Parent: {parent.ToString()}", (b) => selected = parent, "parent");
            }

            if(parent != null && parent.Layout == UiLayout.None)
            {
                NumberRow("X", () => e.Position.X, v => e.Position.X = v, Grid);
                NumberRow("Y", () => e.Position.Y, v => e.Position.Y = v, Grid);
            }

            if(rx == Restrict.None)
                NumberRow("Width", () => e.Size.X, v => e.Size.X = v, Grid);
            else
                Row(new RichTextBuilder().Color(Color.Gray).Text($"Width: {e.Size.X}").ToString());

            if(ry == Restrict.None)
                NumberRow("Height", () => e.Size.Y, v => e.Size.Y = v, Grid);
            else
                Row(new RichTextBuilder().Color(Color.Gray).Text($"Height: {e.Size.Y}").ToString());

            ToggleRow("Fill parent layout axis", () => e.FillParentLayout, v => e.FillParentLayout = v, "fill");

            Row(new RichTextBuilder().Color(Color.Gray).Text(e.GetType().Name.Substring(2)).ToString());

            if(editableText != null)
            {
                TextRow("Text", () => editableText.Label.Rich.Text, s =>
                {
                    var errors = new List<string>();
                    editableText.Label.Rich.SetText(s, errors);
                    if(errors.Count > 0)
                        return string.Join("\n", errors);
                    return null;
                });
            }

            if(corners != null)
            {
                //string[] names = MyEnum<UiCorners>.Values.Select(v => MyEnum<UiCorners>.GetName(v)).ToArray();
                //CycleRow("Corners", names, () => (int)corners.Corners, i => corners.Corners = (UiCorners)i, nameof(corners.Corners));

                string[] names = { "BR", "BL", "TR", "TL" };
                int[] values = { (int)UiCorners.BottomRight, (int)UiCorners.BottomLeft, (int)UiCorners.TopRight, (int)UiCorners.TopLeft };
                FlagsRow("Corners", values, names, () => (int)corners.Corners, (v) => corners.Corners = (UiCorners)v, nameof(corners.Corners));
            }

            if(container != null && scrollView == null) // skip scrollview as it handles these automatically
            {
                ToggleRow("Resize with content", () => container.FitHeight, v => container.FitHeight = v, "fit");

                string[] names = MyEnum<UiLayout>.Values.Select(v => MyEnum<UiLayout>.GetName(v)).ToArray();
                CycleRow("Layout", names, () => (int)container.Layout, i => container.Layout = (UiLayout)i, null);

                NumberRow("Spacing", () => container.Spacing, v => container.Spacing = v, 2f);
                NumberRow("Padding", () => container.Padding, v => container.Padding = v, 2f);
                ToggleRow(new RichTextBuilder().Text("Stretch content width\n").Scale(0.5f).Text("(vertical only)").ToString(),
                    () => container.StretchContentWidth, v => container.StretchContentWidth = v, null);
            }

            if(panel != null)
            {
                NumberRow("Cut size", () => panel.CutSize, v => panel.CutSize = (int)v, 2f, nameof(panel.CutSize));
                ToggleRow("Draw background", () => panel.DrawBackground, (v) => panel.DrawBackground = v, nameof(panel.DrawBackground));
            }

            if(label != null)
            {
                ToggleRow("Wrap", () => label.Wrap, v => label.Wrap = v, "wrap");
                ToggleRow("Auto size", () => label.AutoSize, v => label.AutoSize = v, "autosize");
                ToggleRow("Vertical center", () => label.VerticalCenter, v => label.VerticalCenter = v, null);

                string[] names = MyEnum<TextAlignment>.Values.Select(v => MyEnum<TextAlignment>.GetName(v)).ToArray();
                CycleRow("Align", names, () => (int)label.Align, i => label.Align = (TextAlignment)i, "align");
            }

            if(check != null)
            {
                ToggleRow("Checked", () => check.Checked, v => check.Checked = v, nameof(check.Checked));
            }

            if(slider != null)
            {
                NumberRow("Min", () => slider.Min, v => slider.Min = v, 1f);
                NumberRow("Max", () => slider.Max, v => slider.Max = v, 1f);
                NumberRow("Value", () => slider.Value, v => slider.Value = v, 1f);
                NumberRow("Step", () => slider.Step, v => slider.Step = Math.Max(0f, v), 1f);
                ToggleRow("Show value", () => slider.ShowValue, v => slider.ShowValue = v, null);
                TextRow("Format", () => slider.ValueFormat, s => { slider.ValueFormat = s; return null; });
            }

            if(progress != null)
            {
                NumberRow("Value", () => progress.Value, v => progress.Value = Math.Max(0f, Math.Min(1f, (float)Math.Round(v, 2))), 0.1f);
            }

            if(image != null)
            {
                //TextRow("Material", () => image.Material.String, s =>
                //{
                //    image.Material = MyStringId.GetOrCompute(s);
                //    return null;
                //});

                ButtonRow($"Material: {image.Material.String}", (b) =>
                {
                    var browser = new MaterialBrowser((r) => image.Material = MyStringId.GetOrCompute(r));
                }, nameof(image.Material), "Open");
            }

            if(inputTextBox != null)
            {
                ToggleRow("Multiline", () => inputTextBox.Multiline, v => inputTextBox.Multiline = v, nameof(inputTextBox.Multiline));
            }
        }

        /// <summary>A line with a fixed-width title on the left, for the rows that have buttons on the right.</summary>
        UiContainer RowLeft(string title)
        {
            var row = new UiContainer { Layout = UiLayout.Horizontal, FitHeight = true, Spacing = 4f };
            var name = new UiLabel(title) { Wrap = true };
            name.Size.X = 76f;
            row.Add(name);
            infoPanel.Add(row);
            return row;
        }

        UiContainer Row(string title)
        {
            var row = new UiContainer { Layout = UiLayout.Horizontal, FitHeight = true, Spacing = 4f };
            var label = new UiLabel(title)
            {
                Wrap = true,
                AutoSize = true,
                FillParentLayout = true,
            };
            row.Add(label);
            infoPanel.Add(row);
            return row;
        }

        void NumberRow(string title, Func<float> get, Action<float> set, float step, string key = null)
        {
            UiContainer row = RowLeft(title);
            UiButton minus = SmallButton("-", b => set(get() - step), 24f);
            UiButton plus = SmallButton("+", b => set(get() + step), 24f);
            UiButton value = SmallButton(string.Empty, b => OpenPopup("Enter " + title.ToLowerInvariant(), get().ToString("0.##", CultureInfo.InvariantCulture), s =>
            {
                float f;
                if(!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f))
                    return "Not a number.";

                set(f);
                return null;
            }));
            value.FillParentLayout = true;

            row.Add(minus);
            row.Add(value);
            row.Add(plus);

            float last = float.NaN;
            refreshers.Add(() =>
            {
                float v = get();
                if(v != last)
                {
                    last = v;
                    value.Label.Text = v.ToString("0.##", CultureInfo.InvariantCulture);
                }
            });

            if(key != null)
                rowByKey[key] = row;
        }

        /// <summary><paramref name="set"/> returns an error message, or null when the value was accepted.</summary>
        void TextRow(string title, Func<string> get, PopupDel set)
        {
            UiContainer row = RowLeft(title);
            UiButton value = SmallButton(string.Empty, b => OpenPopup("Edit " + title.ToLowerInvariant(), get().Replace("\n", "\\n"), s => set(s.Replace("\\n", "\n"))));
            value.FillParentLayout = true;
            row.Add(value);

            refreshers.Add(() => value.Label.Text = Shorten(get()));
        }

        void ToggleRow(string title, Func<bool> get, Action<bool> set, string key)
        {
            var box = new UiCheckBox(title, get(), c =>
            {
                set(c.Checked);
                rowsDirty = true; // toggles can change which rows apply
            });
            box.Size.Y = 24f;
            infoPanel.Add(box);

            if(key != null)
                rowByKey[key] = box;

            refreshers.Add(() => box.Checked = get());
        }

        void CycleRow(string title, string[] labels, Func<int> get, Action<int> set, string key)
        {
            UiButton button = SmallButton(string.Empty, b =>
            {
                set((get() + 1) % labels.Length);
                rowsDirty = true;
            });
            infoPanel.Add(button);

            if(key != null)
                rowByKey[key] = button;

            refreshers.Add(() => button.Label.Rich.SetText(title + ": " + labels[get()]));
        }

        void ButtonRow(string label, Action<UiButton> click, string key, string tooltip = null)
        {
            UiButton button = SmallButton(label, click, tooltip: tooltip);
            infoPanel.Add(button);

            if(key != null)
                rowByKey[key] = button;
        }

        public void FlagsRow(string title, int[] values, string[] names, Func<int> get, Action<int> set, string key)
        {
            UiContainer row = RowLeft(title);

            for(int i = 0; i < values.Length; i++)
            {
                int index = i; // required for proper capture
                var button = SmallButton(names[index], (b) =>
                {
                    int val = values[index];
                    int flags = get();
                    if((flags & val) != 0)
                        set(flags & ~val);
                    else
                        set(flags | val);
                    rowsDirty = true;
                });
                button.Size.X = button.Size.Y;
                row.Add(button);

                refreshers.Add(() =>
                {
                    button.Tint = (get() & values[index]) != 0 ? Color.Lime : Color.Red;
                });
            }

            if(key != null)
                rowByKey[key] = row;
        }
        #endregion

        // TODO replace this popup with new UI one
        #region text popup
        /// <summary>
        /// <paramref name="apply"/> = input string, output ERROR (use null for all ok)
        /// </summary>
        void OpenPopup(string title, string initial, PopupDel apply)
        {
            popup.TitleLabel.Rich.SetText(title);
            popupBuffer.Clear().Append(initial);
            popupApply = apply;
            popupError = null;
            popupOpen = true;
        }

        void ClosePopup()
        {
            popupOpen = false;
            popupApply = null;
        }

        void CommitPopup()
        {
            if(popupApply == null)
                return;

            popupError = popupApply(popupBuffer.ToString());

            if(popupError == null)
                ClosePopup();
        }

        void UpdatePopup()
        {
            if(!screen.HasFocus)
                return;

            var input = MyAPIGateway.Input;

            foreach(char c in input.TextInput)
            {
                if(!char.IsControl(c)) // backspace / enter / tab arrive as control characters, they are handled below
                    popupBuffer.Append(c);
            }

            if(input.IsNewKeyPressed(MyKeys.Back) && popupBuffer.Length > 0)
                popupBuffer.Length--;

            if(input.IsNewKeyPressed(MyKeys.Enter))
                CommitPopup();

            var rtb = new RichTextBuilder(popupText.Rich);
            rtb.TextEscaped(popupBuffer);
            rtb.Color(Color.Gray).Text('_');

            if(popupError != null)
                rtb.CleanLine().Color(Color.Red).TextEscaped(popupError);

            rtb.Finish();
        }
        #endregion

        #region Material browser
        class MaterialBrowser
        {
            UiGenericPopupScreen Screen;
            Action<string> Submit;

            string MaterialSelection;

            public MaterialBrowser(Action<string> submit)
            {
                Vector2 imageSize = new Vector2(128, 128);

                Screen = new UiGenericPopupScreen("Material Browser", UiTheme.SafeArea);
                Submit = submit;

                Screen.Panel.UsePlayerOpacity = false;

                var scrollArea = new UiScrollView()
                {
                    Size = new Vector2(UiTheme.SafeArea.X, 300),
                    FillParentLayout = true,
                };
                Screen.AddElement(scrollArea);
                var page = scrollArea;

                var rtb = new RichTextBuilder();
                string H1Markup = rtb.Start().Scale(1.4f).Color(Color.White).ToString();
                string H2Markup = rtb.Start().Scale(1.2f).Color(Color.White).ToString();

                {
                    var group = CreateGroup(H1Markup + "Transparent materials", page, forIcons: true);

                    foreach(var def in MyDefinitionManager.Static.GetTransparentMaterialDefinitions())
                    {
                        group.Add(CreateIcon(def.Id.SubtypeName, def.Context, imageSize));
                    }
                }

                {
                    var group = CreateGroup(H1Markup + "GUI textures", page, forIcons: false);

                    foreach(var def in MyDefinitionManager.Static.GetAllDefinitions<MyGuiTextureAtlasDefinition>())
                    {
                        if(def.Textures == null || def.Textures.Count == 0)
                            continue;

                        var subGroup = CreateGroup(H2Markup + def.Id.SubtypeName, group, forIcons: true);

                        foreach(var texture in def.Textures)
                        {
                            subGroup.Add(CreateIcon(texture.Key.String, def.Context, imageSize));
                        }
                    }
                }

                {
                    var group = CreateGroup(H1Markup + "LCD textures", page, forIcons: true);

                    foreach(var def in MyDefinitionManager.Static.GetLCDTexturesDefinitions())
                    {
                        group.Add(CreateIcon(def.Id.SubtypeName, def.Context, imageSize));
                    }
                }

                {
                    var group = CreateGroup(H1Markup + "Definition icons", page, forIcons: false);

                    string[] groupNames = { "Blocks", "Items", "Other" };

                    foreach(var groupBlocksOrNot in MyDefinitionManager.Static.GetAllDefinitions().GroupBy(d =>
                    {
                        if(d is MyCubeBlockDefinition) return 0;
                        else if(d is MyPhysicalItemDefinition) return 1;
                        else return 2;
                    }))
                    {
                        var subGroup = CreateGroup(H2Markup + groupNames[groupBlocksOrNot.Key], group, forIcons: false);

                        foreach(var groupDefs in groupBlocksOrNot.GroupBy(d => d.Id.TypeId))
                        {
                            if(!groupDefs.Any(d => d.Icons != null && d.Icons.Length > 0))
                                continue;

                            var subGroup2 = CreateGroup(H2Markup + groupDefs.Key.ToString(), group, forIcons: true);

                            foreach(var def in groupDefs)
                            {
                                if(def.Icons == null || def.Icons.Length == 0)
                                    continue;

                                subGroup2.Add(CreateIcon(def.Id.ToString(), def.Context, imageSize));
                            }
                        }
                    }
                }

                //Screen.Root.Origin = MyScreenSpace.NormalizedToPixels(Vector2.Zero);
                Screen.Root.Update();

                Screen.Open();
                Screen.OnSubmit += Screen_OnSubmit;
                Screen.OnCancel += Screen_OnCancel;
                Screen.OnUpdate += Screen_OnUpdate;
            }

            bool Screen_OnCancel()
            {
                return true;
            }

            bool Screen_OnSubmit()
            {
                if(MaterialSelection != null)
                {
                    Submit?.Invoke(MaterialSelection);
                    return true;
                }
                else
                {
                    return false;
                }
            }

            void Screen_OnUpdate()
            {
                string mat = Screen?.Root?.SelectedElement?.CustomData as string;
                if(mat != null && MaterialSelection != mat)
                {
                    MaterialSelection = mat;
                }
            }

            static UiContainer CreateGroup(string title, UiContainer addTo, bool forIcons)
            {
                var panel = new UiPanel(title);
                addTo.Add(panel);
                panel.Size.X = UiTheme.SafeArea.X;
                panel.Background = Color.Darken(UiTheme.PanelFill, 0.2f);

                if(forIcons)
                {
                    panel.Layout = UiLayout.Horizontal;
                    panel.FitHeight = true;
                    panel.Wrap = true;
                }
                else
                {
                    panel.Layout = UiLayout.Vertical;
                    panel.FitHeight = true;
                }
                return panel;

                /*
                addTo.Add(new UiSeparator());
                addTo.Add(new UiLabel(title) { Align = TextAlignment.CENTER });

                var container = new UiContainer()
                {
                    Size = new Vector2(UiTheme.SafeArea.X, 30),
                    Layout = UiLayout.Horizontal,
                    FitHeight = true,
                    Wrap = true,
                };
                addTo.Add(container);
                return container;
                */
            }

            static UiContainer CreateIcon(string material, MyModContext context, Vector2 imageSize)
            {
                MyStringId matId = MyStringId.GetOrCompute(material);
                Vector2 textureSize = MyScreenSpaceSprite.GetTextureSize(matId);
                float aspectRatio = textureSize.X / textureSize.Y;

                Vector2 spriteSize = imageSize;
                if(aspectRatio > 1)
                    spriteSize.Y /= aspectRatio;
                else if(aspectRatio < 1)
                    spriteSize.X *= aspectRatio;

                var box = new UiContainer()
                {
                    Layout = UiLayout.Vertical,
                    FitHeight = true,
                    Size = Vector2.Max(spriteSize, imageSize / 2),
                };

                var img = new UiImage(material, spriteSize.X, spriteSize.Y);
                var text = new UiLabel()
                {
                    Align = TextAlignment.CENTER,
                    Wrap = true,
                    WrapSplitWords = true,
                    AutoSize = true,
                    Scale = 0.6f,
                };
                text.Size.X = img.Size.X;

                var rtb = new RichTextBuilder(text.Rich);
                rtb.Text(material).Line().Scale(0.5f).Number(textureSize.X, 0).Text('x').Number(textureSize.Y, 0);
                rtb.Finish();

                box.Add(img);
                box.Add(text);

                box.CustomData = material;
                box.BlocksMouse = true;

                box.Tooltip = $"Resolution: {textureSize.X:0}x{textureSize.Y:0}" +
                              $"\nFile: {(context?.CurrentFile ?? "(unknown)")}" +
                              $"\nMod: {(context == null ? "(null context)" : context.IsBaseGame ? "(basegame)" : $"{context.ModItem.FriendlyName ?? context.ModItem.Name} ({context.ModItem.PublishedFileId})")}";

                return box;
            }
        }
        #endregion

        #region Export
        void ExportToFile()
        {
            string code = BuildCode();

            using(var writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(ExportFile, typeof(UiEditorSession)))
                writer.Write(code);

            SetStatus("Wrote " + ExportFile + " to the mod's local storage (" + code.Length + " chars).");
        }

        void ExportToClipboard()
        {
            string code = BuildCode();
            MyClipboardHelper.SetClipboard(code);
            SetStatus("Copied " + code.Length + " chars to the clipboard.");
        }

        readonly StringBuilder exportSB = new StringBuilder();

        string BuildCode()
        {
            exportSB.Clear();
            exportedNames.Clear();
            exportSB.Append("// Generated by the SEUi editor. 'root' is your UiRoot (or any UiContainer). Sizes and positions are layout units.\n\n");

            for(int i = 0; i < canvas.Children.Count; i++)
                ExportElement(canvas.Children[i], "root", canvas);

            return exportSB.ToString();
        }

        /// <summary>Only writes what the layout engine will actually read: positions in free containers, sizes on axes nothing else controls.</summary>
        void ExportElement(UiElementBase e, string parentVar, UiContainer parent)
        {
            string varName = (e.CustomData as string) ?? e.GetType().Name;
            var editableText = e as IUiEditor_TextInput;
            var label = e as UiLabel;
            var check = e as UiCheckBox;
            var slider = e as UiSlider;
            var progress = e as UiProgressBar;
            var image = e as UiImage;
            var container = e as UiContainer;
            bool plain = container != null && !(e is UiScrollView);

            string args = string.Empty;
            if(editableText != null && progress == null && !string.IsNullOrEmpty(editableText.Label.Rich.Text)) args = CodeQuotes(editableText.Label.Rich.Text);
            if(check != null && check.Checked) args += ", true";
            if(slider != null) args = CodeFloat(slider.Min) + ", " + CodeFloat(slider.Max) + ", " + CodeFloat(slider.Value);
            if(image != null) args = CodeQuotes(image.Material.String) + ", " + CodeFloat(image.Size.X) + ", " + CodeFloat(image.Size.Y);

            exportSB.Append("var ").Append(varName).Append(" = new ").Append(e.GetType().Name).Append('(').Append(args).Append(");\n");
            if(!exportedNames.Add(varName))
                exportSB.Append("// ^ DUPLICATE NAME, rename it in the editor\n");

            if(parent.Layout == UiLayout.None)
                CodeLine(varName, $"{nameof(label.Position)} = new Vector2(" + CodeFloat(e.Position.X) + ", " + CodeFloat(e.Position.Y) + ")");

            if(image == null) // an image carries its size in the constructor
            {
                Restrict rx, ry;
                Restrictions(e, out rx, out ry);

                if(rx == Restrict.None && ry == Restrict.None) CodeLine(varName, $"{nameof(label.Size)} = new Vector2(" + CodeFloat(e.Size.X) + ", " + CodeFloat(e.Size.Y) + ")");
                else if(rx == Restrict.None) CodeLine(varName, $"{nameof(label.Size)}.X = " + CodeFloat(e.Size.X));
                else if(ry == Restrict.None) CodeLine(varName, $"{nameof(label.Size)}.Y = " + CodeFloat(e.Size.Y));
            }

            if(e.FillParentLayout) CodeLine(varName, $"{nameof(label.FillParentLayout)} = true");

            if(label != null)
            {
                if(label.Wrap) CodeLine(varName, $"{nameof(label.Wrap)} = true");
                if(!label.AutoSize) CodeLine(varName, $"{nameof(label.AutoSize)} = false");
                if(label.VerticalCenter) CodeLine(varName, $"{nameof(label.VerticalCenter)} = true");
                if(label.Align != TextAlignment.LEFT) CodeLine(varName, $"{nameof(label.Align)} = {nameof(TextAlignment)}.{label.Align}");
            }

            if(slider != null)
            {
                if(slider.Step > 0f)
                    CodeLine(varName, $"{nameof(slider.Step)} = " + CodeFloat(slider.Step));

                if(slider.ShowValue)
                {
                    CodeLine(varName, $"{nameof(slider.ShowValue)} = true");
                    CodeLine(varName, $"{nameof(slider.ValueFormat)} = " + CodeQuotes(slider.ValueFormat));
                }
            }

            if(progress != null)
            {
                if(progress.Value != 0f)
                    CodeLine(varName, $"{nameof(progress.Value)} = " + CodeFloat(progress.Value));

                if(editableText.Label.Rich.Text.Length > 0)
                    CodeLine(varName, $"{nameof(progress.Label)}.Label.Rich.SetText({CodeQuotes(editableText.Label.Rich.Text)})");
            }

            if(plain)
            {
                var panel = e as UiPanel;
                if(panel != null && !string.IsNullOrEmpty(panel.TitleLabel.Rich.Text))
                    CodeLine(varName, $"{nameof(panel.TitleLabel)}.Rich.SetText({CodeQuotes(panel.TitleLabel.Rich.Text)})");

                if(panel != null || container.Layout != UiLayout.None)
                    CodeLine(varName, $"{nameof(container.Layout)} = {nameof(UiLayout)}.{container.Layout}");

                if(container.Layout != UiLayout.None)
                {
                    CodeLine(varName, $"{nameof(container.Spacing)} = " + CodeFloat(container.Spacing));
                    CodeLine(varName, $"{nameof(container.Padding)} = " + CodeFloat(container.Padding));
                }

                if(container.FitHeight) CodeLine(varName, $"{nameof(container.FitHeight)} = true");
                if(!container.StretchContentWidth) CodeLine(varName, $"{nameof(container.StretchContentWidth)} = false");
            }

            exportSB.Append(parentVar).Append(".Add(").Append(varName).Append(");\n\n");

            var scrollView = e as UiScrollView;
            if(scrollView != null)
            {
                //exportSB.Append("// TODO: add the rows with ").Append(name).Append(".Content.Add(...)\n\n");

                foreach(UiElementBase c in scrollView.Content.Children)
                {
                    ExportElement(c, varName + ".Content", scrollView.Content);
                }
            }

            if(plain)
            {
                for(int i = 0; i < container.Children.Count; i++)
                    ExportElement(container.Children[i], varName, container);
            }
        }

        static string CodeNumber(float value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        static string CodeFloat(float value)
        {
            return CodeNumber(value) + "f";
        }

        static string CodeQuotes(string text)
        {
            return "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", string.Empty).Replace("\n", "\\n") + "\"";
        }

        void CodeLine(string name, string rest)
        {
            exportSB.Append(name).Append('.').Append(rest).Append(";\n");
        }
        #endregion
    }

    /// <summary>Open while editing: it is what shows the mouse cursor and keeps clicks from reaching the game.</summary>
    class UiEditorScreen : MyModScreen
    {
        public event Action OnManualClose;

        public UiEditorScreen() : base("SEUiEditor", null, null, null, null, false)
        {
            this.DrawMouseCursor = true;
            this.PausesGameInSinglePlayer = false;
            this.EnabledBackgroundFade = false;
            this.SkipTransition = true;
            this.CloseButtonEnabled = false; // important because pressing enter would trigger this
        }

        protected override bool OnCancelling()
        {
            try
            {
                OnManualClose?.Invoke();
            }
            catch(Exception e)
            {
                UiCore.Error(e.ToString());
            }
            return true;
        }
    }
}
