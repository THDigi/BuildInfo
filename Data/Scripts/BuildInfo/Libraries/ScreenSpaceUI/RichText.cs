using System;
using System.Collections.Generic;
using System.Text;
using EmptyKeys.UserInterface.Generated;
using Sandbox.ModAPI;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRage.Utils;
using VRageMath;

namespace Digi.ScreenSpaceUI
{
    /// <summary>
    /// Rich text for the screen-space API: colours, fonts, sizes, underline, clickable links and inline sprites.
    /// <para><b>MARKUP</b></para>
    /// <list type="table">
    ///   <listheader>
    ///     <term>Tag</term>
    ///     <description>Effect</description>
    ///   </listheader>
    ///   <item>
    ///     <term><c>&lt;c:red&gt;</c> <c>&lt;c:FF8800&gt;</c> <c>&lt;c:#FF880080&gt;</c></term>
    ///     <description>Colour: name, RRGGBB / RRGGBBAA hex, or decimal R,G,B / R,G,B,A (e.g. <c>&lt;c:255,128,55&gt;</c>)</description>
    ///   </item>
    ///   <item>
    ///     <term><c>&lt;f:Blue&gt;</c></term>
    ///     <description>Font definition subtype id</description>
    ///   </item>
    ///   <item>
    ///     <term><c>&lt;s:1.5&gt;</c></term>
    ///     <description>Size multiplier of the default scale</description>
    ///   </item>
    ///   <item>
    ///     <term><c>&lt;u&gt;</c></term>
    ///     <description>Underline</description>
    ///   </item>
    ///   <item>
    ///     <term><c>&lt;link:id&gt;</c></term>
    ///     <description>Clickable run, reports "id"</description>
    ///   </item>
    ///   <item>
    ///     <term><c>&lt;/&gt;</c></term>
    ///     <description>Closes the most recently opened tag (so tags nest)</description>
    ///   </item>
    ///   <item>
    ///     <term><c>&lt;sprite:Material&gt;</c></term>
    ///     <description>Inline sprite, one line high</description>
    ///   </item>
    ///   <item>
    ///     <term><c>&lt;sprite:Material:2&gt;</c></term>
    ///     <description>2 lines wide and high</description>
    ///   </item>
    ///   <item>
    ///     <term><c>&lt;sprite:Material:3:1.5&gt;</c></term>
    ///     <description>3 lines wide, 1.5 high</description>
    ///   </item>
    ///   <item>
    ///     <term><c>&lt;&lt;</c></term>
    ///     <description>A literal <c>&lt;</c></description>
    ///   </item>
    /// </list>
    /// <para>
    /// Line breaks are plain <c>\n</c> (<c>\r</c> is ignored).
    /// Wrap dynamic text in <see cref="RichText.Escape"/> before inserting it into markup.
    /// </para>
    /// <para>
    /// <b>ERRORS:</b> <see cref="SetText"/> never throws; anything it could not honour is described in the list you pass
    /// ("Line 2, col 14: unknown tag: 'foo'"). The offending <c>&lt;...&gt;</c> is then shown as plain text.
    /// </para>
    /// <para>
    /// <b>UNITS:</b> <see cref="Layout"/> and <see cref="LayoutSize"/> are in layout units (1 unit = 1 px of a 1080p screen, scaled by <see cref="UiTheme.Scale"/>).
    /// <see cref="Draw"/> / <see cref="HitTestLink"/> take window pixels, because that is where the text really ends up.
    /// </para>
    /// <para>
    /// <b>ALLOCATIONS:</b> Text is never copied while parsing, laying out or measuring (runs and words are <c>StringSegments</c>
    /// of <see cref="Text"/>). A word's string is created once, the first time it is drawn, and kept until the <see cref="RichText"/> is dropped.
    /// Not thread safe (static scratch buffers).
    /// </para>
    /// </summary>
    public sealed class RichText
    {
        enum TagKind : byte
        {
            Color,
            Font,
            Scale,
            Underline,
            Link,
            Sprite,
        }

        enum ItemKind : byte
        {
            Word,
            Space,
            Sprite,
            NewLine,
        }

        // Big (~110 bytes): only ever lives in the runs array and is read field by field, never copied around.
        struct RichRun
        {
            public readonly StringSegment TextSegment;
            public readonly string Font;
            public readonly float Scale;
            public readonly Color Color;
            public readonly bool Underline;
            public readonly string Link;
            public readonly bool IsNewLine;
            public readonly MyStringId Sprite;
            public readonly float SpriteWidth;
            public readonly float SpriteHeight;

            public static readonly Color NoColor = new Color(0, 0, 0, 0);
            public static readonly MyStringId NoSprite = MyStringId.NullOrEmpty;

            public RichRun(ref Style style, StringSegment textSegment = default(StringSegment), bool isNewLine = false, MyStringId? sprite = null, float spriteWidth = 0f, float spriteHeight = 0f)
            {
                Font = style.Font;
                Scale = style.Scale;
                Color = style.Color;
                Underline = style.Underline;
                Link = style.Link;

                TextSegment = textSegment;
                IsNewLine = isNewLine;
                Sprite = sprite ?? NoSprite;
                SpriteWidth = spriteWidth;
                SpriteHeight = spriteHeight;
            }
        }

        // One word / whitespace block / sprite / line break. Created once per parse (Tokenize), only the
        // X/Y/W/H are rewritten by Layout. Word is a field (not readonly) so its string cache sticks.
        struct Item
        {
            public int Run;
            public ItemKind Kind;
            public StringSegment Word;
            public float X, Y, W, H; // X relative to the line start, Y relative to the line top
        }

        struct Line
        {
            public int First;
            public int Count;
            public float Width;
            public float Height;
            public float Y;
        }

        struct Style
        {
            public string Font;
            public float Scale;
            public Color Color;
            public bool Underline;
            public string Link;
        }

        struct OpenTag
        {
            public Style Previous;
            public StringSegment Tag;
        }

        struct FontData
        {
            public float LineHeight;
            public float SpaceWidth;

            public FontData(string font)
            {
                LineHeight = Measure(font, "Ay", 1f).Y;
                SpaceWidth = Measure(font, "a a", 1f).X - Measure(font, "aa", 1f).X;
            }
        }

        public const char OpenSymbol = '<';
        public const char CloseSymbol = '>';

        public const string OpenSymbolStr = "<";
        public const string OpenSymbolEscaped = "<<";

        const int MaxTagLength = 256; // longer than this between '<' and '>' is text, not a tag

        public static readonly RichText Empty = new RichText();

        // arrays instead of lists: List<T>[i] copies the struct, an array element is accessed in place
        RichRun[] runs = new RichRun[4];
        int runCount;
        Item[] items = new Item[4];
        int itemCount;
        Line[] lines = new Line[2];
        int lineCount;

        bool tokenized;

        /// <summary>
        /// Current text. Never null.
        /// Use <see cref="SetText(string, List{string})"/> to parse new markup.
        /// </summary>
        public string Text { get; private set; } = string.Empty;

        public bool HasLinks { get; private set; }

        public string DefaultFont { get; set; } = UiTheme.Font;
        public float DefaultScale { get; set; } = UiTheme.TextScale;
        public Color LinkColor { get; set; } = UiTheme.LinkText;
        public Color LinkHoverColor { get; set; } = UiTheme.LinkHover;
        /// <summary>Extra space between lines, in layout units.</summary>
        public float ExtraLineSpacing { get; set; }
        /// <summary>Size of the last layout, in layout units (see UiTheme.Scale).</summary>
        public Vector2 LayoutSize { get; private set; }

        bool laidOut;
        string layoutFont;
        float layoutScale = float.NaN;
        float layoutWidth = float.NaN;
        float layoutUiScale = -1f;

        void ResetState()
        {
            runCount = 0;
            Array.Clear(runs, 0, runs.Length);

            lineCount = 0;
            //Array.Clear(lines, 0, lines.Length); // only integers, no need

            ResetTokenize();

            LayoutSize = Vector2.Zero;
            laidOut = false;
            layoutFont = null;
            layoutScale = float.NaN;
            layoutWidth = float.NaN;
            layoutUiScale = -1f;

            HasLinks = false;
        }

        static SharedData Shared = new SharedData();
        class SharedData
        {
            public readonly int[] ColorParts = new int[4];
            public readonly Dictionary<StringSegment, TagKind> TagKinds = new Dictionary<StringSegment, TagKind>(StringSegmentIgnoreCaseComparer.DEFAULT);
            public readonly Dictionary<StringSegment, Color> NamedColors = new Dictionary<StringSegment, Color>(StringSegmentIgnoreCaseComparer.DEFAULT);
            public readonly Dictionary<StringSegment, string> FontNames = new Dictionary<StringSegment, string>(StringSegmentComparer.DEFAULT);
            public readonly Dictionary<string, FontData> FontCaches = new Dictionary<string, FontData>();

            public SharedData()
            {
                TagKinds.Add(new StringSegment("c"), TagKind.Color);
                TagKinds.Add(new StringSegment("color"), TagKind.Color);
                TagKinds.Add(new StringSegment("f"), TagKind.Font);
                TagKinds.Add(new StringSegment("font"), TagKind.Font);
                TagKinds.Add(new StringSegment("s"), TagKind.Scale);
                TagKinds.Add(new StringSegment("scale"), TagKind.Scale);
                TagKinds.Add(new StringSegment("u"), TagKind.Underline);
                TagKinds.Add(new StringSegment("link"), TagKind.Link);
                TagKinds.Add(new StringSegment("sprite"), TagKind.Sprite);
                TagKinds.Add(new StringSegment("img"), TagKind.Sprite);

                foreach(var kv in ColorExtras.Names)
                {
                    NamedColors.Add(new StringSegment(kv.Key), kv.Value);
                }
            }
        }

        public static void Dispose()
        {
            Shared = null;
        }

        public RichText(string initialText = null)
        {
            if(!string.IsNullOrEmpty(initialText))
                SetText(initialText);
        }

        /// <summary>Replaces <see cref="OpenSymbolStr"/> with <see cref="OpenSymbolEscaped"/>, allocates string.</summary>
        public static string Escape(string text)
        {
            return string.IsNullOrEmpty(text) ? string.Empty : text.Replace(OpenSymbolStr, OpenSymbolEscaped);
        }

        /// <summary>Replaces <see cref="OpenSymbolStr"/> with <see cref="OpenSymbolEscaped"/>.</summary>
        public static StringBuilder Escape(StringBuilder sb, int startIndex = 0, int count = 0)
        {
            if(sb.Length > 0)
            {
                if(count == 0)
                    count = sb.Length - startIndex;

                sb.Replace(OpenSymbolStr, OpenSymbolEscaped, startIndex, count);
            }
            return sb;
        }

        /// <summary>
        /// Parses markup. Problems never throw but are added to an errors list. Not thread safe.
        /// </summary>
        public bool SetText(string markup, List<string> errors = null)
        {
            if(UiCore.IsDevMode)
                errors = errors ?? new List<string>();

            try
            {
                if(markup == null)
                    markup = string.Empty;

                if(object.ReferenceEquals(Text, markup))
                    return false;

                Text = markup;

                ResetState();

                if(string.IsNullOrEmpty(markup))
                    return false;

                var rt = this;

                OpenTags.Clear();
                var style = new Style();
                style.Scale = 1f;

                TextPtr ptr = new TextPtr(markup);
                int runStart = 0; // where the visible text not yet turned into a run begins

                while(!ptr.IsOutOfBounds())
                {
                    char ch = ptr.Char;

                    if(ch == '\r') // ignore these characters
                    {
                        ptr++;
                        continue;
                    }

                    if(ch == '\n')
                    {
                        rt.Flush(markup, runStart, ptr.Index - runStart, ref style);
                        rt.AddRun(ref style, isNewLine: true);

                        ptr++;
                        runStart = ptr.Index;
                        continue;
                    }

                    if(ch == OpenSymbol)
                    {
                        TextPtr next = ptr + 1;

                        if(next.Char == OpenSymbol) // "<<" is a single literal '<'
                        {
                            rt.Flush(markup, runStart, next.Index - runStart, ref style); // includes the first '<'
                            ptr = next + 1;
                            runStart = ptr.Index;
                            continue;
                        }

                        TextPtr close = ptr.Find(CloseSymbol);
                        if(close.IsOutOfBounds() || close.Index - ptr.Index > MaxTagLength)
                        {
                            if(errors != null) MarkupError(errors, markup, ptr.Index, "'<' has no closing '>', shown as text (write '<<' for a literal '<')");
                        }
                        else if(rt.ApplyTag(markup, new StringSegment(markup, next.Index, close.Index - next.Index), runStart, ref style, errors))
                        {
                            ptr = close + 1;
                            runStart = ptr.Index;
                            continue;
                        }
                    }

                    ptr++; // visible character (or a '<' that was not a valid tag)
                }

                rt.Flush(markup, runStart, markup.Length - runStart, ref style);

                //if(errors != null)
                //{
                //    while(OpenTags.Count > 0)
                //    {
                //        StringSegment tag = OpenTags.Pop().Tag;
                //        ParseError(errors, markup, tag.Start - 1, "tag is never closed (add </> after the styled text)", tag);
                //    }
                //}
                //else
                OpenTags.Clear();

                return true;
            }
            finally
            {
                if(UiCore.IsDevMode && errors.Count > 0)
                {
                    UiCore.Error($"RichText parse errors:\n - {string.Join("\n - ", errors)}");
                }
            }
        }

        static void MarkupError(List<string> errors, string markup, int index, string message, StringSegment detail = default(StringSegment))
        {
            int line = new TextPtr(markup, index).FindLineNo();
            int column = index - (index > 0 ? markup.LastIndexOf('\n', index - 1) : -1);
            errors.Add($"Line {line}, col {column}: {message}{(detail.Length > 0 ? $": '{detail}'" : string.Empty)}");
        }

        void AddRun(ref Style style, StringSegment text = default(StringSegment), bool isNewLine = false, MyStringId? sprite = null, float spriteWidth = 0f, float spriteHeight = 0f)
        {
            if(runCount >= runs.Length)
                Array.Resize(ref runs, runs.Length * 2);

            runs[runCount++] = new RichRun(ref style, text, isNewLine, sprite, spriteWidth, spriteHeight);
        }

        /// <summary>Turns the pending visible text into a run (a view of the markup, no copy).</summary>
        void Flush(string markup, int start, int length, ref Style style)
        {
            if(length > 0)
                AddRun(ref style, new StringSegment(markup, start, length));
        }

        /// <summary>Trims spaces and tabs from both ends of a segment (still the same string, no copy).</summary>
        static StringSegment Trim(StringSegment s)
        {
            if(s.Length == 0)
                return s;

            int end = s.Start + s.Length;
            int start = new TextPtr(s.Text, s.Start).TrimStart().Index;
            if(start >= end)
                return new StringSegment(s.Text, end, 0);

            end = new TextPtr(s.Text, end).TrimEnd().Index;
            return new StringSegment(s.Text, start, end - start);
        }

        /// <summary>
        /// Splits at the first <paramref name="separator"/>: returns the trimmed left part and puts the trimmed
        /// right part in <paramref name="rest"/>, which is an empty (IsEmpty) segment when there was no separator.
        /// </summary>
        static StringSegment SplitFirst(StringSegment s, char separator, out StringSegment rest)
        {
            int index = s.IndexOf(separator);
            if(index < 0)
            {
                rest = default(StringSegment);
                return Trim(s);
            }

            rest = Trim(new StringSegment(s.Text, s.Start + index + 1, s.Length - index - 1));
            return Trim(new StringSegment(s.Text, s.Start, index));
        }

        static readonly Stack<OpenTag> OpenTags = new Stack<OpenTag>();

        bool ApplyTag(string markup, StringSegment tag, int pendingStart, ref Style style, List<string> errors)
        {
            int tagIndex = tag.Start - 1; // position of the '<'
            StringSegment arg;
            StringSegment name = SplitFirst(tag, ':', out arg);

            if(name.Length == 0)
            {
                if(errors != null) MarkupError(errors, markup, tagIndex, "empty tag, shown as text");
                return false;
            }

            if(name[0] == '/')
            {
                bool closeAll = name.Length > 1 && name[1] == '*';

                if(errors != null && !closeAll && (name.Length > 1 || arg.Length > 0))
                    MarkupError(errors, markup, tagIndex, "closing tag has unexpected stuff inside it");

                if(OpenTags.Count > 0)
                {
                    Flush(markup, pendingStart, tagIndex - pendingStart, ref style);

                    if(closeAll)
                    {
                        while(OpenTags.Count > 0)
                            style = OpenTags.Pop().Previous;
                    }
                    else
                        style = OpenTags.Pop().Previous;
                }
                //else
                //    if(errors != null) ParseError(errors, markup, tagIndex, "closing tag has nothing to close");

                return true;
            }

            TagKind kind;
            if(!Shared.TagKinds.TryGetValue(name, out kind))
            {
                if(errors != null) MarkupError(errors, markup, tagIndex, "unknown tag, shown as text", name);
                return false;
            }

            Style next = style;

            switch(kind)
            {
                case TagKind.Color:
                {
                    Color color;
                    if(!TryParseColor(arg, out color))
                    {
                        if(errors != null) MarkupError(errors, markup, tagIndex, "invalid color, use a name, RRGGBB, RRGGBBAA or R,G,B[,A]", arg);
                        return false;
                    }

                    next.Color = color;
                    break;
                }

                case TagKind.Font:
                {
                    if(arg.Length == 0)
                    {
                        if(errors != null) MarkupError(errors, markup, tagIndex, "font tag needs a font name, e.g. <f:Blue>");
                        return false;
                    }

                    string font;
                    if(!Shared.FontNames.TryGetValue(arg, out font))
                    {
                        font = arg.ToString();
                        Shared.FontNames[new StringSegment(font)] = font; // key must not point into the markup string or it would keep it in memory
                    }
                    next.Font = font;
                    break;
                }

                case TagKind.Scale:
                {
                    float scale;
                    if(!TryParseFloat(arg, out scale) || scale <= 0f)
                    {
                        if(errors != null) MarkupError(errors, markup, tagIndex, "scale needs a number above 0, e.g. <s:1.5>", arg);
                        return false;
                    }

                    next.Scale = scale;
                    break;
                }

                case TagKind.Underline:
                {
                    next.Underline = true;
                    break;
                }

                case TagKind.Link:
                {
                    if(arg.Length == 0)
                    {
                        if(errors != null) MarkupError(errors, markup, tagIndex, "link tag needs an id, e.g. <link:docs>");
                        return false;
                    }

                    next.Link = arg.ToString(); // the one unavoidable string: it is handed to the click event
                    HasLinks = true;
                    break;
                }

                case TagKind.Sprite: // not a style, it is a run of its own
                {
                    StringSegment sizes;
                    StringSegment material = SplitFirst(arg, ':', out sizes);
                    if(material.Length == 0)
                    {
                        if(errors != null) MarkupError(errors, markup, tagIndex, "sprite tag needs a material id, e.g. <sprite:Square:2>");
                        return false;
                    }

                    float width = 1f, height = 1f;

                    if(!sizes.IsEmpty)
                    {
                        StringSegment heightText;
                        StringSegment widthText = SplitFirst(sizes, ':', out heightText);

                        if(!TryParseFloat(widthText, out width) || width <= 0f)
                        {
                            if(errors != null) MarkupError(errors, markup, tagIndex, "sprite width needs a number above 0", widthText);
                            return false;
                        }

                        height = width;

                        if(!heightText.IsEmpty && (!TryParseFloat(heightText, out height) || height <= 0f))
                        {
                            if(errors != null) MarkupError(errors, markup, tagIndex, "sprite height needs a number above 0", heightText);
                            return false;
                        }
                    }

                    Flush(markup, pendingStart, tagIndex - pendingStart, ref style);
                    AddRun(ref style, sprite: MyStringId.GetOrCompute(material.ToString()), spriteWidth: width, spriteHeight: height);
                    return true;
                }
            }

            Flush(markup, pendingStart, tagIndex - pendingStart, ref style);
            OpenTags.Push(new OpenTag() { Previous = style, Tag = tag });
            style = next;

            return true;
        }

        /// <summary>Parses a colour name, hex (RRGGBB / RRGGBBAA, optional #) or decimal R,G,B[,A] with 0-255 parts.</summary>
        public static bool TryParseColor(string s, out Color color)
        {
            if(string.IsNullOrEmpty(s))
            {
                color = Color.White;
                return false;
            }

            return TryParseColor(new StringSegment(s), out color);
        }

        public static bool TryParseColor(StringSegment s, out Color color)
        {
            color = Color.White;
            s = Trim(s);
            if(s.Length == 0)
                return false;

            Color named;
            if(Shared.NamedColors.TryGetValue(s, out named))
            {
                color = named;
                return true;
            }

            int[] parts = Shared.ColorParts;

            if(s.IndexOf(',') >= 0) // R,G,B or R,G,B,A
            {
                int count = 0;
                StringSegment rest = s;
                while(!rest.IsEmpty)
                {
                    float value;
                    if(count == parts.Length || !TryParseFloat(SplitFirst(rest, ',', out rest), out value) || value < 0f || value > 255f || value != Math.Floor(value))
                        return false;

                    parts[count++] = (int)value;
                }

                if(count < 3)
                    return false;

                color = new Color(parts[0], parts[1], parts[2], count == 4 ? parts[3] : 255);
                return true;
            }

            // what's left is to assume hex

            if(s[0] == '#')
                s = new StringSegment(s.Text, s.Start + 1, s.Length - 1);

            if(s.Length != 6 && s.Length != 8)
                return false;

            for(int k = 0; k < s.Length / 2; k++)
            {
                int hi = HexVal(s[k * 2]);
                int lo = HexVal(s[k * 2 + 1]);
                if(hi < 0 || lo < 0)
                    return false;

                parts[k] = hi * 16 + lo;
            }

            color = new Color(parts[0], parts[1], parts[2], s.Length == 8 ? parts[3] : 255);
            return true;
        }

        static int HexVal(char c)
        {
            if(c >= '0' && c <= '9') return c - '0';
            if(c >= 'a' && c <= 'f') return c - 'a' + 10;
            if(c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        /// <summary>Plain decimal like "-1.5" or ".5", culture independent, no allocation (float.TryParse needs a string).</summary>
        static bool TryParseFloat(StringSegment s, out float value)
        {
            value = 0f;
            int i = 0;
            bool negative = false;

            if(s[0] == '-' || s[0] == '+')
            {
                negative = s[0] == '-';
                i++;
            }

            double result = 0;
            int digits = 0;

            for(; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++, digits++)
                result = result * 10 + (s[i] - '0');

            if(i < s.Length && s[i] == '.')
            {
                double place = 0.1;
                for(i++; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++, digits++, place *= 0.1)
                    result += (s[i] - '0') * place;
            }

            if(digits == 0 || i != s.Length)
                return false;

            value = (float)(negative ? -result : result);
            return true;
        }

        static readonly StringBuilder TmpSB = new StringBuilder();

        /// <summary>
        /// It's <see cref="MyScreenSpaceText.MeasurePixels"/> but with string input.
        /// Not thread safe.
        /// </summary>
        public static Vector2 Measure(string font, string text, float scale)
        {
            TmpSB.Clear().Append(text);
            return MyScreenSpaceText.MeasurePixels(font, TmpSB, scale);
        }

        /// <summary>
        /// Same as <see cref="Measure(string, string, float)"/> but for a segment of a string, without allocating it.
        /// Not thread safe.
        /// </summary>
        public static Vector2 Measure(string font, StringSegment text, float scale)
        {
            TmpSB.Clear().Append(text.Text, text.Start, text.Length);
            return MyScreenSpaceText.MeasurePixels(font, TmpSB, scale);
        }

        void ResetTokenize()
        {
            tokenized = false;
            itemCount = 0;
            Array.Clear(items, 0, items.Length);
        }

        /// <summary>Splits every run into words / whitespace / sprites / line breaks, once per parse.</summary>
        void Tokenize()
        {
            tokenized = true;
            itemCount = 0;

            for(int r = 0; r < runCount; r++)
            {
                if(runs[r].IsNewLine || runs[r].Sprite != RichRun.NoSprite)
                {
                    if(itemCount >= items.Length)
                        Array.Resize(ref items, items.Length * 2);

                    items[itemCount++] = new Item()
                    {
                        Run = r,
                        Kind = runs[r].IsNewLine ? ItemKind.NewLine : ItemKind.Sprite,
                        Word = default(StringSegment)
                    };
                    continue;
                }

                string text = runs[r].TextSegment.Text;
                int i = runs[r].TextSegment.Start;
                int end = i + runs[r].TextSegment.Length;

                while(i < end)
                {
                    bool space = text[i] == ' ' || text[i] == '\t';
                    int j = i + 1;

                    while(j < end && (text[j] == ' ' || text[j] == '\t') == space)
                        j++;

                    if(itemCount >= items.Length)
                        Array.Resize(ref items, items.Length * 2);

                    items[itemCount++] = new Item()
                    {
                        Run = r,
                        Kind = space ? ItemKind.Space : ItemKind.Word,
                        Word = new StringSegment(text, i, j - i)
                    };

                    i = j;
                }
            }
        }

        // temporary data, gets overwritten when processing so it does not need resetting
        float cursorX, cursorY, lineHeight, pendingSpace;
        int lineFirst;

        /// <summary>
        /// Lays the text out for a width in layout units (float.PositiveInfinity = no wrapping) and returns its
        /// size in layout units. Cheap when nothing changed; redoes itself if the font, scale, width or the
        /// UI scale (resolution / UI Scale setting) changed.
        /// </summary>
        public Vector2 Layout(float maxWidth)
        {
            float themeScale = UiTheme.Scale;
            if(laidOut
            && themeScale == layoutUiScale
            && DefaultScale == layoutScale
            && DefaultFont == layoutFont
            && (maxWidth == layoutWidth || Math.Abs(maxWidth - layoutWidth) < 0.5f))
                return LayoutSize;

            laidOut = true;
            layoutFont = DefaultFont;
            layoutScale = DefaultScale;
            layoutWidth = maxWidth;
            layoutUiScale = themeScale;

            if(!tokenized)
                Tokenize();

            lineCount = 0;
            Array.Clear(lines, 0, lines.Length);

            cursorX = 0f;
            cursorY = 0f;
            lineHeight = 0f;
            pendingSpace = 0f;
            lineFirst = 0;

            // per-run values, recomputed only when the run changes
            int run = -1;
            string font = null;
            FontData fontData;
            float scale = 0f;
            float fontHeight = 0f;
            float spaceWidth = -1f;

            for(int i = 0; i < itemCount; i++)
            {
                if(items[i].Run != run)
                {
                    run = items[i].Run;
                    font = runs[run].Font ?? DefaultFont;
                    //if(!MyScreenSpaceText.IsFontAvailable(font))
                    //    font = MyFontEnum.Debug;

                    if(!Shared.FontCaches.TryGetValue(font, out fontData))
                        Shared.FontCaches[font] = (fontData = new FontData(font));

                    scale = DefaultScale * runs[run].Scale;
                    fontHeight = (fontData.LineHeight * scale) / themeScale;
                    spaceWidth = (fontData.SpaceWidth * scale) / themeScale;
                    if(spaceWidth < 0.5f)
                        spaceWidth = scale * 6f;
                }

                var kind = items[i].Kind;

                switch(kind)
                {
                    case ItemKind.NewLine:
                        FinishLine(fontHeight, i + 1);
                        break;

                    case ItemKind.Space:
                        pendingSpace += spaceWidth * items[i].Word.Length;
                        break;

                    case ItemKind.Sprite:
                    default:
                    {
                        float w, h;
                        if(kind == ItemKind.Sprite)
                        {
                            w = runs[run].SpriteWidth * fontHeight;
                            h = runs[run].SpriteHeight * fontHeight;
                        }
                        else
                        {
                            w = Measure(font, items[i].Word, scale).X / themeScale;
                            h = fontHeight;
                        }

                        float gap = cursorX > 0f ? pendingSpace : 0f;
                        if(cursorX > 0f && cursorX + gap + w > maxWidth)
                        {
                            FinishLine(h, i);
                            gap = 0f;
                        }
                        cursorX += gap;
                        pendingSpace = 0f;

                        items[i].X = cursorX;
                        items[i].W = w;
                        items[i].H = h;
                        cursorX += w;

                        if(h > lineHeight)
                            lineHeight = h;
                        break;
                    }
                }
            }

            if(lineHeight > 0f)
                FinishLine(0f, itemCount);

            float widest = 0f;
            for(int l = 0; l < lineCount; l++)
            {
                if(lines[l].Width > widest)
                    widest = lines[l].Width;
            }

            LayoutSize = new Vector2(widest, cursorY > 0f ? cursorY - ExtraLineSpacing : 0f);
            return LayoutSize;
        }

        /// <summary>Closes the line made of items [lineFirst, next); the next line starts at <paramref name="next"/>.</summary>
        void FinishLine(float minHeight, int next)
        {
            float h = lineHeight > 0f ? lineHeight : minHeight;

            for(int k = lineFirst; k < next; k++)
            {
                if(items[k].Kind == ItemKind.Word)
                    items[k].Y = h - items[k].H; // text sits on the line bottom
                else if(items[k].Kind == ItemKind.Sprite)
                    items[k].Y = (h - items[k].H) * 0.5f;
            }

            if(lineCount >= lines.Length)
                Array.Resize(ref lines, lines.Length * 2);

            lines[lineCount].First = lineFirst;
            lines[lineCount].Count = next - lineFirst;
            lines[lineCount].Width = cursorX;
            lines[lineCount].Height = h;
            lines[lineCount].Y = cursorY;
            lineCount++;

            cursorY += h + ExtraLineSpacing;
            cursorX = 0f;
            lineHeight = 0f;
            pendingSpace = 0f;
            lineFirst = next;
        }

        // ------------------------------------------------------------------ drawing / hit testing

        static float LineOffset(float freeSpace, TextAlignment align)
        {
            if(align == TextAlignment.LEFT || freeSpace <= 0f || float.IsInfinity(freeSpace))
                return 0f;

            return align == TextAlignment.CENTER ? freeSpace * 0.5f : freeSpace;
        }

        /// <summary>Draws a laid-out text (call Layout first).</summary>
        /// <param name="origin">Top-left in window pixels.</param>
        /// <param name="areaWidth">Width in window pixels used for CENTER / RIGHT alignment.</param>
        /// <param name="hoveredLink">Link id to draw highlighted, or null.</param>
        public void Draw(Vector2 origin, float areaWidth, TextAlignment align, Color color, MyScreenSpaceLayer layer, string hoveredLink)
        {
            if(!laidOut)
                return;

            float ui = UiTheme.Scale;

            for(int l = 0; l < lineCount; l++)
            {
                float offset = LineOffset(areaWidth - lines[l].Width * ui, align);
                float lineY = lines[l].Y;
                int end = lines[l].First + lines[l].Count;

                for(int k = lines[l].First; k < end; k++)
                {
                    ItemKind kind = items[k].Kind;
                    if(kind != ItemKind.Word && kind != ItemKind.Sprite)
                        continue;

                    int run = items[k].Run;
                    string link = runs[run].Link;
                    Color runColor = runs[run].Color;
                    float x = (float)Math.Round(origin.X + offset + items[k].X * ui);
                    float y = (float)Math.Round(origin.Y + (lineY + items[k].Y) * ui);

                    bool hasColor = runColor != RichRun.NoColor;

                    Color c = color;
                    if(hasColor)
                        c = runColor;
                    else if(link != null)
                        c = (link == hoveredLink) ? LinkHoverColor : LinkColor;

                    if(kind == ItemKind.Sprite)
                    {
                        var dest = new Rectangle((int)x, (int)y, (int)Math.Round(items[k].W * ui), (int)Math.Round(items[k].H * ui));
                        MyScreenSpaceSprite.DrawPixels(runs[run].Sprite, dest, null, hasColor ? c : new Color(255, 255, 255, color.A), 0f, layer);
                    }
                    else
                    {
                        // Word.ToString() allocates the first time only: it is called on the array element itself, so the cache stays
                        MyScreenSpaceText.DrawPixels(runs[run].Font ?? DefaultFont, items[k].Word.ToString(), new Vector2(x, y), DefaultScale * runs[run].Scale, c,
                            MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP, float.PositiveInfinity, layer);

                        if(runs[run].Underline || (link != null && link == hoveredLink))
                        {
                            UiDraw.Fill(new Rectangle((int)x, (int)(y + items[k].H * ui) - UiTheme.BorderPx, (int)Math.Ceiling(items[k].W * ui), UiTheme.BorderPx), c, layer);
                        }
                    }
                }
            }
        }

        /// <summary>Returns the link id under a window-pixel position, or null.</summary>
        public string HitTestLink(Vector2 origin, float areaWidth, TextAlignment align, Vector2 point)
        {
            if(!HasLinks || !laidOut)
                return null;

            float ui = UiTheme.Scale;

            for(int l = 0; l < lineCount; l++)
            {
                float offset = LineOffset(areaWidth - lines[l].Width * ui, align);
                int end = lines[l].First + lines[l].Count;

                for(int k = lines[l].First; k < end; k++)
                {
                    string link = runs[items[k].Run].Link;
                    if(link == null || (items[k].Kind != ItemKind.Word && items[k].Kind != ItemKind.Sprite))
                        continue;

                    float x = origin.X + offset + items[k].X * ui;
                    float y = origin.Y + (lines[l].Y + items[k].Y) * ui;

                    if(point.X >= x && point.X < x + items[k].W * ui && point.Y >= y && point.Y < y + items[k].H * ui)
                        return link;
                }
            }
            return null;
        }
    }

    public static class StringBuilderExtensions
    {
        public static StringBuilder EscapeRich(this StringBuilder sb, int startIndex = 0, int count = 0)
        {
            if(sb.Length > 0)
            {
                if(count == 0)
                    count = sb.Length - startIndex;

                sb.Replace(RichText.OpenSymbolStr, RichText.OpenSymbolEscaped, startIndex, count);
            }
            return sb;
        }

        public static StringBuilder AppendEscapedRich(this StringBuilder sb, string text)
        {
            if(!string.IsNullOrEmpty(text))
            {
                int start = sb.Length;
                sb.Append(text);
                sb.Replace(RichText.OpenSymbolStr, RichText.OpenSymbolEscaped, start, text.Length);
            }
            return sb;
        }

        public static StringBuilder AppendEscapedRich(this StringBuilder sb, StringBuilder text)
        {
            if(text != null && text.Length > 0)
            {
                int start = sb.Length;
                sb.AppendStringBuilder(text);
                sb.Replace(RichText.OpenSymbolStr, RichText.OpenSymbolEscaped, start, text.Length);
            }
            return sb;
        }
    }
}
