using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.GUI.TextPanel;
using VRage.Input;
using VRage.Library.Utils;
using VRage.Utils;
using VRageMath;

namespace Digi.ScreenSpaceUI.Editor
{
    // Basic in-game visual editor for the Ui* classes. Delete this file and nothing else is affected.
    //
    // Ctrl+F11 opens/closes it (closing the mouse screen, e.g. with Escape, closes it too; the design is kept).
    // Everything is edited with the real layout engine, so what you see is what the exported code builds.
    //   * Toolbox (left of the safe GUI area): "+ Kind" adds into the selected container, or next to the selected element.
    //   * Drag an element to move it. In a free (Layout None) container it follows the mouse; in a stacking
    //     container, dragging over a sibling reorders. Dropping over another container moves it in there.
    //   * The square at the selection's bottom-right resizes it:
    //       cyan   = both axes are free
    //       yellow = one axis is controlled by a setting, only the free axis changes
    //       red    = both axes are controlled: nothing changes; the settings in the right-hand box that do it light up
    //                while the cursor is on the square. If the cause is not one of this element's own settings
    //                (a parent that stretches it) using the square turns that off instead.
    //   * Properties (right of the safe GUI area): toggles, cycle buttons and +/- steppers. Click a number or a text value
    //     to type it (Enter = OK, Backspace works). In text, write \n for a line break.
    //   * Hold ALT: the mouse screen closes so you can control the game, and all editor chrome and wireframes are
    //     hidden, leaving the design as it would render.
    //   * Export: "Export to file" writes UiEditorExport.cs to the mod's local storage folder, "Export to clipboard"
    //     copies it. Paste it where you build your UI; 'root' is your UiRoot or any container. Variables use the
    //     editor names so you can hook events afterwards.
    //
    // Not covered: events/logic, colours (use markup in the text), the rows inside a UiScrollView (exported empty),
    // loading a design back from code.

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

        // ------------------------------------------------------------------ setup / frame

        public override void LoadData()
        {
            if(MyAPIGateway.Utilities == null || MyAPIGateway.Utilities.IsDedicated)
                return;

            AddElementKind("Label", () => new UiLabel("Label"));
            AddElementKind("Button", () => new UiButton("Button"));
            AddElementKind("InputTextBox", () => new UiInputTextBox("Editable text..."));
            AddElementKind("CheckBox", () => new UiCheckBox("CheckBox"));
            AddElementKind("Slider", () => new UiSlider(0f, 100f, 33f));
            AddElementKind("ProgressBar", () => new UiProgressBar() { Value = 0.75f, });
            AddElementKind("Image", () => new UiImage("Square", 64, 64));
            AddElementKind("Separator", () => new UiSeparator());
            AddElementKind("Panel", () => new UiPanel("Optional title"));
            AddElementKind("Container", () => new UiContainer());
            AddElementKind("ScrollView", () => new UiScrollView());

            screen = new UiEditorScreen();
            screen.OnManualClose += CloseEditor;
            root = new UiRoot(screen);

            toolbox = new UiPanel("UI Editor") { Size = new Vector2(224f, 0f), Padding = 10f, Spacing = 4f, FitHeight = true };

            foreach(ElementInfo ei in ElementKinds.Values)
            {
                toolbox.Add(Btn("+ " + ei.Name, b => Create(ei), align: TextAlignment.LEFT));
            }

            toolbox.Add(new UiSeparator());
            toolbox.Add(Btn("Select parent", b => { if(selected != null && selected.Parent != canvas) selected = selected.Parent; }));
            toolbox.Add(Btn("Delete", b => Delete()));
            toolbox.Add(Btn("Delete all", b => DeleteAll()));
            toolbox.Add(Btn("Export to file", b => ExportToFile()));
            toolbox.Add(Btn("Export to clipboard", b => ExportToClipboard()));
            toolbox.Add(Btn("Close editor", b => ToggleEditor()));

            status = new UiLabel { Wrap = true };
            SetStatus("Hold ALT to preview.");
            toolbox.Add(status);

            treeText = new UiLabel();
            treeText.Wrap = false;
            treeText.FillParentLayout = true;
            treeText.AutoSize = true;
            treeRB = new RichTextBuilder(treeText.Rich);

            treeScroll = new UiScrollView();
            treeScroll.FillParentLayout = true;
            treeScroll.Content.Add(treeText);
            toolbox.Add(treeScroll);

            infoPanel = new UiPanel { Size = new Vector2(230f, 0f), Padding = 10f, Spacing = 4f, FitHeight = true };

            popup = new UiPanel { Size = new Vector2(420f, 0f), Padding = 16f, Spacing = 10f, FitHeight = true, Visible = false };
            popupText = new UiLabel { Wrap = true };
            popup.Add(popupText);

            var buttons = new UiContainer { Layout = UiLayout.Horizontal, FitHeight = true };
            UiButton ok = Btn("OK (Enter)", b => CommitPopup());
            UiButton cancel = Btn("Cancel", b => ClosePopup());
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

        protected override void UnloadData()
        {
            CloseEditor();
            root = null;
        }

        void AddElementKind(string name, Func<UiElementBase> factory)
        {
            ElementKinds[name] = new ElementInfo(name, factory);
        }

        public override void Draw()
        {
            if(root == null)
                return;

            var input = MyAPIGateway.Input;

            // DEBUG testing
            if(input.IsNewKeyPressed(MyKeys.J))
            {
                new UiPopupScreen("hey", "yes",
                    onSubmit: (string v, out string error) =>
                    {
                        error = null;

                        if(v == "yes")
                            error = "WHY SO POSITIVE <.<";

                        MyAPIGateway.Utilities.ShowNotification("submit");
                    }, onCancel: () =>
                    {
                        MyAPIGateway.Utilities.ShowNotification("cancelled");
                    }
                );
            }

            if(input.IsNewKeyPressed(MyKeys.F11) && input.IsAnyCtrlKeyPressed())
            {
                if(!visible || (visible && screen.HasFocus))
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

            for(int i = 0; i < refreshers.Count; i++)
                refreshers[i]();

            root.Update();

            // chrome sits outside the safe GUI area, against the window edges (units are relative to the safe area's corner)
            RectangleF safe = MyScreenSpace.GetSafeGuiArea();
            float s = UiTheme.Scale;
            canvas.Size = new Vector2(safe.Width / s, safe.Height / s);
            // TODO: fix canvas not getting input from outside safe area...

            toolbox.Position = new Vector2(-safe.X / s + Margin, -safe.Y / s + Margin);
            infoPanel.Position = new Vector2((safe.X + safe.Width) / s - Margin - infoPanel.Size.X, -safe.Y / s + Margin);
            popup.Position = new Vector2((canvas.Size.X - popup.Size.X) * 0.5f, canvas.Size.Y * 0.3f);

            if(!preview && !popupOpen)
                HandleMouse();

            canvas.Update();
            canvas.Draw(root.Layer, root.Origin);

            if(!preview)
                DrawWireframes();

            root.Draw();

            if(!preview)
                DrawHighlights();
        }

        public void ToggleEditor()
        {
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
            status.Rich.SetText("<c:gray>" + RichText.Escape(message) + "</>");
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
                treeRB.Line().Text(' ', level).Text("• ");
                if(selected == c)
                    treeRB.Color(SelectionColor);
                treeRB.Text(NameOf(c)).CloseLast();
                TreeEntry(c, level + 1);
            }
        }

        static UiButton Btn(string text, Action<UiButton> click, float width = 0f, TextAlignment align = TextAlignment.CENTER)
        {
            var button = new UiButton(text, click);
            button.Label.Align = align;
            button.Size.Y = 26f;

            // DEBUG
            button.Tooltip = "<c:red>[DEBUG]</> test tooltip for " + text;

            if(width > 0f)
                button.Size.X = width;

            return button;
        }

        // ------------------------------------------------------------------ what controls a size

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

        // ------------------------------------------------------------------ mouse editing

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

            var hovered = root.HoveredElement;
            if(hovered?.Tooltip != null)
            {
                tooltip.Rich.SetText(hovered.Tooltip);
                tooltip.Update();
                tooltip.Draw(MyScreenSpaceLayer.AboveEverything, UiInput.Cursor + new Vector2(32, 32));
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
                        grab = p - selected.Abs;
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
                    size.X = Math.Max(Grid * 2, Snap((p.X - selected.Abs.X) / s));

                if(ry == Restrict.None)
                    size.Y = Math.Max(Grid * 2, Snap((p.Y - selected.Abs.Y) / s));

                selected.Size = size;
            }
            else if(selected != null && drag == DragMode.Move)
            {
                // where would it land: inside the container under the cursor (a leaf means its parent)
                UiElementBase target = Pick(canvas, p, selected);
                UiContainer drop = target as UiContainer;

                // DEBUG ...???
                //if(drop == null || target is UiScrollView)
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
                        Snap((p.X - grab.X - drop.Abs.X) / s),
                        Snap((p.Y - grab.Y - drop.Abs.Y) / s));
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

        // ------------------------------------------------------------------ wireframes

        void DrawWireframes()
        {
            var safeF = MyScreenSpace.GetSafeGuiArea();
            var safe = new Rectangle((int)safeF.X, (int)safeF.Y, (int)safeF.Width, (int)safeF.Height);
            UiDraw.CutBorder(safe, 0, UiCorners.None, 1, SafeAreaColor, root.Layer);

            DrawOutlines(canvas);

            if(selected == null)
                return;

            Restrict rx, ry;
            Restrictions(selected, out rx, out ry);
            UiDraw.CutBorder(selected.Rect, 0, UiCorners.None, 2, SelectionColor, root.Layer);
            UiDraw.Fill(HandleRect(selected), HandleColor(rx, ry), root.Layer);
        }

        void DrawOutlines(UiElementBase e)
        {
            if(!e.Visible)
                return;

            if(e != canvas)
                UiDraw.CutBorder(e.Rect, 0, UiCorners.None, 1, OutlineColor, root.Layer);

            for(int i = 0; i < e.Children.Count; i++)
            {
                DrawOutlines(e.Children[i]);
            }
        }

        /// <summary>While the cursor is on the resize square, outlines the settings that control the size.</summary>
        void DrawHighlights()
        {
            if(selected == null || !handleHot)
                return;

            Restrict rx, ry;
            Restrictions(selected, out rx, out ry);
            Color c = HandleColor(rx, ry);
            Restrict all = rx | ry;

            Highlight("autosize", (all & Restrict.Auto) != 0, c);
            Highlight("wrap", (rx & Restrict.Auto) != 0, c);   // these two also free the width of a label
            Highlight("align", (rx & Restrict.Auto) != 0, c);
            Highlight("fit", (all & Restrict.Fit) != 0, c);
            Highlight("fill", (all & Restrict.Fill) != 0, c);
        }

        void Highlight(string key, bool on, Color color)
        {
            UiElementBase row;
            if(on && rowByKey.TryGetValue(key, out row))
                UiDraw.CutBorder(row.Rect, 0, UiCorners.None, 2, color, root.Layer);
        }

        // ------------------------------------------------------------------ add / delete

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
            e.Tag = varName;

            UiContainer parent;
            var scrollSelected = selected as UiScrollView;
            if(scrollSelected != null)
                parent = scrollSelected.Content;
            else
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

        // ------------------------------------------------------------------ property rows (rebuilt when the selection changes)

        static UiLabel TextOf(UiElementBase e)
        {
            return (e as UiLabel)
                ?? (e as UiButton)?.Label
                ?? (e as UiCheckBox)?.Label
                ?? (e as UiPanel)?.TitleLabel
                ?? (e as UiProgressBar)?.Label;
        }

        static string NameOf(UiElementBase e)
        {
            return e.Tag as string ?? e.GetType().Name;
        }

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
                header.Text = "<c:gray>Nothing selected. Click an element, or add one with the + buttons.</>";
                return;
            }

            refreshers.Add(() => header.Text = "<c:88CCFF>" + RichText.Escape(NameOf(e)) + "</> (" + e.GetType().Name + ")");

            var parent = e.Parent as UiContainer;
            Restrict rx, ry;
            Restrictions(e, out rx, out ry);

            UiLabel textInput = TextOf(e);
            var label = e as UiLabel;
            var check = e as UiCheckBox;
            var slider = e as UiSlider;
            var progress = e as UiProgressBar;
            var image = e as UiImage;
            //var panel = e as UiPanel;
            var container = e as UiContainer;
            var scrollView = e as UiScrollView;

            TextRow("Name", () => NameOf(e), s =>
            {
                if(!IsIdentifier(s))
                    return "Not a valid C# identifier.";

                e.Tag = s;
                return null;
            });

            if(parent != null && parent.Layout == UiLayout.None)
            {
                NumberRow("X", () => e.Position.X, v => e.Position.X = v, Grid);
                NumberRow("Y", () => e.Position.Y, v => e.Position.Y = v, Grid);
            }

            if(rx == Restrict.None)
                NumberRow("Width", () => e.Size.X, v => e.Size.X = v, Grid);
            else
                Row($"<c:gray>Width: {e.Size.X}");

            if(ry == Restrict.None)
                NumberRow("Height", () => e.Size.Y, v => e.Size.Y = v, Grid);
            else
                Row($"<c:gray>Height: {e.Size.Y}");

            ToggleRow("Fill parent layout axis", () => e.FillParentLayout, v => e.FillParentLayout = v, "fill");

            Row($"<c:gray>{e.GetType().Name.Substring(2)}");

            if(textInput != null)
            {
                TextRow("Text", () => textInput.Rich.Text, s =>
                {
                    var errors = new List<string>();
                    textInput.Rich.SetText(s, errors);
                    if(errors.Count > 0)
                        return string.Join("\n", errors);
                    return null;
                });
            }

            if(container != null && scrollView == null) // skip scrollview as it handles these automatically
            {
                ToggleRow("Resize with content", () => container.FitHeight, v => container.FitHeight = v, "fit");

                string[] names = MyEnum<UiLayout>.Values.Select(v => MyEnum<UiLayout>.GetName(v)).ToArray();
                CycleRow("Layout", names, () => (int)container.Layout, i => container.Layout = (UiLayout)i, null);
                NumberRow("Spacing", () => container.Spacing, v => container.Spacing = v, 2f);
                NumberRow("Padding", () => container.Padding, v => container.Padding = v, 2f);
                ToggleRow("Stretch content width\n<s:0.5>(vertical only)", () => container.StretchContentWidth, v => container.StretchContentWidth = v, null);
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
                ToggleRow("Checked", () => check.Checked, v => check.Checked = v, null);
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
                TextRow("Material", () => image.Material.String, s => { image.Material = MyStringId.GetOrCompute(s); return null; });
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

        void NumberRow(string title, Func<float> get, Action<float> set, float step)
        {
            UiContainer row = RowLeft(title);
            UiButton minus = Btn("-", b => set(get() - step), 24f);
            UiButton plus = Btn("+", b => set(get() + step), 24f);
            UiButton value = Btn(string.Empty, b => OpenPopup("Enter " + title.ToLowerInvariant(), get().ToString("0.##", CultureInfo.InvariantCulture), s =>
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
        }

        /// <summary><paramref name="set"/> returns an error message, or null when the value was accepted.</summary>
        void TextRow(string title, Func<string> get, PopupDel set)
        {
            UiContainer row = RowLeft(title);
            UiButton value = Btn(string.Empty, b => OpenPopup("Edit " + title.ToLowerInvariant(), get().Replace("\n", "\\n"), s => set(s.Replace("\\n", "\n"))));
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
            UiButton button = Btn(string.Empty, b =>
            {
                set((get() + 1) % labels.Length);
                rowsDirty = true;
            });
            infoPanel.Add(button);

            if(key != null)
                rowByKey[key] = button;

            refreshers.Add(() => button.Label.Text = title + ": " + labels[get()]);
        }

        // ------------------------------------------------------------------ text popup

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

            popupText.Text = RichText.Escape(popupBuffer.ToString()) + "<c:gray>_</>"
                + (popupError != null ? "\n<c:red>" + RichText.Escape(popupError) + "</>" : string.Empty);
        }

        // ------------------------------------------------------------------ export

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
            string name = NameOf(e);
            UiLabel text = TextOf(e);
            var label = e as UiLabel;
            var check = e as UiCheckBox;
            var slider = e as UiSlider;
            var progress = e as UiProgressBar;
            var image = e as UiImage;
            var container = e as UiContainer;
            bool plain = container != null && !(e is UiScrollView);

            string args = string.Empty;
            if(text != null && progress == null && !string.IsNullOrEmpty(text.Rich.Text)) args = CodeQuotes(text.Rich.Text);
            if(check != null && check.Checked) args += ", true";
            if(slider != null) args = CodeFloat(slider.Min) + ", " + CodeFloat(slider.Max) + ", " + CodeFloat(slider.Value);
            if(image != null) args = CodeQuotes(image.Material.String) + ", " + CodeFloat(image.Size.X) + ", " + CodeFloat(image.Size.Y);

            exportSB.Append("var ").Append(name).Append(" = new ").Append(e.GetType().Name).Append('(').Append(args).Append(");\n");
            if(!exportedNames.Add(name))
                exportSB.Append("// ^ DUPLICATE NAME, rename it in the editor\n");

            if(parent.Layout == UiLayout.None)
                CodeLine(name, $"{nameof(label.Position)} = new Vector2(" + CodeFloat(e.Position.X) + ", " + CodeFloat(e.Position.Y) + ")");

            if(image == null) // an image carries its size in the constructor
            {
                Restrict rx, ry;
                Restrictions(e, out rx, out ry);

                if(rx == Restrict.None && ry == Restrict.None) CodeLine(name, $"{nameof(label.Size)} = new Vector2(" + CodeFloat(e.Size.X) + ", " + CodeFloat(e.Size.Y) + ")");
                else if(rx == Restrict.None) CodeLine(name, $"{nameof(label.Size)}.X = " + CodeFloat(e.Size.X));
                else if(ry == Restrict.None) CodeLine(name, $"{nameof(label.Size)}.Y = " + CodeFloat(e.Size.Y));
            }

            if(e.FillParentLayout) CodeLine(name, $"{nameof(label.FillParentLayout)} = true");

            if(label != null)
            {
                if(label.Wrap) CodeLine(name, $"{nameof(label.Wrap)} = true");
                if(!label.AutoSize) CodeLine(name, $"{nameof(label.AutoSize)} = false");
                if(label.VerticalCenter) CodeLine(name, $"{nameof(label.VerticalCenter)} = true");
                if(label.Align != TextAlignment.LEFT) CodeLine(name, $"{nameof(label.Align)} = {nameof(TextAlignment)}.{label.Align}");
            }

            if(slider != null)
            {
                if(slider.Step > 0f)
                    CodeLine(name, $"{nameof(slider.Step)} = " + CodeFloat(slider.Step));

                if(slider.ShowValue)
                {
                    CodeLine(name, $"{nameof(slider.ShowValue)} = true");
                    CodeLine(name, $"{nameof(slider.ValueFormat)} = " + CodeQuotes(slider.ValueFormat));
                }
            }

            if(progress != null)
            {
                if(progress.Value != 0f)
                    CodeLine(name, $"{nameof(progress.Value)} = " + CodeFloat(progress.Value));

                if(text.Rich.Text.Length > 0)
                    CodeLine(name, $"{nameof(progress.Label)}.Rich.SetText({CodeQuotes(text.Rich.Text)})");
            }

            if(plain)
            {
                var panel = e as UiPanel;
                if(panel != null && !string.IsNullOrEmpty(panel.TitleLabel.Rich.Text))
                    CodeLine(name, $"{nameof(panel.TitleLabel)}.Rich.SetText({CodeQuotes(panel.TitleLabel.Rich.Text)})");

                if(panel != null || container.Layout != UiLayout.None)
                    CodeLine(name, $"{nameof(container.Layout)} = {nameof(UiLayout)}.{container.Layout}");

                if(container.Layout != UiLayout.None)
                {
                    CodeLine(name, $"{nameof(container.Spacing)} = " + CodeFloat(container.Spacing));
                    CodeLine(name, $"{nameof(container.Padding)} = " + CodeFloat(container.Padding));
                }

                if(container.FitHeight) CodeLine(name, $"{nameof(container.FitHeight)} = true");
                if(!container.StretchContentWidth) CodeLine(name, $"{nameof(container.StretchContentWidth)} = false");
            }

            exportSB.Append(parentVar).Append(".Add(").Append(name).Append(");\n\n");

            var scrollView = e as UiScrollView;
            if(scrollView != null)
            {
                //exportSB.Append("// TODO: add the rows with ").Append(name).Append(".Content.Add(...)\n\n");

                foreach(UiElementBase c in scrollView.Content.Children)
                {
                    ExportElement(c, name + ".Content", scrollView.Content);
                }
            }

            if(plain)
            {
                for(int i = 0; i < container.Children.Count; i++)
                    ExportElement(container.Children[i], name, container);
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
            OnManualClose?.Invoke();
            return true;
        }
    }
}
