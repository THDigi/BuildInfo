using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRage.Utils;
using VRageMath;

namespace Digi.ScreenSpaceUI
{
    /// <summary>
    /// Rich text for the screen-space API with markup:
    /// &lt;c:r,g,b,a> or &lt;c:red> for coloring, &lt;s:0.5> for scale, &lt;f:monospace> for font change, 
    /// &lt;u> for underline, &lt;link:tag> for clickable link, &lt;img:textureid> for sprites.
    /// Then &lt;/> to close last tag or &lt;*> to close all (neither are required).
    /// </summary>
    /// <remarks>
    /// Not thread safe!
    /// </remarks>
    public sealed class RichText
    {
        /// <summary>Shortest tags for builder</summary>
        public struct Tag
        {
            public const char Color = 'c';
            public const char Font = 'f';
            public const char Scale = 's';
            public const char Underline = 'u';
            public const char Link = 'l';
            public const char Image = 'i';

            public const string CloseAll = "reset";
            public const char CloseLast = '/';
        }

        enum TagKind : byte
        {
            Color,
            Font,
            Scale,
            Underline,
            Link,
            Image,
        }

        enum ItemKind : byte
        {
            Word,
            Space,
            Sprite,
            NewLine,
        }

        [Flags]
        enum StyleFlags : byte
        {
            None = 0,
            NewLine = (1 << 0),
            HasColor = (1 << 1),
            HasSprite = (1 << 2),
            Underline = (1 << 3),
        }

        // Big (~110 bytes): only ever lives in the runs array and is read field by field, never copied around.
        struct RichRun
        {
            public readonly StringSegment TextSegment;
            public readonly MyStringId Font;
            public readonly float Scale;
            public readonly Color Color;
            public readonly MyStringId Link;
            public readonly StyleFlags Flags;
            public readonly MyStringId Sprite;
            public readonly float SpriteWidth;
            public readonly float SpriteHeight;

            public RichRun(ref Style style, StringSegment textSegment = default(StringSegment), bool isNewLine = false, MyStringId sprite = default(MyStringId), float spriteWidth = 0f, float spriteHeight = 0f)
            {
                Font = style.Font;
                Scale = style.Scale;
                Color = style.Color;
                Link = style.Link;
                Flags = style.Flags;

                if(isNewLine)
                    Flags |= StyleFlags.NewLine;

                TextSegment = textSegment;

                Sprite = sprite;
                if(sprite != MyStringId.NullOrEmpty)
                    Flags |= StyleFlags.HasSprite;

                SpriteWidth = spriteWidth;
                SpriteHeight = spriteHeight;
            }
        }

        /// <summary>One word / whitespace block / sprite / line break. Created once per parse (<see cref="Tokenize"/>), only the X/Y/W/H are rewritten by Layout. Word is a field (not readonly) so its string cache sticks.</summary>
        struct Item
        {
            public int RunIndex;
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
            public MyStringId Font;
            public float Scale;
            public Color Color;
            public StyleFlags Flags;
            public MyStringId Link;
        }

        struct OpenTag
        {
            public Style Previous;
            public StringSegment Tag;
        }

        struct FontData
        {
            public readonly float LineHeight;
            public readonly float SpaceWidth;
            public readonly string Font;

            public FontData(MyStringId fontId)
            {
                Font = fontId.String;

                if(!MyScreenSpaceText.IsFontAvailable(Font))
                {
                    UiCore.Error($"Unknown font: {Font}");
                    Font = MyFontEnum.White;
                }

                // resolution-sensitive, must be cleared when resolution changes
                LineHeight = Measure(Font, "Ay", 1f).Y;
                SpaceWidth = Measure(Font, "a a", 1f).X - Measure(Font, "aa", 1f).X;
            }
        }

        public const char OpenSymbol = '<';
        public const char CloseSymbol = '>';
        public const char ValueSymbol = '=';
        public const char ArgSymbol = ',';

        public const string OpenSymbolStr = "<";
        public const string OpenSymbolEscaped = "<<";

        const int MaxTagLength = 256; // longer than this between '<' and '>' is text, not a tag

        public static readonly RichText Empty = new RichText();

        #region Customizables
        /// <summary>
        /// Current text. Never null.
        /// Use <see cref="SetText(string, List{string})"/> to parse new markup.
        /// </summary>
        public string Text { get; private set; } = string.Empty;

        /// <summary>Color of unaltered text. Do not include transition alpha.</summary>
        public Color DefaultColor { get; set; } = UiTheme.Text;
        public string DefaultFont { get; set; } = UiTheme.Font;
        public float DefaultScale { get; set; } = UiTheme.TextScale;

        public Color LinkColor { get; set; } = UiTheme.LinkText;
        public Color LinkHoverColor { get; set; } = UiTheme.LinkHover;

        /// <summary>Extra space between lines, in layout units.</summary>
        public float ExtraLineSpacing { get; set; }
        #endregion

        public bool HasLinks { get; private set; }

        /// <summary>Only works if assigned before the first use of <see cref="Builder"/>.</summary>
        public int BuilderCapacity = 256;

        /// <summary>Text builder, automatically cleaned upon retrieve. Allocates a builder the first time this is used.</summary>
        public RichTextBuilder Builder => _builder?.Start() ?? (_builder = new RichTextBuilder(this, BuilderCapacity));
        RichTextBuilder _builder;

        // arrays instead of lists: List<T>[i] copies the struct, an array element is accessed in place
        RichRun[] Runs = new RichRun[4];
        int RunCount;
        Item[] Items = new Item[4];
        int ItemCount;
        Line[] Lines = new Line[2];
        int LineCount;

        bool Tokenized;
        bool HasSplits; // Items currently contains word fragments

        bool LaidOut;
        string LayoutFont;
        float LayoutScale = float.NaN;
        float LayoutWidth = float.NaN;
        float LayoutUiScale = -1f;
        bool LayoutSplitWords;
        /// <summary>Size of the last layout, in layout units (see UiTheme.Scale).</summary>
        public Vector2 LayoutSize { get; private set; }

        void ResetState()
        {
            RunCount = 0;
            Array.Clear(Runs, 0, Runs.Length);

            LineCount = 0;
            //Array.Clear(lines, 0, lines.Length); // only integers, no need

            ResetTokenize();

            LayoutSize = Vector2.Zero;
            LaidOut = false;
            LayoutFont = null;
            LayoutScale = float.NaN;
            LayoutWidth = float.NaN;
            LayoutUiScale = -1f;

            HasLinks = false;
        }

        static SharedData Shared = new SharedData();
        class SharedData
        {
            public readonly int[] ColorParts = new int[4];
            public readonly Dictionary<StringSegment, TagKind> TagKinds = new Dictionary<StringSegment, TagKind>(StringSegmentIgnoreCaseComparer.DEFAULT);
            public readonly Dictionary<StringSegment, Color> NamedColors = new Dictionary<StringSegment, Color>(StringSegmentIgnoreCaseComparer.DEFAULT);
            public readonly Dictionary<StringSegment, MyStringId> FontNames = new Dictionary<StringSegment, MyStringId>(StringSegmentComparer.DEFAULT);
            public readonly Dictionary<MyStringId, FontData> FontCaches = new Dictionary<MyStringId, FontData>(MyStringId.Comparer);

            public SharedData()
            {
                //TagKinds.Add(new StringSegment("c"), TagKind.Color);
                //TagKinds.Add(new StringSegment("color"), TagKind.Color);
                //TagKinds.Add(new StringSegment("f"), TagKind.Font);
                //TagKinds.Add(new StringSegment("font"), TagKind.Font);
                //TagKinds.Add(new StringSegment("s"), TagKind.Scale);
                //TagKinds.Add(new StringSegment("scale"), TagKind.Scale);
                //TagKinds.Add(new StringSegment("u"), TagKind.Underline);
                //TagKinds.Add(new StringSegment("link"), TagKind.Link);
                //TagKinds.Add(new StringSegment("sprite"), TagKind.Sprite);
                //TagKinds.Add(new StringSegment("img"), TagKind.Sprite);

                TagKinds.Add(new StringSegment("color"), TagKind.Color);
                TagKinds.Add(new StringSegment(Tag.Color.ToString()), TagKind.Color);

                TagKinds.Add(new StringSegment("font"), TagKind.Font);
                TagKinds.Add(new StringSegment(Tag.Font.ToString()), TagKind.Font);

                TagKinds.Add(new StringSegment("scale"), TagKind.Scale);
                TagKinds.Add(new StringSegment(Tag.Scale.ToString()), TagKind.Scale);

                //TagKinds.Add(new StringSegment("underline"), TagKind.Underline);
                TagKinds.Add(new StringSegment(Tag.Underline.ToString()), TagKind.Underline);

                TagKinds.Add(new StringSegment("link"), TagKind.Link);
                TagKinds.Add(new StringSegment(Tag.Link.ToString()), TagKind.Link);

                TagKinds.Add(new StringSegment("img"), TagKind.Image);
                TagKinds.Add(new StringSegment(Tag.Image.ToString()), TagKind.Image);

                foreach(var kv in ColorExtras.Names)
                {
                    NamedColors.Add(new StringSegment(kv.Key), kv.Value);
                }
            }
        }

        public static void OptionsExited()
        {
            // because this data is sensitive to resolution
            Shared.FontCaches.Clear();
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
            try
            {
                if(UiCore.IsDevMode)
                    errors = errors ?? new List<string>();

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
                            if(errors != null) MarkupError(errors, markup, ptr.Index, $"'{OpenSymbol}' has no closing '{CloseSymbol}', shown as text (write '{OpenSymbolEscaped}' for a literal '{OpenSymbol}')");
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
                if(UiCore.IsDevMode && errors != null && errors.Count > 0)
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

        void AddRun(ref Style style, StringSegment text = default(StringSegment), bool isNewLine = false, MyStringId sprite = default(MyStringId), float spriteWidth = 0f, float spriteHeight = 0f)
        {
            if(RunCount >= Runs.Length)
                Array.Resize(ref Runs, Runs.Length * 2);

            Runs[RunCount++] = new RichRun(ref style, text, isNewLine, sprite, spriteWidth, spriteHeight);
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
            StringSegment name = SplitFirst(tag, ValueSymbol, out arg);

            if(name.Length == 0)
            {
                if(errors != null) MarkupError(errors, markup, tagIndex, "empty tag, shown as text");
                return false;
            }

            if(name.EqualsIgnoreCase(Tag.CloseAll))
            {
                Flush(markup, pendingStart, tagIndex - pendingStart, ref style);
                while(OpenTags.Count > 0)
                    style = OpenTags.Pop().Previous;
                return true;
            }

            // close last only
            if(name[0] == Tag.CloseLast)
            {
                bool closeAll = false; // name.Length > 1 && name[1] == '*';

                if(!closeAll && name.Length > 1)
                {
                    if(errors != null) MarkupError(errors, markup, tagIndex, "closing tag has unexpected text inside it");
                    return false;
                }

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

                    return true;
                }
                else
                {
                    //if(errors != null) MarkupError(errors, markup, tagIndex, "closing tag has nothing to close");
                    //return false;

                    // skip rendering this and continue
                    Flush(markup, pendingStart, tagIndex - pendingStart, ref style);
                    return true;
                }
            }

            TagKind kind;
            if(!Shared.TagKinds.TryGetValue(name, out kind))
            {
                if(errors != null) MarkupError(errors, markup, tagIndex, "unknown tag, shown as text", name);
                return false;
            }

            Style next = style; // copy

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
                    next.Flags |= StyleFlags.HasColor;
                    break;
                }

                case TagKind.Font:
                {
                    if(arg.Length == 0)
                    {
                        if(errors != null) MarkupError(errors, markup, tagIndex, "font tag needs a font name, e.g. <f:Blue>");
                        return false;
                    }

                    MyStringId font;
                    if(!Shared.FontNames.TryGetValue(arg, out font))
                    {
                        string fontStr = arg.ToString();
                        font = MyStringId.GetOrCompute(fontStr);
                        Shared.FontNames[new StringSegment(fontStr)] = font; // key must not point into the markup string or it would keep it in memory
                    }
                    next.Font = font;
                    break;
                }

                case TagKind.Scale:
                {
                    float scale;
                    if(!TryParseFloat(arg, out scale) || scale <= 0f)
                    {
                        if(errors != null) MarkupError(errors, markup, tagIndex, "scale needs a number above 0, e.g. <s=1.5>", arg);
                        return false;
                    }

                    next.Scale = scale;
                    break;
                }

                case TagKind.Underline:
                {
                    next.Flags |= StyleFlags.Underline;
                    if(errors != null && arg.Length > 0) MarkupError(errors, markup, tagIndex, "underline supports no arguments, yet it received some", arg);
                    break;
                }

                case TagKind.Link:
                {
                    if(arg.Length == 0)
                    {
                        if(errors != null) MarkupError(errors, markup, tagIndex, "link tag needs an id, e.g.: " + new RichTextBuilder().Link("example").ToString());
                        return false;
                    }

                    next.Link = MyStringId.GetOrCompute(arg.ToString()); // the one unavoidable string: it is handed to the click event
                    HasLinks = true;
                    break;
                }

                case TagKind.Image: // not a style, it is a run of its own
                {
                    StringSegment sizes;
                    StringSegment material = SplitFirst(arg, ArgSymbol, out sizes);
                    if(material.Length == 0)
                    {
                        if(errors != null) MarkupError(errors, markup, tagIndex, "sprite tag needs a material id, e.g.: " + new RichTextBuilder().Image("example").ToString());
                        return false;
                    }

                    float width = 1f, height = 1f;

                    if(!sizes.IsEmpty)
                    {
                        StringSegment heightText;
                        StringSegment widthText = SplitFirst(sizes, ArgSymbol, out heightText);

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

            if(s.IndexOf(ArgSymbol) >= 0) // R,G,B or R,G,B,A
            {
                int count = 0;
                StringSegment rest = s;
                while(!rest.IsEmpty)
                {
                    float value;
                    if(count == parts.Length || !TryParseFloat(SplitFirst(rest, ArgSymbol, out rest), out value) || value < 0f || value > 255f || value != Math.Floor(value))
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

        static readonly StringBuilder TmpSB = new StringBuilder(256);

        /// <summary>
        /// It's <see cref="MyScreenSpaceText.MeasurePixels"/> but with string input.
        /// Not thread safe.
        /// </summary>
        public static Vector2 Measure(string font, string text, float scale)
        {
            TmpSB.Clear().Append(text);
            return MyScreenSpaceText.MeasurePixels(font, TmpSB, scale);
        }

        void ResetTokenize()
        {
            Tokenized = false;
            HasSplits = false;
            ItemCount = 0;
            Array.Clear(Items, 0, Items.Length);
        }

        /// <summary>Splits every run into words / whitespace / sprites / line breaks, once per parse.</summary>
        void Tokenize()
        {
            Tokenized = true;
            ItemCount = 0;
            Array.Clear(Items, 0, Items.Length);

            for(int r = 0; r < RunCount; r++)
            {
                StyleFlags flags = Runs[r].Flags;

                bool isNewLine = (flags & StyleFlags.NewLine) != 0;
                if(isNewLine || (flags & StyleFlags.HasSprite) != 0)
                {
                    if(ItemCount >= Items.Length) Array.Resize(ref Items, Items.Length * 2);
                    Items[ItemCount++] = new Item()
                    {
                        RunIndex = r,
                        Kind = isNewLine ? ItemKind.NewLine : ItemKind.Sprite,
                        Word = default(StringSegment)
                    };
                    continue;
                }

                string text = Runs[r].TextSegment.Text;
                int i = Runs[r].TextSegment.Start;
                int end = i + Runs[r].TextSegment.Length;

                while(i < end)
                {
                    bool space = text[i] == ' ' || text[i] == '\t';
                    int j = i + 1;

                    while(j < end && (text[j] == ' ' || text[j] == '\t') == space)
                        j++;

                    if(ItemCount >= Items.Length) Array.Resize(ref Items, Items.Length * 2);
                    Items[ItemCount++] = new Item()
                    {
                        RunIndex = r,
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
        /// With <paramref name="allowSplitWords"/>, words wider than <paramref name="maxWidth"/> are broken across lines.
        /// </summary>
        public Vector2 Layout(float maxWidth = float.PositiveInfinity, bool allowSplitWords = false)
        {
            float themeScale = UiTheme.Scale;
            if(LaidOut
            && allowSplitWords == LayoutSplitWords
            && themeScale == LayoutUiScale
            && DefaultScale == LayoutScale
            && DefaultFont == LayoutFont
            && (maxWidth == LayoutWidth || Math.Abs(maxWidth - LayoutWidth) < 0.5f))
                return LayoutSize;

            LaidOut = true;
            LayoutSplitWords = allowSplitWords;
            LayoutFont = DefaultFont;
            LayoutScale = DefaultScale;
            LayoutWidth = maxWidth;
            LayoutUiScale = themeScale;

            if(HasSplits) // rebuild the unsplit words
                ResetTokenize();

            if(!Tokenized)
                Tokenize();

            LineCount = 0;
            Array.Clear(Lines, 0, Lines.Length);

            cursorX = 0f;
            cursorY = 0f;
            lineHeight = 0f;
            pendingSpace = 0f;
            lineFirst = 0;

            // per-run values, recomputed only when the run changes
            int run = -1;
            MyStringId defaultFontId = MyStringId.GetOrCompute(DefaultFont);
            string fontStr = DefaultFont;
            FontData fontData;
            float scale = 0f;
            float fontHeight = 0f;
            float spaceWidth = -1f;

            for(int i = 0; i < ItemCount; i++)
            {
                if(Items[i].RunIndex != run)
                {
                    run = Items[i].RunIndex;
                    MyStringId fontId = Runs[run].Font;
                    if(fontId == MyStringId.NullOrEmpty)
                        fontId = defaultFontId;

                    if(!Shared.FontCaches.TryGetValue(fontId, out fontData))
                        Shared.FontCaches[fontId] = (fontData = new FontData(fontId));

                    fontStr = fontData.Font;

                    scale = DefaultScale * Runs[run].Scale;
                    fontHeight = (fontData.LineHeight * scale) / themeScale;
                    spaceWidth = (fontData.SpaceWidth * scale) / themeScale;
                    if(spaceWidth < 0.5f)
                        spaceWidth = scale * 6f;
                }

                var kind = Items[i].Kind;

                switch(kind)
                {
                    case ItemKind.NewLine:
                        FinishLine(fontHeight, i + 1);
                        break;

                    case ItemKind.Space:
                        pendingSpace += spaceWidth * Items[i].Word.Length;
                        break;

                    case ItemKind.Sprite:
                    default:
                    {
                        float w, h;
                        if(kind == ItemKind.Sprite)
                        {
                            w = Runs[run].SpriteWidth * fontHeight;
                            h = Runs[run].SpriteHeight * fontHeight;
                        }
                        else
                        {
                            TmpSB.Clear().Append(Items[i].Word.Text, Items[i].Word.Start, Items[i].Word.Length);
                            Vector2 measured = MyScreenSpaceText.MeasurePixels(fontStr, TmpSB, scale);
                            w = measured.X / themeScale;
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

                        // after the wrap above, an oversized word is always at the start of a line
                        bool split = false;
                        if(allowSplitWords && kind == ItemKind.Word && w > maxWidth)
                        {
                            int length = Items[i].Word.Length;
                            int fit = FitLength(Items[i].Word.Text, Items[i].Word.Start, length, fontStr, scale, maxWidth * themeScale);
                            if(fit < length)
                            {
                                SplitItem(i, fit);
                                TmpSB.Clear().Append(Items[i].Word.Text, Items[i].Word.Start, fit);
                                w = MyScreenSpaceText.MeasurePixels(fontStr, TmpSB, scale).X / themeScale;
                                split = true;
                            }
                        }

                        Items[i].X = cursorX;
                        Items[i].W = w;
                        Items[i].H = h;
                        cursorX += w;

                        if(h > lineHeight)
                            lineHeight = h;

                        if(split)
                            FinishLine(h, i + 1); // the remainder is handled next iteration
                        break;
                    }
                }
            }

            if(lineHeight > 0f)
                FinishLine(0f, ItemCount);

            float widest = 0f;
            for(int l = 0; l < LineCount; l++)
            {
                if(Lines[l].Width > widest)
                    widest = Lines[l].Width;
            }

            LayoutSize = new Vector2(widest, cursorY > 0f ? cursorY - ExtraLineSpacing : 0f);
            return LayoutSize;
        }

        /// <summary>Longest prefix that fits in maxPixels, always at least one character.</summary>
        static int FitLength(string text, int start, int length, string font, float scale, float maxPixels)
        {
            int low = 1, high = length - 1;
            while(low < high)
            {
                int mid = (low + high + 1) / 2;
                TmpSB.Clear().Append(text, start, mid);
                if(MyScreenSpaceText.MeasurePixels(font, TmpSB, scale).X <= maxPixels)
                    low = mid;
                else
                    high = mid - 1;
            }

            // don't cut a surrogate pair in half
            if(char.IsHighSurrogate(text[start + low - 1]))
                low += low > 1 ? -1 : 1;

            return low;
        }

        /// <summary>Keeps the first <paramref name="length"/> chars in item i and moves the rest into a new item after it.</summary>
        void SplitItem(int i, int length)
        {
            if(ItemCount >= Items.Length)
                Array.Resize(ref Items, Items.Length * 2);

            Array.Copy(Items, i, Items, i + 1, ItemCount - i);
            ItemCount++;

            StringSegment word = Items[i].Word;
            Items[i].Word = new StringSegment(word.Text, word.Start, length);
            Items[i + 1].Word = new StringSegment(word.Text, word.Start + length, word.Length - length);
            HasSplits = true;
        }

        /// <summary>Closes the line made of items [lineFirst, next); the next line starts at <paramref name="next"/>.</summary>
        void FinishLine(float minHeight, int next)
        {
            float h = lineHeight > 0f ? lineHeight : minHeight;

            for(int k = lineFirst; k < next; k++)
            {
                if(Items[k].Kind == ItemKind.Word)
                    Items[k].Y = h - Items[k].H; // text sits on the line bottom
                else if(Items[k].Kind == ItemKind.Sprite)
                    Items[k].Y = (h - Items[k].H) * 0.5f;
            }

            if(LineCount >= Lines.Length)
                Array.Resize(ref Lines, Lines.Length * 2);

            Lines[LineCount].First = lineFirst;
            Lines[LineCount].Count = next - lineFirst;
            Lines[LineCount].Width = cursorX;
            Lines[LineCount].Height = h;
            Lines[LineCount].Y = cursorY;
            LineCount++;

            cursorY += h + ExtraLineSpacing;
            cursorX = 0f;
            lineHeight = 0f;
            pendingSpace = 0f;
            lineFirst = next;
        }

        /// <summary>Draws a laid-out text (call Layout first).</summary>
        /// <param name="origin">Top-left in window pixels.</param>
        /// <param name="areaWidth">Width in window pixels used for CENTER / RIGHT alignment.</param>
        /// <param name="hoveredLink">Link id to draw highlighted, or null.</param>
        /// <param name="transitionAlpha">alpha multiplier for all the text, mainly used for transitions</param>
        public void Draw(MyScreenSpaceLayer layer, Vector2 origin, TextAlignment align = TextAlignment.LEFT, float areaWidth = default(float), string hoveredLink = null, float transitionAlpha = 1f, bool grayscale = false)
        {
            if(!LaidOut)
                return;

            float ui = UiTheme.Scale;
            MyStringId hoveredLinkId = MyStringId.GetOrCompute(hoveredLink); // supports null

            for(int l = 0; l < LineCount; l++)
            {
                float freeSpace = areaWidth - Lines[l].Width * ui;
                float offset = align == TextAlignment.LEFT || freeSpace <= 0f || float.IsInfinity(freeSpace) ? 0f
                              : align == TextAlignment.CENTER ? freeSpace * 0.5f
                               : freeSpace;

                float lineY = Lines[l].Y;
                int end = Lines[l].First + Lines[l].Count;

                for(int k = Lines[l].First; k < end; k++)
                {
                    ItemKind kind = Items[k].Kind;
                    if(kind != ItemKind.Word && kind != ItemKind.Sprite)
                        continue;

                    int run = Items[k].RunIndex;
                    MyStringId link = Runs[run].Link;
                    Color runColor = Runs[run].Color;
                    StyleFlags flags = Runs[run].Flags;
                    float x = (float)Math.Round(origin.X + offset + Items[k].X * ui);
                    float y = (float)Math.Round(origin.Y + (lineY + Items[k].Y) * ui);

                    Color c = DefaultColor;
                    bool hasColor = (flags & StyleFlags.HasColor) != 0;
                    if(hasColor)
                    {
                        c = runColor;
                    }
                    else
                    {
                        if(kind == ItemKind.Sprite)
                            c = new Color(255, 255, 255, DefaultColor.A);
                        else if(link != MyStringId.NullOrEmpty)
                            c = (link == hoveredLinkId) ? LinkHoverColor : LinkColor;
                    }

                    if(grayscale)
                    {
                        int gray = (int)(((c.R * 0.3f) + (c.G * 0.59f) + (c.B * 0.11f)) * 0.6f); // darken at the end
                        c = new Color(gray, gray, gray, c.A);
                    }

                    if(transitionAlpha < 1f)
                        UiTheme.TA(transitionAlpha, ref c);

                    if(kind == ItemKind.Sprite)
                    {
                        var dest = new Rectangle((int)x, (int)y, (int)Math.Round(Items[k].W * ui), (int)Math.Round(Items[k].H * ui));
                        MyScreenSpaceSprite.DrawPixels(Runs[run].Sprite, dest, null, c, 0f, layer);
                    }
                    else
                    {
                        MyStringId font = Runs[run].Font;
                        string fontStr = (font != MyStringId.NullOrEmpty ? font.String : DefaultFont);

                        // TextSegment.ToString() allocates the first time only: it is called on the array element itself, so the cache stays
                        string text = Items[k].Word.ToString();

                        MyScreenSpaceText.DrawPixels(fontStr, text, new Vector2(x, y), DefaultScale * Runs[run].Scale, c,
                            MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP, float.PositiveInfinity, layer);

                        if((flags & StyleFlags.Underline) != 0 || (link != MyStringId.NullOrEmpty && link == hoveredLinkId))
                        {
                            var lineRect = new Rectangle((int)x, (int)(y + Items[k].H * ui) - UiTheme.BorderPx, (int)Math.Ceiling(Items[k].W * ui), UiTheme.BorderPx);
                            UiDraw.Fill(lineRect, c, layer);

                            // TODO: dashed underline instead for links/tooltips?
                        }
                    }
                }
            }
        }

        /// <summary>Returns the link id under a window-pixel position, or null.</summary>
        public string HitTestLink(Vector2 origin, float areaWidth, TextAlignment align, Vector2 point)
        {
            if(!HasLinks || !LaidOut)
                return null;

            float ui = UiTheme.Scale;

            for(int l = 0; l < LineCount; l++)
            {
                float freeSpace = areaWidth - Lines[l].Width * ui;
                float offset = align == TextAlignment.LEFT || freeSpace <= 0f || float.IsInfinity(freeSpace) ? 0f
                              : align == TextAlignment.CENTER ? freeSpace * 0.5f
                               : freeSpace;

                int end = Lines[l].First + Lines[l].Count;

                for(int k = Lines[l].First; k < end; k++)
                {
                    MyStringId link = Runs[Items[k].RunIndex].Link;
                    if(link == MyStringId.NullOrEmpty || (Items[k].Kind != ItemKind.Word && Items[k].Kind != ItemKind.Sprite))
                        continue;

                    float x = origin.X + offset + Items[k].X * ui;
                    float y = origin.Y + (Lines[l].Y + Items[k].Y) * ui;

                    if(point.X >= x && point.X < x + Items[k].W * ui && point.Y >= y && point.Y < y + Items[k].H * ui)
                        return link.String;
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
